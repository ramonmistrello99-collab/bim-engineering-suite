// Local MCP bridge: typed requests, native API callbacks, no mouse, keyboard, COM, SendCommand or arbitrary code.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using RMV1.Fluxos;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace RMV1
{
    public static class ApiBridge
    {
        static readonly string SessionId=Environment.ProcessId+"-"+Guid.NewGuid().ToString("N");
        static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"R.M.V1","API",SessionId);
        static DateTime next;static bool busy,stopped;
        static readonly HashSet<string> Reads=new(StringComparer.Ordinal){"inspect","plan","materials-plan","verify","drawing-data","platform-status"};
        static readonly HashSet<string> Writes=new(StringComparer.Ordinal){"configure","adopt","generate","materials-apply","deliver","platform-generate","platform-materials","platform-deliver","platform-full","platform-tags","platform-resume","platform-refine","fill-missing-marks"};
        static readonly DateTime Started=DateTime.UtcNow;
        static readonly FileHashCache ModelHashes=new(p=>Runtime.Hash(p).ToLowerInvariant());
        static readonly Lazy<string> AssemblyHash=new(()=>Runtime.Hash(typeof(ApiBridge).Assembly.Location));
        static readonly string[] Actions=Reads.Concat(Writes).OrderBy(x=>x).ToArray();
        // 01/11/2026 (ensaio): o cliente lê o resultado enquanto espera; File.Move sobre o arquivo aberto falhava, o catch engolia e o
        // pedido ficava "running" para sempre, sem a causa (ex.: "Falta o cadastro desta plataforma"). Repete como o diário do job.
        static void Write(string file,object value)=>ArquivoRepetido.Repetir(()=>Runtime.Save(file,value));
        static string Digest(byte[] value)=>Convert.ToHexString(SHA256.HashData(value)).ToLowerInvariant();
        static string Full(string path)=>Path.GetFullPath(path);
        static bool Same(string a,string b)=>Full(a).Equals(Full(b),StringComparison.OrdinalIgnoreCase);
        static bool GuidSame(string a,string b)=>Guid.TryParse(a,out var x)&&Guid.TryParse(b,out var y)&&x==y;
        static void Need(bool value,string message){if(!value)throw new InvalidOperationException(message);}
        static string S(JsonElement obj,string key)=>obj.GetProperty(key).GetString();
        public static string SessionDirectory=>Folder;
        public static void Stop()
        {
            stopped=true;
            try{Write(Path.Combine(Folder,"session.json"),new{contract="rmv1.api.session",version=1,sessionId=SessionId,pid=Environment.ProcessId,ready=false,status="stopped",updatedAtUtc=DateTime.UtcNow});}catch{}
        }
        // Called from AutoCAD's native Idle event. The client never controls a foreground window.
        public static async void Poll()
        {
            try{await PollSafe();}
            catch(System.Exception error)
            {
                busy=false;
                try{Write(Path.Combine(Folder,"bridge-error.json"),new{status="failed",error=error.ToString(),atUtc=DateTime.UtcNow});}catch{}
            }
        }
        static async Task PollSafe()
        {
            if(stopped||busy||DateTime.UtcNow<next)return;next=DateTime.UtcNow.AddSeconds(2);
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            if(doc==null||!File.Exists(doc.Name))return;
            string model=Full(doc.Name),guid=doc.Database.FingerprintGuid.ToString();
            // Usa a mesma regra do botão nativo: mudar a vista não exige salvar
            // novamente o DWG nem invalidar as provas; alterações de objetos exigem.
            bool dirty=FlowPolicy.UnsavedObjectChanges(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD")));
            string modelHash;
            try{modelHash=ModelHashes.Read(model);}catch{return;}
            Directory.CreateDirectory(Path.Combine(Folder,"requests"));Directory.CreateDirectory(Path.Combine(Folder,"results"));Directory.CreateDirectory(Path.Combine(Folder,"running"));
            Write(Path.Combine(Folder,"session.json"),new{contract="rmv1.api.session",version=1,sessionId=SessionId,pid=Environment.ProcessId,
                build=typeof(ApiBridge).Assembly.GetName().Name,pluginVersion=Release.Version,assemblySha256=AssemblyHash.Value,
                modelPath=model,modelGuid=guid,modelSha256=modelHash,dirty,ready=doc.Editor.IsQuiescent,
                startedAtUtc=Started,updatedAtUtc=DateTime.UtcNow,queueDirectory=Folder,jobActive=PlatformExecutor.IsBusy,jobStatusPath=PlatformExecutor.Journal,jobModelPath=PlatformExecutor.BoundModel,jobModelGuid=PlatformExecutor.BoundGuid,
                performance=new{fullModelHashReads=ModelHashes.FullReads,modelHashCacheHits=ModelHashes.CacheHits,modelBytesRead=ModelHashes.BytesRead,
                    lastModelHashMilliseconds=ModelHashes.LastReadMilliseconds,modelHashCheckedAtUtc=ModelHashes.LastCheckedUtc,idleHashMaximumAgeSeconds=30},
                actions=Actions,transport="local-file-queue/native-API",uiAutomation=false});
            if(!doc.Editor.IsQuiescent)return;
            string pending=Directory.EnumerateFiles(Path.Combine(Folder,"requests"),"*.json").OrderBy(p=>p,StringComparer.Ordinal).FirstOrDefault();
            if(pending==null)return;
            busy=true;
            string id=null,sha=null,resultPath=null,running=null;JsonDocument parsed=null;bool preserveReceipt=false;
            try
            {
                Need(new FileInfo(pending).Length<=65536,"Pedido excede o limite de 64KB.");
                byte[] bytes=File.ReadAllBytes(pending);sha=Digest(bytes);parsed=JsonDocument.Parse(bytes);var request=parsed.RootElement;
                var keys=new HashSet<string>();foreach(var property in request.EnumerateObject())Need(keys.Add(property.Name),"Chave JSON repetida.");
                Need(S(request,"contract")=="rmv1.api.request"&&request.GetProperty("version").GetInt32()==1,"Contrato API desconhecido.");
                id=S(request,"requestId");Need(Guid.TryParseExact(id,"N",out _),"requestId deve ser UUID hex de32 caracteres.");
                Need(Path.GetFileNameWithoutExtension(pending)==id,"Nome do pedido diverge do requestId.");
                resultPath=Path.Combine(Folder,"results",id+".json");
                preserveReceipt=File.Exists(resultPath);
                Need(S(request,"sessionId")==SessionId,"Pedido de outra sessão.");
                Need(Same(S(request,"modelPath"),model)&&GuidSame(S(request,"modelGuid"),guid),"Pedido pertence a outro modelo; o documento ativo não será trocado.");
                string action=S(request,"action");Need(Reads.Contains(action)||Writes.Contains(action),"Ação não permitida; não há execução de código ou comandos livres.");
                // Recompute even when length/timestamps match: a cached Idle snapshot
                // must never authorize a request against changed file contents.
                modelHash=ModelHashes.Read(model,force:true);
                Need(!PlatformExecutor.IsBusy||action=="platform-status","Execução em andamento. Consulte rmv1_job para progresso/cancelamento entre etapas.");
                if(File.Exists(resultPath))
                {
                    using var prior=JsonDocument.Parse(File.ReadAllText(resultPath));
                    Need(S(prior.RootElement,"requestSha256")==sha,"requestId reutilizado com conteúdo diferente.");
                    File.Move(pending,Path.Combine(Folder,"running",id+".duplicate.json"),true);return;
                }
                if(Writes.Contains(action))
                {
                    Need(!dirty,"Salve o modelo antes de alterar.");PlatformExecutor.GuardIdle();
                    Need(request.TryGetProperty("expectedModelSha256",out var expected)&&expected.GetString()?.ToLowerInvariant()==modelHash,"O modelo mudou desde a inspeção; inspecione antes de alterar.");
                    if(action!="configure")
                    {
                        var p=FlowStore.Read(model);Need(p!=null,"Configure o perfil e escopo AS RM 1.1 deste modelo antes de autorizar alterações pela API.");
                        FlowPolicy.Validate(p,model,guid);
                        if(action.StartsWith("platform-",StringComparison.Ordinal))Need(p.ActiveProfile=="PLATAFORMA_GUARDA_CORPO","A operação exige o perfil Plataforma e guarda-corpo.");
                        else if(action!="fill-missing-marks")Need(p.ActiveProfile!="PLATAFORMA_GUARDA_CORPO","Use a ação específica da plataforma para este perfil.");
                    }
                }
                running=Path.Combine(Folder,"running",id+".json");File.Move(pending,running,false);
                Write(resultPath,new{contract="rmv1.api.result",version=1,requestId=id,sessionId=SessionId,requestSha256=sha,status="running",modelPath=model,modelGuid=guid,startedAtUtc=DateTime.UtcNow});
                object data=null;
                async Task Execute(object unused)
                {
                    Need(AcApp.DocumentManager.MdiActiveDocument==doc&&Same(doc.Name,model)&&GuidSame(doc.Database.FingerprintGuid.ToString(),guid),"Documento ativo mudou antes da execução.");
                    if(Writes.Contains(action))Runtime.GuardSaved();
                    Need(!Writes.Contains(action)||Runtime.Hash(model).ToLowerInvariant()==modelHash,"Modelo mudou antes da execução.");
                    data=action switch
                    {
                        "inspect"=>new{modelPath=model,modelGuid=guid,modelSha256=Runtime.Hash(model),inventory=Runtime.Inventory(),sheets=Runtime.RegisteredSheets()},
                        "plan"=>Runtime.Plan(FlowRunner.Current()),"drawing-data"=>Runtime.DrawingDiagnostics(),"configure"=>Runtime.Configure(request.GetProperty("arguments")),
                        "materials-plan"=>Runtime.Materials(false),"verify"=>Runtime.Verify(),"adopt"=>Runtime.Adopt(),
                        "generate"=>Runtime.Generate(false),"materials-apply"=>Runtime.Materials(true),
                        "platform-generate"=>PlatformJob.Start(),"platform-status"=>PlatformJob.Status(),
                        "platform-materials"=>PlatformExecutor.Start("materials"),"platform-deliver"=>PlatformExecutor.Start("deliver"),
                        "platform-full"=>PlatformExecutor.Start("full"),"platform-tags"=>PlatformExecutor.Start("tags"),
                        "platform-resume"=>PlatformExecutor.Resume(),"fill-missing-marks"=>FlowRunner.FillMissingMarks(),
                        "platform-refine"=>PlatformExecutor.Start("refine"),
                        "deliver"=>new{report=Runtime.Deliver(null)},_=>throw new InvalidOperationException("Ação fora da whitelist.")
                    };
                    await Task.CompletedTask;
                }
                // Generate requires a document command context, not a simulated command line or UI focus.
                if(action=="materials-plan"||action=="materials-apply"||action=="deliver"||action.StartsWith("platform-",StringComparison.Ordinal))
                    await Execute(null); // Application context permits native read-only drawing documents.
                else await AcApp.DocumentManager.ExecuteInCommandContextAsync(Execute,null);
                if(action=="generate"&&Runtime.Issue().IncludeBom)
                {
                    // 31/10/2026 (revisão de código): o passo das vistas (nome, legenda do tubo, rótulos em português, nota) saiu de GenerateFinish e roda em FinishStages (botão);
                    // esta rota da API também precisa dele ANTES da lista, que sela o hash das folhas. Fora do callback de comando: Open só funciona no contexto de aplicação.
                    Runtime.VistasNativas(Runtime.EnsureConfig(true));
                    data=new{native=data,materials=Runtime.Materials(true)};
                }
                Write(resultPath,new{contract="rmv1.api.result",version=1,requestId=id,sessionId=SessionId,requestSha256=sha,status="success",modelPath=model,modelGuid=guid,modelSha256=Runtime.Hash(model),data,finishedAtUtc=DateTime.UtcNow});
            }
            catch(System.Exception error)
            {
                try
                {
                    if(resultPath!=null&&!string.IsNullOrEmpty(id)&&!preserveReceipt)Write(resultPath,new{contract="rmv1.api.result",version=1,requestId=id,sessionId=SessionId,requestSha256=sha,status="failed",modelPath=model,modelGuid=guid,error=error.ToString(),finishedAtUtc=DateTime.UtcNow});
                    else Write(Path.Combine(Folder,"rejected-"+DateTime.UtcNow.Ticks+".json"),new{status="failed",error=error.Message});
                    if(running==null&&File.Exists(pending))File.Move(pending,Path.Combine(Folder,"running",Path.GetFileNameWithoutExtension(pending)+".rejected.json"),true);
                }
                catch{}
            }
            finally{parsed?.Dispose();busy=false;}
        }
    }
}
