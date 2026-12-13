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
        /// <summary>Modelo movido (outra pasta/PC): regrava o ModelPath do cadastro (.rmv1.fluxo.json) quando o GUID e o nome do DWG
        /// conferem, antes de o Flow ler/validar. Todas as entradas passam por GuardSaved. Registro em &lt;saída&gt;\migracao-caminho.log.</summary>
        public static void SyncModelPath()
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;if(doc==null||!File.Exists(Model))return;
            var p=FlowStore.Read(Model);
            if(!FlowPolicy.RebaseModelPath(p,Model,doc.Database.FingerprintGuid.ToString(),out string previous))return;
            FlowStore.Save(p);
            try
            {
                string log=Path.Combine(FlowStore.Output(Model,p.ActiveProfile??"TANQUE"),"migracao-caminho.log");Directory.CreateDirectory(Path.GetDirectoryName(log));
                File.AppendAllText(log,JsonSerializer.Serialize(new{utc=DateTime.UtcNow,de=previous,para=Model,modelGuid=p.ModelGuid,cadastro=FlowStore.ConfigPath(Model)})+Environment.NewLine,new UTF8Encoding(false));
            }catch{}
            doc.Editor.WriteMessage("\nAS RM 1.1: modelo movido; cadastro atualizado de "+previous+" para "+Model+".\n");
        }
        public static FlowProject EnsureConfig(bool wholeModel=false)
        {
            GuardSaved();var doc=AcApp.DocumentManager.MdiActiveDocument;
            var p=FlowStore.Read(Model);
            if(p!=null)return p;
            string previous=Model+".pagfluxo.json";
            if(File.Exists(previous))
            {
                p=JsonSerializer.Deserialize<FlowProject>(File.ReadAllText(previous));
                FlowPolicy.Validate(p,Model,doc.Database.FingerprintGuid.ToString());
                Save(FlowStore.ConfigPath(Model)+".origem.json",new{source=previous,sha256=Hash(previous),importedAtUtc=DateTime.UtcNow});
            }
            else
            {
                p=new FlowProject{ModelPath=Model,ModelGuid=doc.Database.FingerprintGuid.ToString(),ActiveProfile="TANQUE"};
                p.Profiles["TANQUE"]=FlowPolicy.Defaults("TANQUE");
                p.Active.WholeModel=wholeModel;
                if(wholeModel)p.Active.Handles=FlowPolicy.ScopeWithDevelopments(p.Active,NativeModel.Read().Parts);
            }
            FlowStore.Save(p);return p;
        }
        /// <summary>26/10/2026 (1.1.1): perfil inicial (Tanque, modelo completo) SÓ EM MEMÓRIA para a janela Perfil e opções;
        /// é gravado apenas quando o usuário clica em Salvar opções. EnsureConfig grava na hora (usado quando já há cadastro).</summary>
        public static FlowProject DraftConfig()=>DraftConfig(out _);
        /// <summary>28/10/2026 (ensaio, item 3): o perfil inicial segue o conteúdo do DWG (OptionsPolicy.SuggestProfile: guarda-corpo do
        /// plugin = plataforma; chapas PAGCH = tanque). Sem sugestão continua "Tanque" como padrão, e a janela pede confirmação ao salvar.</summary>
        public static FlowProject DraftConfig(out string suggested)
        {
            GuardSaved();var doc=AcApp.DocumentManager.MdiActiveDocument;
            suggested=null;try{suggested=OptionsPolicy.SuggestProfile(Tags());}catch{}
            string profile=suggested??"TANQUE";
            var p=new FlowProject{ModelPath=Model,ModelGuid=doc.Database.FingerprintGuid.ToString(),ActiveProfile=profile};
            p.Profiles[profile]=OptionsPolicy.NewProfile(profile);
            p.Active.Handles=FlowPolicy.ScopeWithDevelopments(p.Active,NativeModel.Read().Parts);
            return p;
        }
        /// <summary>Etiquetas do atributo 9 das peças do modelo (só leitura): RMV1GC:/RMV1CE:/PAGPE: (guarda-corpo), PAGCH: (chapas do Revit).</summary>
        static List<string> Tags()
        {
            var tags=new List<string>();
            using(new DocumentAccess(null,true))
            {
                DatabaseManager.GetModelObjectIds(out AsId[] ids);
                foreach(var id in ids??Array.Empty<AsId>())
                {
                    using var aberto=DatabaseManager.Open(id);   // descartado ao fim da volta, dentro do DocumentAccess (A-4)
                    if(aberto is not AtomicElement part)continue;
                    try{string t=part.GetUserAttribute(9);if(!string.IsNullOrEmpty(t))tags.Add(t);}catch{}
                }
            }
            return tags;
        }
        public static FlowProject Configure(JsonElement args)
        {
            GuardSaved();var doc=AcApp.DocumentManager.MdiActiveDocument;
            string profile=args.GetProperty("profile").GetString();
            if(!FlowPolicy.Profiles.Contains(profile))throw new InvalidOperationException("Perfil não reconhecido.");
            var prior=FlowStore.Read(Model);var p=prior==null?new FlowProject{ModelPath=Model,ModelGuid=doc.Database.FingerprintGuid.ToString()}:JsonSerializer.Deserialize<FlowProject>(JsonSerializer.Serialize(prior));
            if(!p.ModelPath.Equals(Model,StringComparison.OrdinalIgnoreCase)||p.ModelGuid!=doc.Database.FingerprintGuid.ToString())throw new InvalidOperationException("Configuração pertence a outro DWG.");
            p.ActiveProfile=profile;if(!p.Profiles.ContainsKey(profile))p.Profiles[profile]=FlowPolicy.Defaults(profile);
            var settings=p.Active;
            bool all=args.TryGetProperty("wholeModel",out var whole)&&whole.GetBoolean();
            bool explicitHandles=args.TryGetProperty("handles",out var scopeHandles)&&scopeHandles.ValueKind==JsonValueKind.Array&&scopeHandles.GetArrayLength()>0;
            if(all==explicitHandles)throw new InvalidOperationException("Informe exatamente um escopo: wholeModel=true ou handles explícitos; não são herdados de outra configuração.");
            if(profile=="PLATAFORMA_GUARDA_CORPO"&&!all)throw new InvalidOperationException("A rotina de plataforma exige o modelo completo. Use o perfil de estrutura para lotes separados.");
            settings.WholeModel=all;
            void Bool(string key,Action<bool> setter){if(args.TryGetProperty(key,out var x))setter(x.GetBoolean());}
            Bool("plates",x=>settings.Plates=x);Bool("beams",x=>settings.Beams=x);Bool("assemblies",x=>settings.Assemblies=x);
            Bool("connectionSheets",x=>settings.ConnectionSheets=x);Bool("includeRailing",x=>settings.IncludeRailing=x);Bool("includeStairs",x=>settings.IncludeStairs=x);
            Bool("fillMissingMarks",x=>settings.FillMissingMarks=x);Bool("plateDevelopments",x=>settings.DisablePlateDevelopments=!x);Bool("mergePartSheets",x=>settings.SeparatePartSheets=!x);
            if(args.TryGetProperty("platform",out var platform)){
                if(profile!="PLATAFORMA_GUARDA_CORPO"||!all)throw new InvalidOperationException("As etapas da plataforma exigem seu perfil e o modelo completo.");
                var allowed=new HashSet<string>(new[]{"arrangement","elevations","bases","tables","annotations","dimensions","quality","pdf","dwg","nc","compact","aiReview"},StringComparer.Ordinal);
                foreach(var property in platform.EnumerateObject())if(!allowed.Contains(property.Name)||property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))throw new InvalidOperationException("Etapa da plataforma desconhecida/inválida.");
                settings.Platform=JsonSerializer.Deserialize<PlatformSettings>(platform.GetRawText(),new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            }
            if(args.TryGetProperty("maximumPlateSheets",out var limit)){settings.MaximumPlateSheets=limit.GetInt32();if(settings.MaximumPlateSheets<0||settings.MaximumPlateSheets>99)throw new InvalidOperationException("Limite de chapas deve estar entre0 e99.");}
            if(args.TryGetProperty("handles",out var hh))settings.Handles=hh.EnumerateArray().Select(x=>x.GetString()).ToList();
            if(settings.WholeModel)settings.Handles=FlowPolicy.ScopeWithDevelopments(settings,NativeModel.Read().Parts);
            settings.PreserveItem=true;
            if(args.TryGetProperty("sheetOrder",out var order))settings.SheetOrder=JsonSerializer.Deserialize<List<SheetGroup>>(order.GetRawText(),new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            FlowPolicy.Validate(p,Model,doc.Database.FingerprintGuid.ToString());FlowStore.Save(p);
            if(args.TryGetProperty("issue",out var issue))
            {
                var value=JsonSerializer.Deserialize<IssueSettings>(issue.GetRawText(),new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
                Save(Model+".rmv1.obra.json",value);
            }
            return p;
        }
    }
}
