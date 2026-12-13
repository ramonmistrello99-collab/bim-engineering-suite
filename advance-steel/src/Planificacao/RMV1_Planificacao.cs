// R.M.V1: grupo "planificacao" no fluxo passo a passo (Gerar / Verificar / Entregar). Folhas FP = PAG_Chapas.Detalhamento.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DocumentManagement;
using RMV1.Fluxos;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using AsId=Autodesk.AdvanceSteel.CADLink.Database.ObjectId;

namespace RMV1
{
    public static class PlanificacaoFlow
    {
        const int Atrib=9;   // PAGold.Chapas.Gerador.ATRIB (etiqueta "PAGCH:<id>")
        public static string StatePath(FlowProject p)=>Path.Combine(Runtime.Output(p),"planificacao.json");
        /// <summary>Handles das peças com etiqueta PAGCH (chapas de caldeiraria criadas pelo plano do Revit).</summary>
        public static List<string> PagchHandles()
        {
            var r=new List<string>();
            using var access=new DocumentAccess(null,true);
            DatabaseManager.GetModelObjectIds(out AsId[] ids);
            foreach(var id in ids??Array.Empty<AsId>())
            {
                using var aberto=DatabaseManager.Open(id);   // descartado ao fim da volta, dentro do DocumentAccess (A-4)
                if(aberto is not AtomicElement ae)continue;
                string t=null;try{t=ae.GetUserAttribute(Atrib);}catch{}
                if(!string.IsNullOrEmpty(t)&&t.StartsWith(PlanificacaoPolicy.Tag,StringComparison.Ordinal))r.Add(ae.Handle);
            }
            return r;
        }
        /// <summary>Gancho de FlowPolicy.PlateDevelopmentHandles: PAGCH saem das pranchas nativas (perfis de equipamento, grupo ligado).
        /// Plataforma e projetos com o grupo desligado ficam como antes. Sem PAGCH = conjunto vazio (inventário e plano inalterados).</summary>
        public static ISet<string> ExcludedFromNative()
        {
            try
            {
                string model=Runtime.Model;if(!File.Exists(model))return null;
                var p=FlowStore.Read(model);
                if(p==null||p.ActiveProfile=="PLATAFORMA_GUARDA_CORPO"||!p.Profiles.TryGetValue(p.ActiveProfile??"",out var s)||s.DisablePlateDevelopments)return null;
                return new HashSet<string>(PagchHandles(),StringComparer.OrdinalIgnoreCase);
            }
            catch{return null;}
        }
        /// <summary>Habilitado automaticamente quando o escopo do perfil tem chapas PAGCH (desligável por DisablePlateDevelopments).</summary>
        public static bool Enabled(FlowProject p)
        {
            if(p.Active.DisablePlateDevelopments)return false;
            var h=PagchHandles();
            return h.Count>0&&(p.Active.WholeModel||h.Any(x=>p.Active.Handles.Contains(x,StringComparer.OrdinalIgnoreCase)));
        }
        /// <summary>Escopo sem chapas/vigas nativas e com chapas PAGCH: o fluxo trabalha só com o grupo planificacao.</summary>
        public static bool FpOnly(FlowProject p)=>Enabled(p)&&FlowPolicy.NativeScopeEmpty(p.Active,NativeModel.Read().Parts);
        /// <summary>Numera pelo AS só quando há chapas PAGCH sem marca (a numeração do AS mantém as marcas existentes - cópia V9:
        /// 0 de 439 mudaram); salva o modelo. Antes das pranchas nativas, para o plano não acusar numeração desatualizada.</summary>
        public static string NumberIfNeeded()
        {
            var pagch=new HashSet<string>(PagchHandles(),StringComparer.OrdinalIgnoreCase);
            int sem=NativeModel.Read().Parts.Count(x=>pagch.Contains(x.Handle)&&!FlowPolicy.ValidMark(x.Item));
            if(sem==0)return null;
            using(var atual=Autodesk.AdvanceSteel.Services.EqualPartsParameters.GetCurrentParameters())
            using(var pr=new Autodesk.AdvanceSteel.Services.EqualPartsParameters(atual))
            {
                pr.DetectSingleParts=true;pr.DetectMainParts=true;pr.AllowUsingPickFirstSelection=false;
                pr.ShowWarningForTooManyObjects=false;pr.ShowWarningForPreventDuplication=false;pr.SetAsCurrent();
            }
            using(var da=new DocumentAccess(null,false))
            {
                Autodesk.AdvanceSteel.Services.EqualParts.RunEqualPartsDetection(out var pp,out var sp,out var mp);
                da.Commit();foreach(var r in new[]{pp,sp,mp})r?.Dispose();
            }
            if(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD"))!=0)AcApp.DocumentManager.MdiActiveDocument.Editor.Command("_.QSAVE");
            int resto=NativeModel.Read().Parts.Count(x=>pagch.Contains(x.Handle)&&!FlowPolicy.ValidMark(x.Item));
            if(resto>0)throw new InvalidOperationException(resto+" chapa(s) PAGCH continuam sem marca depois da numeração do AS; conferir no AS.");
            return sem+" chapa(s) PAGCH sem marca numerada(s) pelo AS (marcas existentes preservadas).";
        }
        public static (string Python,string Script,string Qa,string Prototype) Tools()
        {
            string dir=Path.GetDirectoryName(typeof(PlanificacaoFlow).Assembly.Location);
            string python=Runtime.Dependency("pythonExecutable");
            if(!File.Exists(python))throw new InvalidOperationException("Python configurado não encontrado. Verifique dependencias.json do AS RM 1.1.");
            string script=new[]{Path.Combine(dir,"scripts","gerar_folhas_planificacao.py"),Path.Combine(Runtime.Home,"scripts","gerar_folhas_planificacao.py")}.FirstOrDefault(File.Exists)
                ??throw new InvalidOperationException("gerar_folhas_planificacao.py não encontrado no pacote AS RM 1.1.");
            string qa=new[]{Path.Combine(dir,"Legacy","AdvanceSteel","Qualidade","qa_pranchas.py"),Path.Combine(Runtime.Home,"bin","Legacy","AdvanceSteel","Qualidade","qa_pranchas.py")}.FirstOrDefault(File.Exists)??"";
            string proto=new[]{@"C:\ProgramData\Autodesk\Advance Steel 2027\BRA\Shared\Support\Prototypes\ASDETPROTO-PAGOLD-A1.dwg"}.FirstOrDefault(File.Exists)
                ??throw new InvalidOperationException("Protótipo ASDETPROTO-PAGOLD-A1.dwg não encontrado.");
            return (python,script,qa,proto);
        }
        /// <summary>Roda um script Python do pacote com o mesmo Python e tempo limite do gerador das FP (usado pela soldagem do tanque, em FluxoHost,
        /// sem dependência nova de src/Chapas).</summary>
        public static string RodaScript(string script,params string[] args)=>PAGold.Chapas.Processo.RodaPython(Tools().Python,script,PAGold.Chapas.Processo.MinutosGerador*60000,args);
        /// <summary>Gera as folhas FP (sem renumerar: o fluxo preserva ITEM), salva o modelo se o NC o sujou e registra a evidência.</summary>
        public static FpEvidence Generate(FlowProject p)
        {
            var t=Tools();
            string log=PAGold.Chapas.Detalhamento.Executa(t.Python,t.Script,t.Qa,t.Prototype,false);
            if(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD"))!=0)AcApp.DocumentManager.MdiActiveDocument.Editor.Command("_.QSAVE");
            string folder=PlanificacaoPolicy.Folder(Runtime.Model);
            var sheets=PlanificacaoPolicy.ReadSheets(folder);
            if(sheets.Count==0)throw new InvalidOperationException("O detalhamento das chapas não produziu folhas de planificação: "+folder);
            foreach(var s in sheets)s.Sha256=Runtime.Hash(s.File);
            var masses=PlanificacaoPolicy.ReadMasses(folder);
            var e=new FpEvidence{Errors=PlanificacaoPolicy.ReadErrors(folder),Masses=masses,NcFiles=PlanificacaoPolicy.NcFiles(folder,masses,Runtime.Hash),Folder=folder,ModelPath=Runtime.Model,ModelSha256=Runtime.Hash(Runtime.Model),Sheets=sheets,GeneratedUtc=DateTime.UtcNow.ToString("O"),Log=log,
                ExpectedMarks=PlanificacaoPolicy.ExpectedMarks(Path.Combine(folder,"chapas.detalhe.json"),p.Active.WholeModel?null:p.Active.Handles)};
            Runtime.Save(StatePath(p),e);return e;
        }
        public static FpEvidence Read(FlowProject p)
        {
            var e=PlanificacaoPolicy.Load(StatePath(p));
            if(PlanificacaoPolicy.Rebase(e,Runtime.Model))Runtime.Save(StatePath(p),e);   // modelo movido: caminhos da evidência na pasta nova
            return e;
        }
        /// <summary>Chapas PAGCH sem massa nativa (ex.: chapa torcida do AS): massa pela planificação registrada na evidência FP,
        /// marcada como origem "planificacao". Só preenche o que o AS não deu; nunca substitui massa nativa nem usa zero.</summary>
        public static int FillMasses(FlowProject p,List<RMV1.Materials.MaterialInstance> parts,IEnumerable<string> developments)
        {
            var e=Enabled(p)?Read(p):null;if(e==null)return 0;
            var dev=new HashSet<string>(developments,StringComparer.OrdinalIgnoreCase);int n=0;
            foreach(var part in parts.Where(x=>dev.Contains(x.Handle)&&!(x.UnitMassKg>0)))
            {
                var m=PlanificacaoPolicy.MassFor(e,part.Item);
                if(m.HasValue){part.UnitMassKg=m;part.MassSource=PlanificacaoPolicy.Kind;n++;}
            }
            return n;
        }
        /// <summary>Pendências do grupo para a conferência (vazio quando o grupo não se aplica).</summary>
        public static List<string> Issues(FlowProject p)
        {
            if(!Enabled(p))return new();
            var e=Read(p);
            if(e==null)return new(){"Folhas de planificação das chapas (FP) ainda não geradas; use Gerar pranchas."};
            var issues=PlanificacaoPolicy.Issues(e,Runtime.Hash,p.Active.SheetOrder.Select(g=>g.Prefix));
            if(!string.Equals(e.ModelSha256,Runtime.Hash(Runtime.Model),StringComparison.OrdinalIgnoreCase))issues.Add("O modelo mudou depois das folhas de planificação; gere novamente.");
            issues.AddRange(PlanificacaoPolicy.NcIssues(e,Runtime.Hash));   // NC DSTV-DXF de cada marca: produto de fabricação da entrega
            // Só leitura de arquivos JSON/hash: não abre as folhas FP (banco lateral) nem escreve no modelo. O código (DRAWING_NO) vem da
            // especificação do desenhador gravada na geração e o hash da folha garante que ela não mudou desde então.
            return issues;
        }
        public static List<SheetRecord> Sheets(FlowProject p)
        {
            var e=Enabled(p)?Read(p):null;
            return e==null?new():e.Sheets.Select(s=>new SheetRecord{File=s.File,Code=s.Code,Kind=PlanificacaoPolicy.Kind}).ToList();
        }
    }
}
