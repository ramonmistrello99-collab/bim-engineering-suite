using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.Modelling;
using Autodesk.AdvanceSteel.DocumentManagement;
using RMV1.Fluxos;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace RMV1
{
    public static partial class PlatformExecutor
    {
        static string Config()
        {
            string file=RMV1.Base.Painel.Obra.Achar(Runtime.Model);
            if(file==null)throw new InvalidOperationException("Falta o cadastro desta plataforma. Na aba AS RM 1.1, acesse Projeto > Cadastro da plataforma, confira os dados e clique em Salvar antes de executar o fluxo.");return file;
        }
        static string Work(string config)=>Text(Read(config),"trabalho");
        static string OptionalHash(string file)=>File.Exists(file)?Runtime.Hash(file):"absent";
        static string Latest(string config)
        {
            string pointer=Path.Combine(Work(config),".RMV1_Jobs","latest.json");
            if(File.Exists(pointer)){string file=Text(Read(pointer),"journal");if(Path.GetFullPath(file).StartsWith(Path.GetFullPath(Work(config))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&File.Exists(file))return file;}
            return new[]{"gerar_pranchas_job.json","lista_materiais_job.json"}.Select(n=>Path.Combine(Work(config),n)).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }
        static Dictionary<string,string> Geometry()
        {
            var native=NativeModel.Read();var answer=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            string P(Autodesk.AdvanceSteel.Geometry.Point3d p)=>string.Join(",",new[]{p.x,p.y,p.z}.Select(x=>Math.Round(x,6).ToString("R",CultureInfo.InvariantCulture)));
            using var access=new DocumentAccess(null,true);
            foreach(var part in native.Parts)
            {
                using var obj=DatabaseManager.Open(native.Ids[part.Handle]);string shape;   // descartado ao fim da volta (A-4, 29/10/2026)
                if(obj is Beam b){b.PhysCSStart.GetCoordSystem(out var o,out var x,out var y,out var z);shape=P(b.GetPointAtStart())+"|"+P(b.GetPointAtEnd())+"|"+string.Join(",",new[]{x.x,x.y,x.z,y.x,y.y,y.z,z.x,z.y,z.z}.Select(v=>v.ToString("R",CultureInfo.InvariantCulture)));}
                else{var plate=(PlateBase)obj;plate.GetBaseContourPolygon(0,out Autodesk.AdvanceSteel.Geometry.Point3d[] pts);shape=string.Join("|",pts.Select(P).OrderBy(s=>s,StringComparer.Ordinal));}
                answer[part.Handle]=Digest(part.Material+"|"+part.Signature+"|"+shape);
            }
            return answer;
        }
        static void CheckGeometry(Dictionary<string,string> before)
        {
            var after=Geometry();if(before.Count!=after.Count||before.Any(p=>!after.TryGetValue(p.Key,out var value)||value!=p.Value))throw new InvalidOperationException("Geometria/material das peças mudou durante a execução; pacote permanece em preparação.");
        }
        static JsonObject ConfigSnapshot(string config,FlowProject project)
        {
            var cfg=Read(config);cfg["rmv1_options"]=JsonSerializer.SerializeToNode(project.Active.Platform);
            if(File.Exists(Runtime.Model+".rmv1.obra.json")){
                var issue=Runtime.Issue();if(string.IsNullOrWhiteSpace(issue.ProjectCode)||string.IsNullOrWhiteSpace(issue.ProjectName)||string.IsNullOrWhiteSpace(issue.Revision))throw new InvalidOperationException("Complete os dados de emissão antes de gerar: Projeto > Dados de emissão (código, nome e revisão). Nada foi executado.");
                // 26/10/2026 (1.1.1): código/revisão viram nome do PDF; caractere inválido só falhava na etapa PDF, depois das etapas
                // nativas. Conferido antes de abrir a execução. Cadastro antigo sem "revisao"/"atributos_comuns" não gera mais NullReference.
                string invalid=OptionsPolicy.IssueFileNameIssue(issue.ProjectCode,issue.Revision);if(invalid!=null)throw new InvalidOperationException(invalid);
                cfg["projeto"]=issue.ProjectName;Node(cfg,"revisao")["rev"]=issue.Revision;Node(cfg,"revisao")["te"]=issue.IssueType;Node(cfg,"atributos_comuns")["PROJECT_NO"]=issue.ProjectCode;
                cfg["pdf_unico"]=issue.ProjectCode+"_REV"+issue.Revision+".pdf";
            }
            string folder=Path.GetDirectoryName(Runtime.Model)+Path.DirectorySeparatorChar;
            var paths=new List<string>{"trabalho","detalhes"};if(project.Active.Platform.Pdf)paths.Add("pdf");if(project.Active.Platform.Nc)paths.Add("nc");
            foreach(string k in paths)if(!Path.GetFullPath(Text(cfg,k)).StartsWith(folder,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Saída fora do projeto: "+k);
            if(!Path.GetFullPath(Text(cfg,"modelo")).Equals(Path.GetFullPath(Runtime.Model),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Cadastro pertence a outro modelo.");
            string expected=Path.Combine(Path.GetDirectoryName(Runtime.Model),Path.GetFileNameWithoutExtension(Runtime.Model),"Details");
            if(!Path.GetFullPath(Text(cfg,"detalhes")).Equals(expected,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("A pasta Details não pertence ao modelo ativo.");
            return cfg;
        }
        public static object Start(string mode="generate")=>Start(mode,null);
        /// <summary>11/11/2026 (MCP fluxo_etapas): etapas AVULSAS como job (mesmo diário, job.log, trava e conferência final de marcas e
        /// geometria dos botões), ex.: notas,pdf depois de recriar uma folha de montagem. A lista já vem validada por
        /// <see cref="EtapasAvulsas"/> (só etapas que tratam folhas já existentes; nada que numere, crie folha do AS ou entregue).</summary>
        public static object StartStages(IReadOnlyList<string> stages)
        {
            if(stages==null||stages.Count==0)throw new InvalidOperationException("Nenhuma etapa para executar.");
            return Start(EtapasAvulsas.Mode,stages.ToList());
        }
        static object Start(string mode,List<string> explicitStages)
        {
            Runtime.GuardSaved();GuardIdle();var project=FlowStore.Read(Runtime.Model);
            if(project?.ActiveProfile!="PLATAFORMA_GUARDA_CORPO")throw new InvalidOperationException("Este botão usa o fluxo da plataforma completa. Abra Projeto > Perfil e opções, escolha \"Plataforma e guarda-corpo\" (Plataforma completa) e clique em Salvar opções. Nada foi executado.");
            string blocked=JobPolicy.Blocker(mode,project.Active.Platform);if(blocked!=null)throw new InvalidOperationException(blocked);
            if(!project.Active.WholeModel)throw new InvalidOperationException("Confirme o modelo completo para a plataforma: abra Perfil e opções, selecione Plataforma e guarda-corpo e clique em Salvar opções.");
            FlowPolicy.Validate(project,Runtime.Model,AcApp.DocumentManager.MdiActiveDocument.Database.FingerprintGuid.ToString());
            string config=Config();RefreshInterrupted(Latest(config));string previous=Latest(config);
            if(previous!=null&&new[]{"running","awaiting_native_verification","awaiting_model_verification"}.Contains(Text(Read(previous),"status")))throw new InvalidOperationException("Existe uma execução sem conclusão confirmada deste modelo. Abra Avançado > Andamento: aguarde a conclusão, use Cancelar após a etapa ou, se ela foi interrompida, Retomar. Nada novo foi iniciado.");
            var cfg=ConfigSnapshot(config,project);LockHost();
            try
            {
                boundModel=Path.GetFullPath(Runtime.Model);boundGuid=AcApp.DocumentManager.MdiActiveDocument.Database.FingerprintGuid.ToString();
                string id=Guid.NewGuid().ToString("N"),dir=Path.Combine(Work(config),".RMV1_Jobs",id);Directory.CreateDirectory(dir);
                journal=Path.Combine(dir,"job.json");string snapshot=Path.Combine(dir,"obra.json");Write(snapshot,cfg);
                Runtime.Save(Path.Combine(dir,"marks-before.json"),PlatformJob.ReadMarks());Runtime.Save(Path.Combine(dir,"geometry-before.json"),Geometry());
                var stages=explicitStages??JobPolicy.Stages(mode,project.Active.Platform,RMV1.Base.Painel.FormGerar.GenerationStages.Split(','));
                string python=Runtime.Dependency("pythonExecutable");
                var state=new JsonObject{["contract"]="rmv1.platform.job",["version"]=2,["jobId"]=id,["operation"]=mode,["hostPid"]=Environment.ProcessId,["status"]="running",["modelPath"]=boundModel,["modelGuid"]=boundGuid,["sourceConfig"]=config,["configSha256"]=Runtime.Hash(config),["snapshotConfig"]=snapshot,["modelCheckpointSha256"]=Runtime.Hash(boundModel),["pythonExecutable"]=python,["cancelFile"]=Path.Combine(dir,"cancel.json"),["nextIndex"]=0,["completedSteps"]=0,["progressPercent"]=0,["startedUtc"]=DateTime.UtcNow,["steps"]=new JsonArray(stages.Select((s,i)=>(JsonNode)new JsonObject{["name"]=s,["index"]=i,["status"]="queued"}).ToArray()),["fabricationApproved"]=false};
                state["snapshotSha256"]=Runtime.Hash(snapshot);state["profileConfigSha256"]=OptionalHash(FlowStore.ConfigPath(boundModel));state["issueConfigSha256"]=OptionalHash(boundModel+".rmv1.obra.json");
                state["options"]=JsonSerializer.SerializeToNode(project.Active.Platform);
                Write(journal,state);Write(Path.Combine(Work(config),".RMV1_Jobs","latest.json"),new JsonObject{["journal"]=journal});Launch(python);return Read(journal);
            }catch{Unlock();throw;}
        }
        static void Launch(string python)
        {
            var state=Read(journal);string log=Path.Combine(Path.GetDirectoryName(journal),"job.log");
            var start=new ProcessStartInfo("powershell.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,WorkingDirectory=Runtime.Home};
            // 26/10/2026: o executor é Windows PowerShell. Herdando um PSModulePath que começa pelos módulos do
            // PowerShell 7 (Advance Steel aberto por um terminal pwsh), o 5.1 carrega Microsoft.PowerShell.Utility
            // 7.0.0.0 e perde cmdlets básicos (Get-FileHash): o job falhava na primeira linha sem causa visível.
            string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            start.Environment["PSModulePath"]=string.Join(";",new[]{
                Path.Combine(windows,"System32","WindowsPowerShell","v1.0","Modules"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindowsPowerShell","Modules")});
            foreach(string a in new[]{"-NoProfile","-ExecutionPolicy","Bypass","-File",Path.Combine(Engine,"Executar_Job_RMV1.ps1"),"-Job",journal})start.ArgumentList.Add(a);
            var p=new Process{StartInfo=start,EnableRaisingEvents=true};void Log(string s){if(s!=null)lock(gate){try{ArquivoRepetido.Repetir(()=>File.AppendAllText(log,s+Environment.NewLine,new UTF8Encoding(false)));}catch{}}}   // 28/10/2026 (item 13): exceção aqui (thread do processo) derrubava o AutoCAD
            p.OutputDataReceived+=(s,e)=>Log(e.Data);p.ErrorDataReceived+=(s,e)=>Log(e.Data==null?null:"ERRO: "+e.Data);p.Exited+=(s,e)=>{exitCode=p.ExitCode;ended=true;};
            if(Text(state,"status")!="running"){
                var history=state["attempts"] as JsonArray??new JsonArray();history.Add(new JsonObject{["status"]=Text(state,"status"),["error"]=Text(state,"error"),["nextIndex"]=state["nextIndex"]?.DeepClone(),["recordedUtc"]=DateTime.UtcNow});if(state["attempts"]==null)state["attempts"]=history;
            }
            state.Remove("finishedUtc");state.Remove("error");state.Remove("finishedWorkerUtc");
            state["status"]="running";state["workerStartedUtc"]=DateTime.UtcNow;Write(journal,state);ended=false;worker=p;
            if(!p.Start())throw new InvalidOperationException("Não foi possível iniciar o executor.");state=Read(journal);state["workerPid"]=p.Id;Write(journal,state);
            p.BeginOutputReadLine();p.BeginErrorReadLine();AcApp.Idle-=Check;AcApp.Idle+=Check;
            AcApp.DocumentManager.MdiActiveDocument.Editor.WriteMessage("\nAS RM 1.1: execução iniciada. Use Andamento. "+journal+"\n");
        }
        // 28/10/2026 (ensaio, item 13): o Idle nunca deixa escapar exceção para o AutoCAD. Falha ao ler/gravar o diário (OneDrive) depois das
        // repetições = aviso uma vez na linha de comando e nova tentativa em 5 s; o resultado continua indo para o Andamento.
        static DateTime nextCheckUtc;static bool checkWarned;
        static void Check(object sender,EventArgs args)
        {
            if(!ended||DateTime.UtcNow<nextCheckUtc)return;
            try{CheckNow();checkWarned=false;}
            catch(Exception e)
            {
                nextCheckUtc=DateTime.UtcNow.AddSeconds(5);
                if(!checkWarned){checkWarned=true;try{AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nAS RM 1.1: não foi possível ler ou gravar o diário da execução ("+e.Message+"). Nova tentativa a cada 5 s; o resultado aparece em Andamento.\n");}catch{}}
            }
        }
        static void CheckNow()
        {
            var state=Read(journal);
            // 26/10/2026: antes regravava o diário a CADA Idle enquanto outro DWG estava ativo (escrita contínua na pasta
            // do projeto, sincronizada pelo OneDrive). Agora grava uma vez, na transição.
            if(exitCode==0&&!Runtime.Model.Equals(boundModel,StringComparison.OrdinalIgnoreCase)){awaitingModel=true;if(Text(state,"status")!="awaiting_model_verification"){state["status"]="awaiting_model_verification";Write(journal,state);}return;}
            AcApp.Idle-=Check;ended=false;awaitingModel=false;
            try
            {
                if(Text(state,"status")=="cancelled")return;
                // 26/10/2026: se o executor morre antes de registrar a causa (ex.: falha na 1ª linha), a única pista está no
                // job.log (linhas "ERRO:"/"PARAR:"). A causa registrada passa a ir junto da mensagem de erro.
                if(exitCode!=0)throw new InvalidOperationException(ProgressState.Explain(Text(state,"error"),exitCode,new ProgressLogTail().Read(Path.Combine(Path.GetDirectoryName(journal),"job.log"))));
                if(Guid.Parse(AcApp.DocumentManager.MdiActiveDocument.Database.FingerprintGuid.ToString())!=Guid.Parse(boundGuid))throw new InvalidOperationException("O DWG ativo tem o mesmo nome, mas não é o mesmo modelo da execução (identificador diferente); a conferência final não foi feita e nada foi entregue. Reabra o DWG original da execução e inicie de novo por 2 Gerar pranchas.");
                state["status"]="awaiting_native_verification";state["currentStage"]="conferencia_nativa";Write(journal,state);
                var marks=JsonSerializer.Deserialize<Dictionary<string,string[]>>(File.ReadAllText(Path.Combine(Path.GetDirectoryName(journal),"marks-before.json")));
                PlatformJob.RequireMarksUnchanged(marks);CheckGeometry(JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(Path.Combine(Path.GetDirectoryName(journal),"geometry-before.json"))));
                var review=NativeReview.Run(Text(state,"snapshotConfig"),Path.GetDirectoryName(journal));state["drawingReview"]=JsonSerializer.SerializeToNode(review);
                var proof=new{jobId=Text(state,"jobId"),modelPath=boundModel,modelSha256=Runtime.Hash(boundModel),marksPreserved=true,geometryPreserved=true,drawingReview=review,verifiedUtc=DateTime.UtcNow};
                string receipt=Path.Combine(Path.GetDirectoryName(journal),"native-proof.json");Runtime.Save(receipt,proof);
                string delivery=Path.Combine(Work(Text(state,"sourceConfig")),"entrega_"+Text(state,"jobId")+".json");
                if(File.Exists(delivery))state["deliveryFolder"]=RunPython(Text(state,"pythonExecutable"),"entrega_rmv1.py","finalizar",delivery,receipt).Trim();
                state["status"]="completed_for_review";state["marksPreserved"]=true;state["geometryPreserved"]=true;
            }catch(Exception e){state["status"]="failed";state["error"]=e.Message;}
            finally{
                state["finishedUtc"]=DateTime.UtcNow;state["exitCode"]=exitCode;state["fabricationApproved"]=false;
                try{Write(journal,state);}
                catch(Exception error){state["status"]="failed";state["error"]=(Text(state,"error")??"")+"\nNão foi possível gravar o resultado da execução: "+error.Message;}
                finally{Unlock();}
                // UI listeners opt in only for executions explicitly viewed by the user.
                if(Finished!=null)foreach(Action<JsonObject> listener in Finished.GetInvocationList()){
                    try{listener(state.DeepClone().AsObject());}
                    catch(Exception error){try{AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nAS RM 1.1: o aviso de andamento falhou: "+error.Message+"\n");}catch{}}
                }
            }
        }
        static string RunPython(string python,params string[] arguments)
        {
            var p=new ProcessStartInfo(python){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};p.ArgumentList.Add("-I");p.ArgumentList.Add("-X");p.ArgumentList.Add("utf8");p.ArgumentList.Add(Path.Combine(Engine,arguments[0]));foreach(string a in arguments.Skip(1))p.ArgumentList.Add(a);
            using var process=Process.Start(p);var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();if(!process.WaitForExit(60000)){process.Kill();throw new InvalidOperationException("Verificação externa excedeu 60 segundos; pacote em preparação.");}if(process.ExitCode!=0)throw new InvalidOperationException(error.GetAwaiter().GetResult());return output.GetAwaiter().GetResult();
        }
        static void RefreshInterrupted(string file)
        {
            if(IsBusy||file==null)return;var s=Read(file);
            if(!new[]{"running","awaiting_native_verification","awaiting_model_verification"}.Contains(Text(s,"status")))return;
            bool alive=false;try{using var p=Process.GetProcessById(s["workerPid"].GetValue<int>());alive=!p.HasExited&&p.StartTime.ToUniversalTime()<=DateTime.Parse(Text(s,"workerStartedUtc")).ToUniversalTime().AddSeconds(5);}catch{}
            if(alive)return;s["status"]="interrupted";s["error"]="Executor anterior terminou sem conferência final. A retomada verifica modelo e configuração antes de continuar.";Write(file,s);
        }
        public static object Status()
        {
            string config=RMV1.Base.Painel.Obra.Achar(Runtime.Model);if(!IsBusy&&config==null)return new{status="not_configured"};
            string file=IsBusy?journal:Latest(config);RefreshInterrupted(file);return file==null?new{status="not_started"}:Read(file);
        }
        public static object Cancel(string jobId)
        {
            var state=(JsonObject)Status();if(Text(state,"jobId")!=jobId)throw new InvalidOperationException("Execução diferente; cancelamento não enviado.");
            if(Text(state,"status")!="running")throw new InvalidOperationException("Não há etapa ativa para cancelar.");Write(Text(state,"cancelFile"),new JsonObject{["requestedUtc"]=DateTime.UtcNow});return new{status="cancel_requested_at_stage_boundary",jobId};
        }
        public static object Resume()
        {
            Runtime.GuardSaved();GuardIdle();string config=Config();string file=Latest(config);if(file==null)throw new InvalidOperationException("Nenhuma execução para retomar.");
            RefreshInterrupted(file);var state=Read(file);string status=Text(state,"status");if(!new[]{"failed","cancelled","interrupted"}.Contains(status))throw new InvalidOperationException("Execução ativa ou concluída; consulte Andamento.");
            if(!Guid.TryParse(Text(state,"modelGuid"),out var savedGuid)||savedGuid!=Guid.Parse(AcApp.DocumentManager.MdiActiveDocument.Database.FingerprintGuid.ToString()))throw new InvalidOperationException("A última execução pertence a outro DWG (ou a uma cópia deste). Ative o DWG da execução (veja o nome em Andamento) e clique em Retomar de novo, ou inicie uma nova execução neste DWG pela faixa.");
            // 26/10/2026: mensagens de retomada dizem o que fazer (antes: "a retomada exige reconciliação").
            const string restart="\nPara continuar, inicie de novo pelo botão da operação (2 Gerar pranchas, 3 Entregar ou 4 Fluxo completo): a nova execução usa o estado atual e reaproveita as pranchas existentes.";
            if(Runtime.Hash(Runtime.Model)!=Text(state,"modelCheckpointSha256")||Runtime.Hash(config)!=Text(state,"configSha256"))throw new InvalidOperationException("O modelo ou o cadastro da plataforma foram alterados/salvos depois da última etapa confirmada, então a execução antiga não pode ser retomada com segurança."+restart);
            if(Runtime.Hash(Text(state,"snapshotConfig"))!=Text(state,"snapshotSha256")||OptionalHash(FlowStore.ConfigPath(Runtime.Model))!=Text(state,"profileConfigSha256")||OptionalHash(Runtime.Model+".rmv1.obra.json")!=Text(state,"issueConfigSha256"))throw new InvalidOperationException("As opções (Perfil e opções) ou os Dados de emissão mudaram depois que a execução começou; retomar misturaria duas configurações."+restart);
            int i=state["nextIndex"].GetValue<int>();var steps=state["steps"].AsArray();if(i<steps.Count&&!JobPolicy.CanResumeAt(steps[i]["name"].GetValue<string>(),steps[i]["status"]?.GetValue<string>()))throw new InvalidOperationException("A etapa \""+ProgressState.Stage(steps[i]["name"].GetValue<string>())+"\" cria ou altera desenhos nativos e não tem resultado confirmado; repeti-la automaticamente poderia duplicar pranchas.\nConfira a pasta Details do modelo e inicie de novo por 2 Gerar pranchas (as pranchas existentes são reaproveitadas).");
            LockHost();try{journal=file;boundModel=Runtime.Model;boundGuid=Text(state,"modelGuid");state["hostPid"]=Environment.ProcessId;Write(file,state);string cancel=Text(state,"cancelFile");if(File.Exists(cancel))File.Delete(cancel);Launch(Text(state,"pythonExecutable"));return Read(file);}catch{Unlock();throw;}
        }
    }
}
