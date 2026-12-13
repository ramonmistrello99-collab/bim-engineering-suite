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
        /// <summary>Estado entre as duas metades da geração (pranchas nativas / folhas FP + lista); o arranjo geral do tanque roda entre elas.</summary>
        public sealed class GenerateStep{public FlowProject P;public string Numbered,Detail,Arranjo;public object Early;}
        public static object Generate(bool enrichMaterials=true)=>GenerateFinish(GenerateStart(enrichMaterials),enrichMaterials);
        public static GenerateStep GenerateStart(bool enrichMaterials=true)
        {
            var p=EnsureConfig(true);
            if(p.ActiveProfile=="PLATAFORMA_GUARDA_CORPO")throw new InvalidOperationException("Use a rota preservada de plataforma.");
            var geometryIssues=GeometryIssues(p);
            if(geometryIssues.Count>0)throw new InvalidOperationException(string.Join("\n",geometryIssues));
            // 04/11/2026: tanque - alças da tampa que vieram do Revit como peça especial viram barra redonda Ø3/8" (entram no quadro, na lista e na DP)
            string alcas=null;
            try{alcas=AlcasTanque(p);if(alcas!=null)GerarDiag(p,alcas);}
            catch(Exception error){alcas="AVISO: alças da tampa NÃO convertidas ("+error.Message.Split('\n')[0]+").";GerarDiag(p,alcas);}
            // chapas PAGCH sem marca: numeração do AS antes de tudo (mantém marcas existentes); depois o plano nativo já vê a numeração em dia
            string numbered=PlanificacaoFlow.Enabled(p)?PlanificacaoFlow.NumberIfNeeded():null;
            if(alcas!=null)numbered=alcas+(numbered==null?"":"\n"+numbered);
            if(PlanificacaoFlow.FpOnly(p))
            {
                // modelo só com chapas de caldeiraria: nenhum grupo nativo; só o grupo planificacao (+ lista global das chapas)
                var only=PlanificacaoFlow.Generate(p);var bom=enrichMaterials&&Issue().IncludeBom?Materials(true):null;
                string text=(numbered==null?"":numbered+"\n")+"Somente folhas de planificação (sem chapas/vigas nativas no escopo): "+string.Join(", ",only.Sheets.Select(s=>s.Code))+" ("+only.ExpectedMarks.Count+" marca(s) PAGCH).";
                return new GenerateStep{P=p,Early=new{status=bom?.ReadbackVerified==true?"PLANIFICACAO_E_LISTA_CONFERIDAS":"PLANIFICACAO_SEM_LISTA",detail=text,materials=bom,planificacao=new{only.Folder,sheets=only.Sheets.Select(s=>new{s.Code,s.File,s.Marks})}}};
            }
            if(p.Active.FillMissingMarks)FlowRunner.FillMissingMarks();
            string state=Path.Combine(Output(p),"estado.json");
            if(!File.Exists(state)&&RegisteredSheets().Count>0)Adopt();
            return new GenerateStep{P=p,Numbered=numbered,Detail=FlowRunner.Execute()};
        }
        public static object GenerateFinish(GenerateStep step,bool enrichMaterials=true)
        {
            if(step.Early!=null)return step.Early;
            var p=step.P;string detail=step.Detail,numbered=step.Numbered;
            // grupo planificacao (FP): depois das pranchas nativas, folhas das chapas PAGCH pelo Detalhamento (sem renumerar)
            var fp=PlanificacaoFlow.Enabled(p)?PlanificacaoFlow.Generate(p):null;
            if(numbered!=null)detail=numbered+"\n"+detail;
            if(step.Arranjo!=null)detail+="\n"+step.Arranjo;
            if(fp!=null)detail+="\nFolhas de planificação: "+string.Join(", ",fp.Sheets.Select(s=>s.Code))+" ("+fp.ExpectedMarks.Count+" marca(s) PAGCH).";
            var materials=enrichMaterials&&Issue().IncludeBom?Materials(true):null;
            return new{status=materials?.ReadbackVerified==true?"DETALHES_E_LISTAS_CONFERIDOS":"DETALHES_SEM_LISTAS",detail,materials,planificacao=fp==null?null:new{fp.Folder,sheets=fp.Sheets.Select(s=>new{s.Code,s.File,s.Marks})}};
        }
        public static object Verify()
        {
            GuardSaved();var p=FlowRunner.Current();
            if(PlanificacaoFlow.FpOnly(p))
            {
                // só o grupo planificacao: FP (cobertura PAGCH, hash, código) + lista global conferida; nenhum grupo nativo exigido
                var fpIssues=PlanificacaoFlow.Issues(p);string bomPath=Path.Combine(Output(p),"materiais","materiais.json");
                var bom=File.Exists(bomPath)?JsonSerializer.Deserialize<MaterialPackage>(File.ReadAllText(bomPath)):null;
                if(bom==null)fpIssues.Add("Lista de materiais das chapas ainda não gerada/conferida.");
                else
                {
                    if(!bom.GlobalOnly||!MaterialsAdapter.VerifyForEmission(bom,p.ActiveProfile,Hash(Model),MaterialsAdapter.ComputeSheetSetHash(new List<MaterialSheet>())))fpIssues.Add("Lista/quantidades/massa/prova das chapas precisam ser atualizadas antes de emitir.");
                    fpIssues.AddRange(bom.EmissionPending);
                }
                var fpReport=new{complete=fpIssues.Count==0,plan=new{Blockers=Array.Empty<string>(),Notes=new[]{"Escopo sem chapas/vigas nativas: somente o grupo planificacao (FP)."}},sheets=PlanificacaoFlow.Sheets(p),issues=fpIssues.Distinct().ToList(),modelHash=Hash(Model),checkedAtUtc=DateTime.UtcNow};
                Save(Path.Combine(Output(p),"conferencia-rmv1.json"),fpReport);return fpReport;
            }
            var plan=Plan(p);
            if(plan.Blockers.Count>0)return new{complete=false,plan};
            var sheets=ActiveSheets(p);var issues=NativeIssues(sheets);
            foreach(var sheet in sheets)if(DrawingCode(sheet.File)!=sheet.Code)issues.Add(sheet.Code+": número do carimbo diverge do cadastro; preservar/reconciliar antes de emitir.");
            string path=Path.Combine(Output(p),"materiais","materiais.json");
            MaterialPackage package=File.Exists(path)?JsonSerializer.Deserialize<MaterialPackage>(File.ReadAllText(path)):null;
            if(package==null)issues.Add("Lista de materiais ainda não aplicada/conferida no DWG.");
            else
            {
                string sha=MaterialsAdapter.ComputeSheetSetHash(sheets.Select(s=>new MaterialSheet{File=s.File,Code=s.Code,Kind=s.Kind,FileSha256=Hash(s.File)}));
                if(!MaterialsAdapter.VerifyForEmission(package,p.ActiveProfile,Hash(Model),sha))issues.Add("Lista/quantidades/massa/prova precisam ser atualizadas antes de emitir.");
                var read=MaterialsAdapter.VerifyReadback(package,sheets.Select(s=>ReadTable(s.File)),Hash(Model));issues.AddRange(read.Errors);issues.AddRange(package.EmissionPending);
            }
            var coverage=FlowPolicy.CoverageIssues(plan,NativeModel.Read().Parts,sheets,FlowRunner.DrawingDetails(sheets.Select(s=>s.File)));issues.AddRange(coverage);
            FlowPolicy.CheckSheetLimit(p.Active,sheets);
            // folhas FP: cobertura das chapas PAGCH + hash/código; sem lista de materiais (isentas do readback de BOM)
            issues.AddRange(PlanificacaoFlow.Issues(p));
            issues.AddRange(ArranjoPendencias(p));   // arranjo geral do tanque (30/10/2026): só confere o que já foi gerado
            var all=PlanificacaoPolicy.Order(sheets.Concat(PlanificacaoFlow.Sheets(p)),s=>s.Kind,FlowPolicy.SheetKindOrder(p.Active.SheetOrder.Select(g=>g.Kind)));
            var report=new{complete=issues.Count==0,plan,sheets=all,issues=issues.Distinct().ToList(),modelHash=Hash(Model),checkedAtUtc=DateTime.UtcNow};
            Save(Path.Combine(Output(p),"conferencia-rmv1.json"),report);return report;
        }
        public static string Deliver(string python)
        {
            GuardSaved();var p=FlowRunner.Current();
            using var check=JsonDocument.Parse(JsonSerializer.Serialize(Verify()));
            if(!check.RootElement.GetProperty("complete").GetBoolean())throw new InvalidOperationException("A entrega aguarda a conferência. Abra Verificar para ver as pendências.");
            var meta=Issue();if(string.IsNullOrWhiteSpace(meta.ProjectCode)||string.IsNullOrWhiteSpace(meta.ProjectName)||string.IsNullOrWhiteSpace(meta.Revision))throw new InvalidOperationException("Preencha projeto, código e revisão em Dados de emissão.");
            var fp=PlanificacaoFlow.Sheets(p);string fpState=PlanificacaoFlow.StatePath(p);
            // arranjo geral do tanque (DM): primeira folha do caderno; só com pranchas nativas no escopo (modelo só de planificação não tem arranjo)
            var ga=PlanificacaoFlow.FpOnly(p)?new List<SheetRecord>():ArranjoSheets(p);
            var sheets=ga.Concat(PlanificacaoPolicy.Order(ActiveSheets(p).Concat(fp),s=>s.Kind,FlowPolicy.SheetKindOrder(p.Active.SheetOrder.Select(g=>g.Kind)))).ToList();string config=Path.Combine(Output(p),"emissao.config.json");
            var gaTit=(ArranjoLer(p)?.Sheets??new List<ArranjoFolha>()).ToDictionary(s=>Path.GetFullPath(s.File),s=>string.IsNullOrEmpty(s.Title)?ArranjoTitulo:s.Title,StringComparer.OrdinalIgnoreCase);
            string Title(SheetRecord s)=>s.Code+" - "+(s.Kind==PlanificacaoPolicy.Kind?PlanificacaoPolicy.Title:s.Kind==ArranjoKind&&gaTit.TryGetValue(Path.GetFullPath(s.File),out var t)?t:Path.GetFileNameWithoutExtension(s.File));
            Save(config,new{contract="rmv1.emission.config",schemaVersion=1,mode="hybrid_emission_only",modelPath=Model,modelGuid=p.ModelGuid,detailsRoot=Path.Combine(Path.GetDirectoryName(Model),Path.GetFileNameWithoutExtension(Model)),
                outputRoot=Path.Combine(Output(p),"emissoes"),profile=p.ActiveProfile,scopeHandles=p.Active.Handles,globalNumberingAllowed=false,fabricationGenerationAllowed=false,
                projectCode=meta.ProjectCode,projectName=meta.ProjectName,revision=meta.Revision,issueType=meta.IssueType,maximumPlateSheets=p.Active.MaximumPlateSheets>0?p.Active.MaximumPlateSheets:200,
                sheets=sheets.Select(s=>new{sourceDwg=s.File,code=s.Code,kind=s.Kind,title=Title(s)}).ToList(),
                planificacaoEvidence=fp.Count>0?new{path=fpState,sha256=Hash(fpState).ToLowerInvariant()}:null,
                arranjoEvidence=ga.Count>0?new{path=ArranjoEstado(p),sha256=Hash(ArranjoEstado(p)).ToLowerInvariant()}:null,
                // NC DSTV-DXF das chapas PAGCH (registrados com hash na geração): produto de fabricação em "04 - DXF Chapas"
                existingFabricationFiles=fp.Count==0?new List<object>():(PlanificacaoFlow.Read(p)?.NcFiles??new()).Where(n=>File.Exists(n.File)).GroupBy(n=>n.File,StringComparer.OrdinalIgnoreCase).Select(g=>g.First())
                    .Select(n=>(object)new{kind="dxf",path=n.File,item=n.Mark,sha256=n.Sha256.ToLowerInvariant(),sourceModelSha256=Hash(Model).ToLowerInvariant(),nativeValidationState="current"}).ToList(),
                materialsJson=Path.Combine(Output(p),"materiais","materiais.json"),materialsCsv=Path.Combine(Output(p),"materiais","materiais-modelo.csv")});
            return EmissionHost.Execute(config,python);
        }
    }
}
