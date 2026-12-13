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
    public sealed class CadState
    {
        public string ModelGuid {get;set;}
        public Dictionary<string,string> ManagedContent {get;set;}=new(StringComparer.OrdinalIgnoreCase);
    }
    public static partial class Runtime
    {
        public static List<MaterialInstance> Inventory()=>Inventory(out _);
        /// <param name="developments">chapas de caldeiraria (PAGCH) separadas das pranchas nativas: entram na lista como "chapa"</param>
        public static List<MaterialInstance> Inventory(out List<string> developments)
        {
            var native=NativeModel.Read();var parts=new List<MaterialInstance>();
            developments=native.Parts.Where(x=>x.Kind==FlowPolicy.DevelopmentKind).Select(x=>x.Handle).ToList();
            using var access=new DocumentAccess(null,true);
            foreach(var p in native.Parts)
            {
                using var ae=(AtomicElement)DatabaseManager.Open(native.Ids[p.Handle]);   // descartado ao fim da volta (A-4)
                int alt=0;string name=ae.GetName(out alt)??"";
                var item=new MaterialInstance{Handle=p.Handle,Item=p.Item,AssemblyMark=p.Assembly,MainHandle=p.MainHandle,MainPart=p.MainPart,Kind=p.Kind==FlowPolicy.DevelopmentKind?"chapa":p.Kind,Material=p.Material,Signature=p.Signature,NativeName=name};
                // AS exact and fast bodies can have different profile masses.
                double density=ae.SpecificGravity,volume=ae.Volume;
                double? volumeKg=Positive(volume*density),weightKg=null,beamMass=null;
                if(ae is Beam beam)
                {
                    item.NativeProfile=beam.ProfSectionName;item.LengthMm=Positive(beam.GetLength());item.Curved=beam is BentBeamBase||beam is PolyBeam;   // NOTAS: CURVADO (30/10/2026)
                    weightKg=Positive(beam.GetWeight(2)/1000.0);
                    beamMass=ModelGeometry.BeamMassKg(beam.GetWeight(2),beam.GetWeight(3),volume,density);
                    if(!beamMass.HasValue&&(beam is BentBeamBase||beam is PolyBeam))beamMass=ModelGeometry.BentBeamMassKg(beam.GetWeight(2),beam.GetWeight(3),volume,density);   // viga curva (30/10/2026)
                }
                else if(ae is PlateBase plate)
                {
                    plate.GetPhysLengthAndWidth(out double length,out double width);
                    item.LengthMm=Positive(length);item.WidthMm=Positive(width);item.ThicknessMm=Positive(plate.Thickness);
                    weightKg=Positive(plate.GetWeight(2)/1000.0);
                }
                if(ae is Beam b2){item.UnitMassKg=beamMass;if(beamMass.HasValue)item.MassSource="AS.GetWeight(2)";
                    else{double g2=double.NaN,g3=double.NaN;try{g2=b2.GetWeight(2);g3=b2.GetWeight(3);}catch{}   // 04/11/2026: valores brutos na mensagem do Verificar
                        item.MassCheck=string.Format(System.Globalization.CultureInfo.InvariantCulture,"AS: exato {0:0.###} g, rápido {1:0.###} g, volume x densidade {2:0.####} kg",g2,g3,volume*density);}}
                else if(ae is Plate plateWithHoles)
                {
                    int holes=0;try{int nh=0,nb=0;plateWithHoles.GetNumberOfConnectedHoles(out nh,out nb);holes=nh;}catch{}
                    item.UnitMassKg=ModelGeometry.PlateMassKg(weightKg,volume,density,holes,item.ThicknessMm??0);
                }
                else if(density>0.0000001&&density<0.0001&&volumeKg.HasValue&&weightKg.HasValue&&Math.Abs(volumeKg.Value-weightKg.Value)<=Math.Max(0.002,volumeKg.Value*0.02))item.UnitMassKg=weightKg;
                parts.Add(item);
            }
            return parts;
        }
        public static MaterialTableReadback ReadTable(string file)
        {
            if(IsOpen(file))throw new InvalidOperationException("Feche a prancha para conferência: "+file);
            using var db=new Db.Database(false,true);db.ReadDwgFile(file,Db.FileOpenMode.OpenForReadAndAllShare,true,"");db.CloseInput(true);
            using var tr=db.TransactionManager.StartTransaction();var paper=Paper(db,tr,out _);var tables=new List<Db.Table>();
            foreach(Db.ObjectId id in paper)if(tr.GetObject(id,Db.OpenMode.ForRead) is Db.Table t&&t.Layer==MaterialsAdapter.DrawingLayer)tables.Add(t);
            var result=new MaterialTableReadback{File=file,FileSha256=Hash(file),Layer=MaterialsAdapter.DrawingLayer,ManagedTableCount=tables.Count};
            if(tables.Count==1){var t=tables[0];result.Cells=Cells(t);result.Bounds=new PaperBox{X0=t.Position.X,Y1=t.Position.Y,X1=t.Position.X+t.Width,Y0=t.Position.Y-t.Height};}
            return result;
        }
        static string ContentHash(MaterialTableReadback t)=>Digest(new{t.Layer,t.ManagedTableCount,t.Bounds,t.Cells});
        static MaterialSheet Measure(SheetRecord sheet,List<DetailRecord> details,int rowCount)
        {
            if(IsOpen(sheet.File))throw new InvalidOperationException("Feche a prancha antes de medir/aplicar a lista: "+sheet.File);
            // AS detail geometry does not provide extents in a cold side database.
            // Like the legacy MedirDetalhes routine, measure in a read-only native document.
            var original=AcApp.DocumentManager.MdiActiveDocument;
            var live=AcApp.DocumentManager.Open(sheet.File,true);
            try
            {
                AcApp.DocumentManager.MdiActiveDocument=live;
                using(var locked=live.LockDocument())
                {
                    live.Editor.Regen();
                    return MeasureDatabase(sheet,details,rowCount,live.Database);
                }
            }
            finally
            {
                live.CloseAndDiscard();
                if(original!=null&&!original.IsDisposed)AcApp.DocumentManager.MdiActiveDocument=original;
            }
        }
        /// <summary>Contêiner de vista de detalhe do AS cujos limites podem faltar sem que isso afete a área ocupada (A-15).</summary>
        internal static bool ContainerSemLimites(Db.Entity e,string rxName)
        {
            if(string.Equals(rxName,"AstAtomicDetViewRepr",StringComparison.OrdinalIgnoreCase))return true;
            try{return string.Equals(e.GetRXClass().DxfName,"ASTXATOMICDETVIEW",StringComparison.OrdinalIgnoreCase);}catch{return false;}
        }
        static MaterialSheet MeasureDatabase(SheetRecord sheet,List<DetailRecord> details,int rowCount,Db.Database db)
        {
            using var working=new WorkingDatabaseScope(db);
            using var tr=db.TransactionManager.StartTransaction();var paper=Paper(db,tr,out var layout);
            double pw=layout.PlotPaperSize.X,ph=layout.PlotPaperSize.Y;
            if(layout.PlotRotation==Db.PlotRotation.Degrees090||layout.PlotRotation==Db.PlotRotation.Degrees270)(pw,ph)=(ph,pw);
            if(pw<100||ph<100||pw>2000||ph>2000)throw new InvalidOperationException("Dimensões de papel não legíveis: "+sheet.File);
            var obstacles=new List<PaperBox>();
            foreach(Db.ObjectId id in paper)
            {
                if(tr.GetObject(id,Db.OpenMode.ForRead) is not Db.Entity e||!e.Visible||e.IsErased||e is Db.Viewport)continue;
                string cn=e.GetRXClass().Name;
                if(e.Layer==MaterialsAdapter.DrawingLayer)continue;
                // Non-graphic containers do not define occupied paper. Filter them before
                // querying native extents, which may legitimately be unavailable.
                if(cn=="AstDetViewBoxRepr"||cn=="AstDetailFastDataRepr")continue;
                if(e is Db.BlockReference border)
                {
                    var def=(Db.BlockTableRecord)tr.GetObject(border.BlockTableRecord,Db.OpenMode.ForRead);
                    if(def.Name.Equals("HYPERSTEELPAGEFRAME",StringComparison.OrdinalIgnoreCase))continue;
                }
                try
                {
                    var marks=details.Where(d=>d.File.Equals(sheet.File,StringComparison.OrdinalIgnoreCase)).SelectMany(d=>d.SingleMarks.Concat(d.MainMarks)).Distinct();
                    var b=Box(e.GeometricExtents,sheet.Code+" ("+Path.GetFileName(sheet.File)+"), ITEM "+string.Join(", ",marks)+", "+cn+" "+e.Handle,e.Layer);
                    if(!b.Valid&&ContainerSemLimites(e,cn))continue;   // A-15: ver o catch abaixo
                    if(!b.Valid)throw new InvalidOperationException("Limites não legíveis da entidade "+e.Handle+" ("+cn+") em "+sheet.Code+"; medir no documento nativo antes de aplicar.");
                    // Only the perimeter itself is ignored; title blocks, notes and existing BOM remain obstacles.
                    if(e is Db.Polyline pl&&pl.Closed&&b.X1-b.X0>pw-60&&b.Y1-b.Y0>ph-60)continue;
                    if(e is Db.BlockReference frame)
                    {
                        var definition=(Db.BlockTableRecord)tr.GetObject(frame.BlockTableRecord,Db.OpenMode.ForRead);
                        if(definition.Name.Equals("HYPERSTEELPAGEFRAME",StringComparison.OrdinalIgnoreCase))continue;
                    }
                    // Detail view containers are represented by their visible component entities, not the full white viewport box.
                    if(cn=="AstDetViewBoxRepr"||cn=="AstDetailFastDataRepr")continue;
                    obstacles.Add(b);
                }
                catch(Autodesk.AutoCAD.Runtime.Exception)
                {
                    // A-15 (29/10/2026): AstAtomicDetViewRepr (nome DXF ASTXATOMICDETVIEW, lido na DF-01 do ensaio) é o contêiner de uma vista de
                    // detalhe do AS, como AstDetViewBoxRepr. As linhas visíveis dele são entidades próprias, medidas uma a uma; quando o AS não
                    // dá os limites do contêiner, ele não ocupa papel. (drawing-data no host: 874 destas entidades com eInvalidExtents a frio.)
                    if(ContainerSemLimites(e,cn))continue;
                    throw new InvalidOperationException("Não foi possível medir a entidade "+e.Handle+" ("+cn+", camada "+e.Layer+") da prancha "+sheet.Code+" ("+Path.GetFileName(sheet.File)+"). "
                        +"A área da lista de materiais não foi assumida livre. Abra a prancha, apague ou atualize esse elemento e rode \"2 Gerar pranchas\" de novo.");
                }
            }
            // Search a free paper rectangle on a 5mm grid, preferring upper-right. No detail movement/scaling.
            double w=218,h=21.5+rowCount*4.5;PaperBox free=null;
            for(double y=ph-15;free==null&&y>=h+15;y-=5)
                for(double x=pw-w-15;x>=15;x-=5)
                {
                    var trial=new PaperBox{X0=x,Y0=y-h,X1=x+w,Y1=y,Source="Área medida para BOM",Layer=MaterialsAdapter.DrawingLayer};
                    if(!obstacles.Any(o=>trial.Intersects(o,3))){free=trial;break;}
                }
            var result=new MaterialSheet{File=sheet.File,Code=sheet.Code,Kind=sheet.Kind,FileSha256=Hash(sheet.File),LayoutMeasured=true,ReservedArea=free,Occupied=obstacles,
                Details=details.Where(d=>d.File.Equals(sheet.File,StringComparison.OrdinalIgnoreCase)).Select(d=>new NativeDetailMarkSet{MainMarks=d.MainMarks,SingleMarks=d.SingleMarks}).ToList()};
            result.MeasurementFingerprint=Digest(new{sheet,pw,ph,obstacles,free,result.FileSha256});return result;
        }
        static List<CoverageNeed> Required(FlowPlan plan,List<MaterialInstance> parts)
        {
            var needs=new List<CoverageNeed>();
            foreach(var j in plan.Jobs)foreach(string handle in j.Handles)
            {
                needs.Add(new CoverageNeed{Handle=handle,GroupKind=j.Kind});
                if(j.Kind=="conjuntos"||j.Kind=="ligacoes")foreach(var m in parts.Where(p=>string.Equals(p.MainHandle,handle,StringComparison.OrdinalIgnoreCase)))needs.Add(new CoverageNeed{Handle=m.Handle,GroupKind=j.Kind});
            }
            return needs.GroupBy(x=>x.Handle.ToUpperInvariant()+"|"+x.GroupKind).Select(g=>g.First()).ToList();
        }
        public static MaterialPackage Materials(bool apply)
        {
            GuardSaved();var p=FlowRunner.Current();
            if(PlanificacaoFlow.FpOnly(p))return MaterialsGlobalOnly(p,apply);
            var plan=Plan(p);if(plan.Blockers.Count>0)throw new InvalidOperationException(FlowPolicy.BlockerSummary(plan));
            var sheets=ActiveSheets(p);var issues=NativeIssues(sheets);if(issues.Count>0)throw new InvalidOperationException(string.Join("\n",issues));
            var parts=Inventory(out var developments);PlanificacaoFlow.FillMasses(p,parts,developments);var details=FlowRunner.DrawingDetails(sheets.Select(s=>s.File));
            // chapas das folhas FP: contadas na lista global (sem BOM em prancha nem cobertura nativa); no escopo por handles, só as do escopo
            var globalOnly=developments.Where(h=>p.Active.WholeModel||p.Active.Handles.Contains(h,StringComparer.OrdinalIgnoreCase)).ToList();
            var req=new MaterialsRequest{Profile=p.ActiveProfile,ModelPath=Model,ModelFingerprint=p.ModelGuid,ModelSha256=Hash(Model),Inventory=parts,AuthorizedHandles=p.Active.Handles,RequiredCoverage=Required(plan,parts),RequireMass=false,GlobalOnlyHandles=globalOnly};
            ApplyConnectionInventory(req,p.Active.WholeModel?parts.Select(x=>x.Handle):p.Active.Handles);   // FIXADORES/SOLDAS conferidos no modelo (30/10/2026)
            if(p.ActiveProfile=="TANQUE")ApplyStamp(req);   // carimbo, linha de revisão e lista nativa apagada, como a plataforma (30/10/2026)
            // First pass counts rows from real marks. Dummy area is only for planning; no drawing before remeasurement.
            req.Sheets=sheets.Select(s=>new MaterialSheet{File=s.File,Code=s.Code,Kind=s.Kind,FileSha256=Hash(s.File),Details=details.Where(d=>d.File.Equals(s.File,StringComparison.OrdinalIgnoreCase)).Select(d=>new NativeDetailMarkSet{MainMarks=d.MainMarks,SingleMarks=d.SingleMarks}).ToList()}).ToList();
            var counted=MaterialsAdapter.Build(req);
            req.Sheets=sheets.Select(s=>Measure(s,details,counted.Sheets.Single(x=>x.File==s.File).Rows.Count)).ToList();
            var package=MaterialsAdapter.Build(req);string folder=Path.Combine(Output(p),"materiais");
            string planning=Path.Combine(folder,"planejamentos",DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"));MaterialsAdapter.WriteOutputs(package,planning);
            if(!apply)return package;
            if(!package.CanDraw)throw new InvalidOperationException("Lista calculada e CSV gravado. Não aplicada: "+string.Join("\n",package.Errors.Take(12))+"\n"+folder);
            var stateFile=Path.Combine(folder,"estado-cad.json");var state=File.Exists(stateFile)?JsonSerializer.Deserialize<CadState>(File.ReadAllText(stateFile)):new CadState{ModelGuid=p.ModelGuid};
            if(state.ModelGuid!=p.ModelGuid)throw new InvalidOperationException("Estado das listas pertence a outro modelo.");
            var current=sheets.ToDictionary(s=>s.File,s=>ReadTable(s.File),StringComparer.OrdinalIgnoreCase);
            foreach(var t in current)
            {
                if(t.Value.ManagedTableCount==0&&state.ManagedContent.ContainsKey(t.Key))throw new InvalidOperationException("Lista removida manualmente: "+t.Key+". Reconciliar antes de substituir.");
                if(t.Value.ManagedTableCount>0&&(!state.ManagedContent.TryGetValue(t.Key,out string expected)||expected!=ContentHash(t.Value)))throw new InvalidOperationException("Lista gerenciada contém edição ou origem desconhecida: "+t.Key+". Preservada para revisão.");
            }
            string backup=Path.Combine(folder,"backups",DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"));Directory.CreateDirectory(backup);
            foreach(var s in sheets)File.Copy(s.File,Path.Combine(backup,Path.GetFileName(s.File)),false);
            Save(Path.Combine(backup,"manifesto.json"),sheets.ToDictionary(s=>s.File,s=>Hash(s.File)));
            string spec=Path.Combine(planning,"materiais-tabelas.json");
            string log=Base.Desenho.Desenhista.DesenharTabelas(spec,MaterialsAdapter.DrawingLayer);
            var read=sheets.Select(s=>ReadTable(s.File)).ToList();
            var proof=MaterialsAdapter.SealVerifiedReadback(package,read,Hash(Model));
            if(!proof.Verified)throw new InvalidOperationException("Readback da lista divergiu; execução incompleta. Backup: "+backup+"\n"+string.Join("\n",proof.Errors));
            foreach(var t in read)state.ManagedContent[t.File]=ContentHash(t);
            Save(stateFile,state);MaterialsAdapter.WriteOutputs(package,folder);Save(Path.Combine(folder,"readback.json"),new{proof,read,log});
            // tanque: quadro de marcas na folha de arranjo geral (DM), com as mesmas marcas da lista; falha dele não invalida a lista já conferida
            try{string quadro=ArranjoQuadro(p,package);if(quadro!=null)GerarDiag(p,quadro);}
            catch(Exception error){GerarDiag(p,"quadro de marcas do arranjo NÃO desenhado: "+error.Message.Split('\n')[0]);}            return package;
        }
        /// <summary>Lista só global (modelo sem pranchas nativas, só chapas das folhas FP): sem tabela em prancha, readback vazio selado.</summary>
        static MaterialPackage MaterialsGlobalOnly(FlowProject p,bool apply)
        {
            var parts=Inventory(out var developments);PlanificacaoFlow.FillMasses(p,parts,developments);
            var globalOnly=developments.Where(h=>p.Active.WholeModel||p.Active.Handles.Contains(h,StringComparer.OrdinalIgnoreCase)).ToList();
            var req=new MaterialsRequest{Profile=p.ActiveProfile,ModelPath=Model,ModelFingerprint=p.ModelGuid,ModelSha256=Hash(Model),Inventory=parts,RequireMass=false,GlobalOnlyHandles=globalOnly,GlobalOnly=true};
            ApplyConnectionInventory(req,p.Active.WholeModel?parts.Select(x=>x.Handle):p.Active.Handles);
            var package=MaterialsAdapter.Build(req);string folder=Path.Combine(Output(p),"materiais");
            MaterialsAdapter.WriteOutputs(package,Path.Combine(folder,"planejamentos",DateTime.UtcNow.ToString("yyyyMMddHHmmssfff")));
            if(!apply)return package;
            if(!package.CanDraw)throw new InvalidOperationException("Lista das chapas de caldeiraria não aprovada: "+string.Join("\n",package.Errors.Take(12))+"\n"+folder);
            var proof=MaterialsAdapter.SealVerifiedReadback(package,new List<MaterialTableReadback>(),Hash(Model));
            if(!proof.Verified)throw new InvalidOperationException("Conferência da lista divergiu: "+string.Join("\n",proof.Errors));
            MaterialsAdapter.WriteOutputs(package,folder);Save(Path.Combine(folder,"readback.json"),new{proof,globalOnly=true,handles=globalOnly});
            return package;
        }
    }
}
