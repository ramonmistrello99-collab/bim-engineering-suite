using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DerivedDocuments;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AdvanceSteel.Modelling;
using Autodesk.AdvanceSteel.Services;
using Autodesk.AutoCAD.ApplicationServices;
using RMV1.Fluxos;
using RMV1.Materials;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using Db=Autodesk.AutoCAD.DatabaseServices;
using AsId=Autodesk.AdvanceSteel.CADLink.Database.ObjectId;

namespace RMV1
{
    public static partial class Runtime
    {
        // A-4 (29/10/2026, host): documentos derivados só dentro de UM acesso que permite gravar, terminado com DiscardAllChanges;
        // fora de acesso IsValidDetail derrubou o AS (Access Violation) e num acesso só de leitura a lista derrubou (eNotOpenForWrite).
        // Os wrappers são descartados dentro do acesso, nunca pelo finalizador do GC.
        public static List<SheetRecord> RegisteredSheets()
        {
            List<string> files;
            using(var acesso=new DocumentAccess(null,false))
            {
                var docs=KernelServices.GetDerivedDocumentsForDwg(DocumentManager.GetCurrentDocument().CurrentDatabase)??Array.Empty<DerivedDocument>();
                try{files=docs.Where(d=>d.GetType()==DerivedDocument.eDocType.kDetail).Select(d=>Path.GetFullPath(d.GetFullFileName())).Distinct(StringComparer.OrdinalIgnoreCase).ToList();}
                finally{foreach(var d in docs)if(d is IDisposable dd)try{dd.Dispose();}catch{} acesso.DiscardAllChanges();}
            }
            FlowPolicy.CheckDerivedPaths(Model,files);
            return files.Select(f=>new SheetRecord{File=f}).ToList();
        }
        public static List<string> NativeIssues(IEnumerable<SheetRecord> sheets)
        {
            var issues=new List<string>();
            using(var acesso=new DocumentAccess(null,false))   // A-4: ver RegisteredSheets
            {
                var docs=KernelServices.GetDerivedDocumentsForDwg(DocumentManager.GetCurrentDocument().CurrentDatabase)??Array.Empty<DerivedDocument>();
                try
                {
                    foreach(var sheet in sheets)
                    {
                        var m=docs.Where(d=>d.GetType()==DerivedDocument.eDocType.kDetail&&Path.GetFullPath(d.GetFullFileName()).Equals(sheet.File,StringComparison.OrdinalIgnoreCase)).ToList();
                        if(m.Count!=1||!File.Exists(sheet.File))issues.Add(sheet.Code+": prancha não registrada unicamente neste modelo.");
                        else if(KernelServices.IsValidDetail(Array.Empty<string>(),m[0])!=0)issues.Add(sheet.Code+": detalhe nativo precisa de atualização.");
                    }
                    if(KernelServices.IsNumberingUpToDate()==0)issues.Add(FlowTextos.NumeracaoDesatualizada("conferir ou emitir as pranchas"));
                }
                finally{foreach(var d in docs)if(d is IDisposable dd)try{dd.Dispose();}catch{} acesso.DiscardAllChanges();}
            }
            return issues;
        }
        public static List<SheetRecord> ActiveSheets(FlowProject project)
        {
            if(PlanificacaoFlow.FpOnly(project))return new();   // só folhas de planificação: nenhuma prancha nativa
            string statePath=Path.Combine(Output(project),"estado.json");
            if(!File.Exists(statePath))throw new InvalidOperationException("Ainda não há pranchas AS RM 1.1. Use Gerar pranchas ou Aproveitar existentes.");
            var state=JsonSerializer.Deserialize<RunState>(File.ReadAllText(statePath));
            var plan=FlowRunner.Plan(project);
            return state.Sheets.Where(s=>plan.Jobs.Any(j=>j.Kind==s.Kind)).ToList();
        }
        public static object Adopt()
        {
            GuardSaved();var p=EnsureConfig(true);if(p.ActiveProfile=="PLATAFORMA_GUARDA_CORPO")throw new InvalidOperationException("Plataforma usa a rotina existente; não importar pelo módulo de equipamentos.");
            var plan=FlowRunner.Plan(p);if(plan.Blockers.Count>0)throw new InvalidOperationException(FlowPolicy.BlockerSummary(plan));
            string statePath=Path.Combine(Output(p),"estado.json");
            if(File.Exists(statePath))return new{status="JA_CADASTRADO",file=statePath};
            var native=NativeModel.Read();var sheets=RegisteredSheets();
            if(sheets.Count==0)throw new InvalidOperationException("Nenhuma prancha nativa registrada para aproveitar.");
            var details=FlowRunner.DrawingDetails(sheets.Select(s=>s.File));
            var kinds=new Dictionary<string,int>();
            foreach(var s in sheets)
            {
                var dd=details.Where(d=>d.File.Equals(s.File,StringComparison.OrdinalIgnoreCase)).ToList();
                if(dd.Count==0)throw new InvalidOperationException("Sem metadados nativos: "+s.File);
                bool main=dd.Any(d=>d.MainMarks.Count>0),single=dd.Any(d=>d.SingleMarks.Count>0);
                if(main&&single)throw new InvalidOperationException("Prancha mistura peças e conjuntos; cadastre a classificação explicitamente: "+s.File);
                if(main)s.Kind="conjuntos";
                else
                {
                    var marks=dd.SelectMany(d=>d.SingleMarks).Distinct().ToList();
                    var types=native.Parts.Where(x=>marks.Contains(x.Item)).Select(x=>x.Kind).Distinct().ToList();
                    // 31/10/2026: com o plano "pecas" (chapas e vigas numa folha só) qualquer folha de peças é "pecas"; sem ele, folha mista continua recusada
                    if(plan.Jobs.Any(j=>j.Kind==FlowPolicy.PartsKind)&&types.Count>0&&types.All(t=>t=="chapa"||t=="viga"))s.Kind=FlowPolicy.PartsKind;
                    else
                    {
                        if(types.Count!=1)throw new InvalidOperationException("Prancha mistura chapas/vigas ou possui marcas desconhecidas: "+s.File);
                        s.Kind=types[0]=="chapa"?"chapas":"vigas";
                    }
                }
                if(!plan.Jobs.Any(j=>j.Kind==s.Kind))throw new InvalidOperationException("Habilite o grupo da prancha antes de importar: "+s.Kind);
                var g=p.Active.SheetOrder.Single(g=>FlowPolicy.SheetBelongsToGroup(s.Kind,g.Kind));int index=kinds.TryGetValue(s.Kind,out int count)?count:0;kinds[s.Kind]=index+1;
                string existingCode=DrawingCode(s.File);
                if(string.IsNullOrWhiteSpace(existingCode))throw new InvalidOperationException("Carimbo sem DRAWING_NO no bloco de cabeçalho nativo: "+s.File+". Cadastre a identificação antes de aproveitar.");
                s.Code=existingCode; // Preserve existing issued references; do not silently assign another drawing number.
            }
            var issues=NativeIssues(sheets);issues.AddRange(FlowPolicy.CoverageIssues(plan,native.Parts,sheets,details));
            FlowPolicy.CheckSheetCodes(sheets);FlowPolicy.CheckSheetLimit(p.Active,sheets);
            if(issues.Count>0)throw new InvalidOperationException(string.Join("\n",issues));
            var state=new RunState{Profile=p.ActiveProfile,PlanFingerprint=plan.Fingerprint,SavedModelHash=Hash(Model),Status="CONCLUIDO_REQUER_CONFERENCIA",Sheets=sheets};
            foreach(var job in plan.Jobs)state.CompletedJobs[job.Kind]=FlowPolicy.JobFingerprint(job);
            Save(statePath,state);Save(Path.Combine(Output(p),"indice_pranchas.json"),sheets);
            var result=new{status="APROVEITADO_SEM_REGERAR",sheets,sourceHashes=sheets.ToDictionary(x=>x.File,x=>Hash(x.File))};
            Save(Path.Combine(Output(p),"adocao.json"),result);return result;
        }
        static double? Positive(double value)=>double.IsFinite(value)&&value>0?value:null;
        static List<string> GeometryIssues(FlowProject p,FlowPlan plan=null)
        {
            plan??=FlowRunner.Plan(p);
            var parts=Inventory();
            return ModelGeometry.Issues(parts,Required(plan,parts).Select(n=>n.Handle));
        }
        public static FlowPlan Plan(FlowProject p)
        {
            var plan=FlowRunner.Plan(p);
            plan.Blockers.AddRange(GeometryIssues(p,plan));
            Save(Path.Combine(Output(p),"plano.json"),plan);
            return plan;
        }
        public static object DrawingDiagnostics()
        {
            GuardSaved();var drawings=new List<object>();
            foreach(var sheet in RegisteredSheets())
            {
                using var db=new Db.Database(false,true);db.ReadDwgFile(sheet.File,Db.FileOpenMode.OpenForReadAndAllShare,true,"");db.CloseInput(true);
                using var working=new WorkingDatabaseScope(db);
                using var tr=db.TransactionManager.StartTransaction();var paper=Paper(db,tr,out var layout);var entities=new List<object>();
                foreach(Db.ObjectId id in paper)
                {
                    if(tr.GetObject(id,Db.OpenMode.ForRead) is not Db.Entity e||e.IsErased)continue;
                    string name=e.GetRXClass().Name,layer=e.Layer,def=null,error=null;double[] bounds=null;
                    if(e is Db.BlockReference br)def=((Db.BlockTableRecord)tr.GetObject(br.BlockTableRecord,Db.OpenMode.ForRead)).Name;
                    try{var g=e.GeometricExtents;bounds=new[]{g.MinPoint.X,g.MinPoint.Y,g.MaxPoint.X,g.MaxPoint.Y};}catch(System.Exception ex){error=ex.Message;}
                    entities.Add(new{handle=e.Handle.ToString(),name,layer,visible=e.Visible,definition=def,bounds,error,
                        text=e is Db.DBText tx?tx.TextString:e is Db.MText mt?mt.Contents:null});
                }
                drawings.Add(new{sheet.File,paperWidth=layout.PlotPaperSize.X,paperHeight=layout.PlotPaperSize.Y,rotation=layout.PlotRotation.ToString(),entities});
            }
            var weights=new List<object>();var native=NativeModel.Read();using(var access=new DocumentAccess(null,true))
            foreach(var p in native.Parts)
            {
                using var ae=(AtomicElement)DatabaseManager.Open(native.Ids[p.Handle]);   // descartado ao fim da volta (A-4)
                double exactRaw=ae is Beam beam?beam.GetWeight(2):((PlateBase)ae).GetWeight(2);
                weights.Add(new{p.Handle,p.Item,p.Material,type=ae.GetType().Name,volume=ae.Volume,density=ae.SpecificGravity,exactWeightCode2Raw=exactRaw});
            }
            return new{drawings,weights};
        }
        static PaperBox Box(Db.Extents3d g,string source,string layer)=>PaperGeometry.FromExtents(g.MinPoint.X,g.MinPoint.Y,g.MaxPoint.X,g.MaxPoint.Y,source,layer);
        static bool IsOpen(string file)=>AcApp.DocumentManager.Cast<Autodesk.AutoCAD.ApplicationServices.Document>().Any(d=>d.Name.Equals(file,StringComparison.OrdinalIgnoreCase));
        static Db.BlockTableRecord Paper(Db.Database db,Db.Transaction tr,out Db.Layout layout)
        {
            var layouts=(Db.DBDictionary)tr.GetObject(db.LayoutDictionaryId,Db.OpenMode.ForRead);
            var choices=new List<Db.Layout>();
            foreach(Db.DBDictionaryEntry e in layouts){var l=(Db.Layout)tr.GetObject(e.Value,Db.OpenMode.ForRead);if(!l.ModelType)choices.Add(l);}
            if(choices.Count!=1)throw new InvalidOperationException("A prancha precisa ter um único layout de papel; selecionar layout explicitamente antes de continuar.");
            layout=choices[0];return (Db.BlockTableRecord)tr.GetObject(layout.BlockTableRecordId,Db.OpenMode.ForRead);
        }
        static List<List<string>> Cells(Db.Table table)
        {
            var rows=new List<List<string>>();for(int r=0;r<table.Rows.Count;r++){var line=new List<string>();for(int c=0;c<table.Columns.Count;c++)line.Add(table.Cells[r,c].TextString??"");rows.Add(line);}return rows;
        }
        public static string DrawingCode(string file)
        {
            if(IsOpen(file))throw new InvalidOperationException("Feche a prancha para conferir o carimbo: "+file);
            using var db=new Db.Database(false,true);db.ReadDwgFile(file,Db.FileOpenMode.OpenForReadAndAllShare,true,"");db.CloseInput(true);
            using var tr=db.TransactionManager.StartTransaction();var paper=Paper(db,tr,out _);var values=new List<string>();
            foreach(Db.ObjectId id in paper)
            {
                if(tr.GetObject(id,Db.OpenMode.ForRead) is not Db.BlockReference block)continue;
                var definition=(Db.BlockTableRecord)tr.GetObject(block.BlockTableRecord,Db.OpenMode.ForRead);
                if(!definition.Name.Equals("HYPERSTEELPAGEHEADER",StringComparison.OrdinalIgnoreCase))continue;
                foreach(Db.ObjectId aid in block.AttributeCollection)
                    if(tr.GetObject(aid,Db.OpenMode.ForRead) is Db.AttributeReference ar&&ar.Tag.Equals("DRAWING_NO",StringComparison.OrdinalIgnoreCase))values.Add(ar.TextString?.Trim()??"");
            }
            if(values.Count!=1)throw new InvalidOperationException("É necessário um DRAWING_NO único no cabeçalho nativo: "+file);
            return values[0];
        }
    }
}
