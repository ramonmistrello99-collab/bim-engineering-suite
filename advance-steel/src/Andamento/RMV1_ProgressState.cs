using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace RMV1
{
    public sealed class ProgressStep
    {
        public string Name,Status,Elapsed;
        public bool Failed,Running;
    }
    public sealed class ProgressSnapshot
    {
        public string JobId,Status,Title,Current,Elapsed,StageElapsed,Error,Model,Delivery,OptionSummary,NextStep,ResumeStage;
        public int Completed,Skipped,Total,Percent,ReviewIssues;
        public bool HasReviewIssues=>Status=="completed_for_review"&&ReviewIssues>0;
        public bool Active,Failed,CanResume,NeedsDrawings,CancelRequested;
        public List<ProgressStep> Steps=new();
    }
    public static class ProgressState
    {
        static readonly Dictionary<string,string> Names=new(StringComparer.Ordinal){
            ["projeto"]="Dados do projeto",["fabricar"]="Preparar desenhos de fabricação",["quadro"]="Preparar as pranchas",
            ["dados"]="Ler modelo e pranchas",["eixos"]="Eixos da plataforma",["arranjo"]="Arranjo geral",
            ["elevacoes"]="Vistas de montagem",["bases"]="Bases e chumbadores",["tabelas"]="Tabelas e carimbos",
            ["notas"]="Notas das pranchas",["montagem"]="Identificação dos conjuntos",["organizar"]="Organizar cotas",
            ["rearranjar"]="Aproveitar melhor as folhas",["pdf"]="Publicar PDF",["cotas"]="Conferir cotas",
            ["ajustes"]="Ajustar textos e cotas",["nc"]="Arquivos NC/DXF",["dwg"]="Exportar DWG",
            ["mudancas"]="Conferir alterações",["excel"]="Planilha de materiais",["conferir"]="Conferir modelo e arquivos",
            ["qualidade"]="Revisão dos desenhos",["corrigir"]="Corrigir a revisão",["revisao_manual"]="Pontos para revisão manual",
            ["entrega"]="Preparar a entrega",["conferencia_nativa"]="Conferência final no Advance Steel",
            ["polivigas"]="Orientar perfis curvos",["refazer_pecas"]="Refazer pranchas de peças",["refazer_conjuntos"]="Refazer pranchas de conjuntos"};
        public static string Text(JsonNode value,string key)=>value?[key]?.ToString()??"";
        public static string Stage(string name)=>string.IsNullOrEmpty(name)?"Aguardando início da etapa":Names.TryGetValue(name,out var label)?label:name.Replace('_',' ');
        static DateTimeOffset? Date(JsonNode value,string key)=>DateTimeOffset.TryParse(Text(value,key),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var date)?date.ToUniversalTime():null;
        static string Duration(DateTimeOffset? start,DateTimeOffset? end){
            if(start==null||end==null)return "—";
            var span=end.Value-start.Value;if(span<TimeSpan.Zero)span=TimeSpan.Zero;
            return ((long)span.TotalHours).ToString("00")+span.ToString(@"\:mm\:ss",CultureInfo.InvariantCulture);
        }
        public static ProgressSnapshot Read(JsonObject state,DateTimeOffset now){
            state??=new JsonObject();var s=new ProgressSnapshot{JobId=Text(state,"jobId"),Status=Text(state,"status"),Model=Text(state,"modelPath"),Error=CleanLog(Text(state,"error")).Trim(),Delivery=Text(state,"deliveryFolder")};
            s.ReviewIssues=int.TryParse(Text(state["drawingReview"],"issues"),out int reviewIssues)?Math.Max(0,reviewIssues):0;
            if(state["options"] is JsonObject options)s.OptionSummary="Saídas desta execução: "+string.Join(" | ",new[]{("Pdf","PDF"),("Dwg","DWG AutoCAD"),("Tables","Planilha"),("Nc","NC/DXF")}.Select(item=>item.Item2+": "+(options[item.Item1]?.GetValue<bool>()==false?"desativado":"ativado")));
            s.Active=s.Status is "running" or "awaiting_native_verification" or "awaiting_model_verification";
            s.NeedsDrawings=s.Status=="failed"&&s.Error.StartsWith("Este modelo ainda não tem pranchas geradas.",StringComparison.Ordinal);
            s.Failed=!s.NeedsDrawings&&(s.Status is "failed" or "interrupted");
            s.CanResume=s.Status is "failed" or "interrupted" or "cancelled";
            s.Title=s.Status switch{
                "running"=>"Em execução", "awaiting_native_verification"=>"Conferindo o resultado no Advance Steel",
                "awaiting_model_verification"=>"Ative o modelo da execução para concluir a conferência",
                "completed_for_review"=>"Concluído para revisão", "failed"=>"ERRO — a execução não foi concluída",
                "interrupted"=>"Execução interrompida — conferir antes de retomar", "cancelled"=>"Cancelado entre etapas",
                "not_configured"=>"Cadastre a plataforma antes de executar", "not_started"=>"Nenhuma execução iniciada",_=>"Aguardando execução"};
            if(s.NeedsDrawings){s.Title="Pendência — ainda não há pranchas para conferir";s.CanResume=false;}
            var end=Date(state,"finishedUtc")??(s.Active?now:Date(state,"updatedUtc"));
            s.Elapsed=Duration(Date(state,"startedUtc"),end);
            s.Current=Stage(Text(state,"currentStage"));s.StageElapsed="—";
            if(s.Failed&&string.IsNullOrWhiteSpace(s.Error))s.Error="A execução foi interrompida. Confira a etapa e as mensagens abaixo antes de tentar novamente.";
            if(state["steps"] is JsonArray rows)foreach(var row in rows){
                string status=Text(row,"status");bool failed=status=="failed"&&!s.NeedsDrawings;
                if(status=="completed")s.Completed++;
                if(status=="skipped")s.Skipped++;
                var stepEnd=Date(row,"finishedUtc")??(status=="running"&&s.Active?now:failed?end:null);
                var step=new ProgressStep{Name=Stage(Text(row,"name")),Status=s.NeedsDrawings&&status=="failed"?"Faltam pranchas":status switch{"queued"=>"Aguardando","running"=>"Em execução","completed"=>"Concluída","failed"=>"Erro","skipped"=>"Ignorada (desativada)",_=>status},Elapsed=Duration(Date(row,"startedUtc"),stepEnd),Failed=failed,Running=status=="running"&&s.Active};
                s.Steps.Add(step);if(step.Running||step.Failed)s.StageElapsed=step.Elapsed;
            }
            // Native verification is part of the workflow, and can fail after every external stage succeeded.
            if(!string.IsNullOrEmpty(s.JobId)&&state["steps"] is JsonArray){
                bool complete=s.Status=="completed_for_review";
                bool checking=Text(state,"currentStage")=="conferencia_nativa"||s.Status=="awaiting_native_verification";
                bool failed=s.Failed&&checking;
                string elapsed=(checking||complete)?Duration(Date(state,"finishedWorkerUtc"),end):"—";
                s.Steps.Add(new ProgressStep{Name=Stage("conferencia_nativa"),Status=complete?"Concluída":failed?"Erro":checking&&s.Active?"Em execução":"Aguardando",Elapsed=elapsed,Failed=failed,Running=checking&&s.Active});
                if(complete)s.Completed++;
                if(checking||complete){s.Current=Stage("conferencia_nativa");s.StageElapsed=elapsed;}
            }
            s.Total=s.Steps.Count;
            s.Percent=s.Total==0?0:(int)Math.Round(100.0*(s.Completed+s.Skipped)/s.Total);
            // All worker steps can finish before the native checks; 100% means that these also finished.
            s.Percent=s.Status=="completed_for_review"?100:Math.Min(99,s.Percent);
            if(s.NeedsDrawings)s.Current="Próximo passo: 2 Gerar pranchas";
            // 26/10/2026: o botão Retomar só fica disponível quando a próxima etapa pode ser repetida com segurança
            // (antes ficava ativo e a retomada era recusada depois do clique); o painel sempre diz o próximo passo.
            s.CancelRequested=s.Status=="running"&&Text(state,"cancelRequested")=="true";
            if(s.CanResume&&state["steps"] is JsonArray all){
                int next=int.TryParse(Text(state,"nextIndex"),out int n)?n:0;
                string name=next>=0&&next<all.Count?Text(all[next],"name"):"";
                s.ResumeStage=string.IsNullOrEmpty(name)?Stage("conferencia_nativa"):Stage(name);
                if(!RMV1.Fluxos.JobPolicy.CanResumeAt(name,next>=0&&next<all.Count?Text(all[next],"status"):""))s.CanResume=false;
            }
            s.NextStep=NextStep(s);
            if(Text(state,"currentStage")=="conferencia_nativa")s.StageElapsed=Duration(Date(state,"finishedWorkerUtc"),end);
            return s;
        }
        static string NextStep(ProgressSnapshot s){
            if(s.NeedsDrawings)return "Use 2 Gerar pranchas; depois repita a operação.";
            switch(s.Status){
                case "running":return s.CancelRequested?"Cancelamento pedido: a execução para quando a etapa atual terminar (nenhuma operação nativa é interrompida no meio).":"Aguarde. Pode fechar esta janela: a execução continua e o resultado aparece aqui (botão Andamento).";
                case "awaiting_native_verification":return "Aguarde a conferência final no Advance Steel (marcas, geometria e desenhos).";
                case "awaiting_model_verification":return "Ative (ou reabra) o modelo "+Path.GetFileName(s.Model)+" para a conferência final rodar.";
                case "completed_for_review":return (s.HasReviewIssues?"A conferência encontrou "+s.ReviewIssues+" pendência(s) nos desenhos. Confira os pontos da revisão antes de liberar. ":"")+(string.IsNullOrEmpty(s.Delivery)?"Confira as pranchas e o PDF na pasta do projeto (Avançado > Pasta do projeto). A liberação para fabricação continua sendo sua.":"Confira a pasta da entrega indicada acima. A liberação para fabricação continua sendo sua.");
                case "cancelled":return s.CanResume?"Clique em Retomar para continuar a partir de \""+s.ResumeStage+"\", ou inicie outra operação pela faixa.":"Inicie de novo pela faixa (2 Gerar pranchas).";
                case "failed": case "interrupted":return s.CanResume?"Leia a causa acima e as mensagens abaixo, corrija e clique em Retomar (continua a partir de \""+s.ResumeStage+"\")."
                    :"A etapa \""+s.ResumeStage+"\" cria/altera desenhos nativos e não é repetida automaticamente. Confira a pasta Details e inicie de novo por 2 Gerar pranchas (pranchas existentes são reaproveitadas).";
                case "not_configured":return "Abra Projeto > Cadastro da plataforma, confira os dados e clique em Salvar.";
                case "not_started":return "Use 2 Gerar pranchas (ou 4 Fluxo completo) para começar.";
                default:return "";
            }
        }
        /// <summary>26/10/2026: completa uma mensagem genérica de saída do executor ("terminou com código N") com a causa
        /// registrada no job.log - o primeiro "ERRO:"/"PARAR:" do último bloco de erro. Mensagem específica fica como está.</summary>
        public static string Explain(string error,int exitCode,string log){
            string message=string.IsNullOrWhiteSpace(error)?"A etapa terminou com código "+exitCode+".":error.Trim();
            bool generic=string.IsNullOrWhiteSpace(error)||message.StartsWith("A etapa terminou com código",StringComparison.Ordinal)||message.StartsWith("A execução externa terminou com código",StringComparison.Ordinal)||message.StartsWith("Etapa retornou codigo",StringComparison.Ordinal);
            if(!generic)return message;
            var lines=(log??"").Split('\n').Select(l=>l.Trim()).Where(l=>l.Length>0).ToList();
            static bool Cause(string l)=>l.StartsWith("ERRO:",StringComparison.Ordinal)||l.StartsWith("PARAR:",StringComparison.Ordinal);
            int last=lines.FindLastIndex(l=>Cause(l));
            if(last<0)return message+" Consulte as mensagens da execução em Andamento.";
            int first=last;while(first>0&&Cause(lines[first-1])&&!lines[first].StartsWith("PARAR:",StringComparison.Ordinal))first--;
            string cause=lines[first].Substring(lines[first].IndexOf(':')+1).Trim();
            if(cause.Length>600)cause=cause.Substring(0,600)+"…";
            return message+"\nCausa registrada: "+cause;
        }
        static readonly System.Text.RegularExpressions.Regex PsLocal=new(@"\.ps1:\d+\s+(caractere|char):\d+",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        static readonly System.Text.RegularExpressions.Regex PsInicio=new(@"^(No|At)\s+\S",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        static string SemPrefixo(string l)=>l.StartsWith("ERRO: ",StringComparison.Ordinal)?l.Substring(6):l.StartsWith("ERRO:",StringComparison.Ordinal)?l.Substring(5):l;   // só o prefixo do executor: o recuo das continuações do PowerShell fica
        /// <summary>28/10/2026 (ensaio, item 4): o Andamento mostrava o job.log cru: linhas "RMV1_PROGRESS {json}" (para máquinas) e o
        /// registro de erro do PowerShell ("No ...Fluxo_Pranchas_PAGold.ps1:171 caractere:3", "+ CategoryInfo", "+ FullyQualifiedErrorId"),
        /// que repete a mensagem já escrita nas linhas anteriores. A janela mostra o texto limpo; o job.log continua completo.</summary>
        public static string CleanLog(string raw){
            if(string.IsNullOrEmpty(raw))return raw??"";
            var lines=raw.Replace("\r\n","\n").Split('\n');var keep=new List<string>(lines.Length);bool ps=false;
            for(int i=0;i<lines.Length;i++){
                string l=lines[i],c=SemPrefixo(l);
                if(l.TrimStart().StartsWith("RMV1_PROGRESS ",StringComparison.Ordinal))continue;
                if(!ps){
                    string next=i+1<lines.Length?SemPrefixo(lines[i+1]):"";
                    if((PsInicio.IsMatch(c)&&(PsLocal.IsMatch(c)||PsLocal.IsMatch(next)))||PsLocal.IsMatch(c)){ps=true;continue;}
                    keep.Add(l);continue;
                }
                // dentro do registro do PowerShell: caminho quebrado, linhas "+ ...", continuação recuada e linhas vazias
                if(c.Trim().Length==0||c.TrimStart().StartsWith("+",StringComparison.Ordinal)||char.IsWhiteSpace(c[0])||PsLocal.IsMatch(c))continue;
                ps=false;keep.Add(l);
            }
            return string.Join("\n",keep);
        }
        public static string Journal(JsonObject state){
            string id=Text(state,"jobId"),snapshot=Text(state,"snapshotConfig"),model=Text(state,"modelPath");
            if(!Guid.TryParseExact(id,"N",out _)||!Path.IsPathRooted(snapshot)||!Path.IsPathRooted(model))return null;
            string full=Path.GetFullPath(snapshot),dir=Path.GetDirectoryName(full),root=Path.GetDirectoryName(Path.GetFullPath(model))+Path.DirectorySeparatorChar;
            if(!full.StartsWith(root,StringComparison.OrdinalIgnoreCase)||Path.GetFileName(full)!="obra.json"||!string.Equals(Path.GetFileName(dir),id,StringComparison.OrdinalIgnoreCase)||Path.GetFileName(Path.GetDirectoryName(dir))!=".RMV1_Jobs")return null;
            return Path.Combine(dir,"job.json");
        }
    }
    // Only the last 64 KiB are read per update; long logs never cause an unbounded reread or UI buffer.
    public sealed class ProgressLogTail
    {
        public const int MaximumRead=65536,MaximumText=131072;
        public long TotalBytesRead {get;private set;}
        string path;long offset;Decoder decoder=Encoding.UTF8.GetDecoder();readonly StringBuilder text=new();
        public string Read(string file){
            if(file!=path){path=file;offset=0;text.Clear();decoder.Reset();}
            if(string.IsNullOrEmpty(file)||!File.Exists(file))return text.ToString();
            using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if(stream.Length<offset){offset=0;text.Clear();decoder.Reset();}
            bool skip=stream.Length-offset>MaximumRead;
            if(skip){offset=stream.Length-MaximumRead;text.Clear();text.AppendLine("[Mensagens anteriores omitidas; mostrando o trecho mais recente.]");decoder.Reset();}
            stream.Position=offset;int size=(int)Math.Min(MaximumRead,stream.Length-offset);if(size==0)return text.ToString();
            var bytes=new byte[size];int count=stream.Read(bytes,0,size);offset+=count;TotalBytesRead+=count;int start=0;
            if(skip)while(start<count&&(bytes[start]&0xC0)==0x80)start++;
            var chars=new char[Encoding.UTF8.GetMaxCharCount(count-start)];int length=decoder.GetChars(bytes,start,count-start,chars,0,false);text.Append(chars,0,length);
            if(text.Length>MaximumText)text.Remove(0,text.Length-MaximumText);
            return text.ToString();
        }
    }
    public sealed class ProgressWatch
    {
        readonly HashSet<string> jobs=new(StringComparer.Ordinal);
        public void Watch(ProgressSnapshot state,bool busy){if(!string.IsNullOrEmpty(state.JobId)&&(state.Active||busy))jobs.Add(state.JobId);}
        public bool Finish(string jobId)=>jobs.Remove(jobId??"");
    }
}
