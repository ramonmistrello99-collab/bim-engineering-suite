// AS RM 2.0 (07/11/2026) - MCP: ponte por pipe nomeado entre o servidor MCP (mcp/asrm_mcp.py, stdio, registrado no Claude Code)
// e este Advance Steel. O pipe só aceita o usuário atual da máquina; cada pedido é uma ferramenta da lista fixa (Ferramentas),
// executada no fio principal do AS, um de cada vez, só com o AS livre (sem comando em andamento nem janela modal).
// Nunca troca o documento ativo, nunca mexe em mouse/teclado/janelas. A fila de arquivos antiga (A-API) continua funcionando.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using Forms=System.Windows.Forms;

namespace RMV1.Mcp
{
    public static class McpHost
    {
        public const int Protocolo=1;
        const int MaxPedido=8*1024*1024;
        public static readonly string PipeNome="asrm2-"+Environment.ProcessId;
        public static readonly string Pasta=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"R.M.V1","MCP");
        public static string ArquivoSessao=>Path.Combine(Pasta,"sessao-"+Environment.ProcessId+".json");
        public static string Auditoria=>Path.Combine(Pasta,"auditoria.jsonl");
        static Forms.Control marshal;static Thread escuta;static volatile bool parar;static volatile bool ligado;static bool drenando;
        static readonly ConcurrentQueue<Pedido> fila=new();
        static readonly object travaAuditoria=new();
        static DateTime proximaSessao;
        public static int Atendidos,Falhas,Clientes;public static DateTime? Ultimo;public static string UltimaFerramenta="";
        public static bool Ligado=>ligado;
        public static int NaFila=>fila.Count;
        /// <summary>Último estado lido no fio principal (o fio do pipe responde "ping" sem tocar no AS).</summary>
        static volatile string estadoCache="{}";

        sealed class Pedido
        {
            public string Id="",Ferramenta="";public JsonElement Args;public JsonDocument Doc;
            public readonly TaskCompletionSource<string> Resposta=new(TaskCreationOptions.RunContinuationsAsynchronously);
            public volatile bool Cancelado,Iniciado;public readonly Stopwatch Relogio=Stopwatch.StartNew();
        }

        /// <summary>Chamar no fio principal (Initialize/Idle). Idempotente.</summary>
        public static void Iniciar()
        {
            if(ligado)return;
            Directory.CreateDirectory(Pasta);
            if(marshal==null){marshal=new Forms.Control();marshal.CreateControl();_=marshal.Handle;}
            parar=false;ligado=true;
            escuta=new Thread(Escutar){IsBackground=true,Name="ASRM2-MCP-pipe"};escuta.Start();
            AtualizarSessao(true);
            Registrar("mcp","ligado",true,0,null);
        }
        public static void Parar()
        {
            if(!ligado)return;
            parar=true;ligado=false;
            // destrava o WaitForConnection pendente com uma conexão local que fecha logo
            try{using var c=new NamedPipeClientStream(".",PipeNome,PipeDirection.InOut);c.Connect(200);}catch{}
            while(fila.TryDequeue(out var p)){p.Cancelado=true;p.Resposta.TrySetResult(Erro(p.Id,"MCP desligado no AS."));}
            try{File.Delete(ArquivoSessao);}catch{}
            Registrar("mcp","desligado",true,0,null);
        }

        // ---------------- fio do pipe ----------------
        static void Escutar()
        {
            while(!parar)
            {
                NamedPipeServerStream srv=null;
                try
                {
                    srv=new NamedPipeServerStream(PipeNome,PipeDirection.InOut,NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,1<<16,1<<16);
                    srv.WaitForConnection();
                    if(parar){srv.Dispose();break;}
                    var conexao=srv;srv=null;
                    Task.Run(()=>Atender(conexao));
                }
                catch(Exception ex)
                {
                    try{srv?.Dispose();}catch{}
                    if(parar)break;
                    Registrar("mcp","erro no pipe: "+ex.Message,false,0,null);
                    Thread.Sleep(500);
                }
            }
        }
        static async Task Atender(NamedPipeServerStream conexao)
        {
            Interlocked.Increment(ref Clientes);
            try
            {
                using(conexao)
                while(conexao.IsConnected&&!parar)
                {
                    byte[] corpo=await Ler(conexao);
                    if(corpo==null)break;
                    string resposta=await Processar(corpo);
                    await Escrever(conexao,Encoding.UTF8.GetBytes(resposta));
                }
            }
            catch(IOException){}
            catch(ObjectDisposedException){}
            finally{Interlocked.Decrement(ref Clientes);}
        }
        static async Task<byte[]> Ler(Stream s)
        {
            var cab=new byte[4];
            if(!await LerTudo(s,cab))return null;
            int n=BitConverter.ToInt32(cab,0);
            if(n<=0||n>MaxPedido)throw new IOException("Pedido com tamanho inválido: "+n);
            var corpo=new byte[n];
            return await LerTudo(s,corpo)?corpo:null;
        }
        static async Task<bool> LerTudo(Stream s,byte[] b)
        {
            int lidos=0;
            while(lidos<b.Length){int r=await s.ReadAsync(b.AsMemory(lidos));if(r==0)return false;lidos+=r;}
            return true;
        }
        static async Task Escrever(Stream s,byte[] corpo)
        {
            await s.WriteAsync(BitConverter.GetBytes(corpo.Length));await s.WriteAsync(corpo);await s.FlushAsync();
        }
        static async Task<string> Processar(byte[] corpo)
        {
            var p=new Pedido();
            try
            {
                p.Doc=JsonDocument.Parse(corpo);var raiz=p.Doc.RootElement;
                p.Id=raiz.TryGetProperty("id",out var id)?id.ToString():"";
                p.Ferramenta=raiz.TryGetProperty("ferramenta",out var f)?f.GetString()??"":"";
                // Clone: os argumentos não dependem do JsonDocument (descartado aqui mesmo se o pedido expirar na fila)
                p.Args=raiz.TryGetProperty("args",out var a)&&a.ValueKind==JsonValueKind.Object?a.Clone():A.Vazio;
                if(raiz.TryGetProperty("protocolo",out var pr)&&pr.GetInt32()!=Protocolo)return Erro(p.Id,"Protocolo MCP diferente (servidor "+pr.GetInt32()+", AS "+Protocolo+"). Atualize o servidor MCP junto com o plugin.");
                // respondidos no próprio fio do pipe, sem tocar no AS
                if(p.Ferramenta=="ping")return Ok(p.Id,JsonDocument.Parse(estadoCache).RootElement,0);
                if(p.Ferramenta=="listar_ferramentas")return Ok(p.Id,Ferramentas.Lista(),0);
                var def=Ferramentas.Achar(p.Ferramenta);
                if(def==null)return Erro(p.Id,"Ferramenta desconhecida no plugin: "+p.Ferramenta+". Use listar_ferramentas.");
                int espera=Math.Clamp(A.Int(p.Args,"_espera_s",def.Atributo.EsperaMaximaS),1,3600);
                // 08/11/2026: ferramenta Livre (estado, fluxo_job, fluxo_cancelar) não entra na fila: roda no fio principal na hora,
                // mesmo com a fila parada esperando o AS ficar livre (ex.: durante a execução do fluxo).
                if(def.Atributo.Contexto==Contexto.Livre){var m=marshal;if(m!=null&&m.IsHandleCreated)m.BeginInvoke(new Action(()=>{p.Iniciado=true;Rodar(p,def);}));else fila.Enqueue(p);}
                else fila.Enqueue(p);
                Acordar();
                var pronto=await Task.WhenAny(p.Resposta.Task,Task.Delay(TimeSpan.FromSeconds(espera)));
                if(pronto!=p.Resposta.Task)
                {
                    if(!p.Iniciado){p.Cancelado=true;return Erro(p.Id,"O AS não ficou livre em "+espera+" s (comando em andamento, janela aberta ou execução do fluxo). Nada foi feito; tente de novo quando o AS estiver parado.");}
                    return await p.Resposta.Task;   // já começou: espera terminar (não dá para interromper o AS no meio)
                }
                return await p.Resposta.Task;
            }
            catch(Exception ex){return Erro(p.Id,"Pedido inválido: "+ex.Message);}
            finally{p.Doc?.Dispose();}
        }
        static void Acordar(){try{var m=marshal;if(m!=null&&m.IsHandleCreated)m.BeginInvoke(new Action(Drenar));}catch{}}

        // ---------------- fio principal ----------------
        /// <summary>Chamado pelo Idle do AS e pelo BeginInvoke do pipe. Atende a fila só com o AS livre.</summary>
        public static async void Drenar()
        {
            if(drenando)return;
            try{AtualizarSessao(false);}catch{}
            drenando=true;
            try
            {
                while(fila.TryPeek(out var p))
                {
                    if(p.Cancelado){fila.TryDequeue(out _);continue;}
                    var def=Ferramentas.Achar(p.Ferramenta);
                    string ocupado=Ocupado(def);
                    if(ocupado!=null)break;   // tenta de novo no próximo Idle
                    fila.TryDequeue(out _);
                    if(p.Cancelado)continue;
                    p.Iniciado=true;
                    if(def.Atributo.Contexto==Contexto.Comando)await RodarAsync(p,def);else Rodar(p,def);
                }
            }
            finally{drenando=false;}
        }
        /// <summary>Executa no fio principal (Livre/Aplicação: síncrono) e responde ao pedido.</summary>
        static void Rodar(Pedido p,Ferramentas.Definicao def){try{RodarAsync(p,def).GetAwaiter().GetResult();}catch(Exception ex){p.Resposta.TrySetResult(Erro(p.Id,ex.Message));}}
        static async Task RodarAsync(Pedido p,Ferramentas.Definicao def)
        {
            string resposta;
            try
            {
                object resultado=await Ferramentas.Executar(def,p.Args);
                resposta=Ok(p.Id,resultado,p.Relogio.ElapsedMilliseconds);
                Interlocked.Increment(ref Atendidos);
                Registrar(p.Ferramenta,Resumo(p.Args),true,p.Relogio.ElapsedMilliseconds,def.Atributo.Escrita?"escrita":null);
            }
            catch(Exception ex)
            {
                var e=ex is System.Reflection.TargetInvocationException t&&t.InnerException!=null?t.InnerException:ex;
                resposta=Erro(p.Id,e.Message,e is RecusaMcp?null:e.GetType().Name);
                Interlocked.Increment(ref Falhas);
                Registrar(p.Ferramenta,Resumo(p.Args)+" | ERRO: "+e.Message,false,p.Relogio.ElapsedMilliseconds,def.Atributo.Escrita?"escrita":null);
            }
            Ultimo=DateTime.Now;UltimaFerramenta=p.Ferramenta;
            p.Resposta.TrySetResult(resposta);
        }
        /// <summary>null = pode executar agora; senão, o motivo de esperar.</summary>
        static string Ocupado(Ferramentas.Definicao def)
        {
            if(def.Atributo.Contexto==Contexto.Livre)return null;
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            if(doc==null)return "sem documento";
            if(!doc.Editor.IsQuiescent)return "comando em andamento";
            if(!string.IsNullOrEmpty(doc.CommandInProgress))return "comando em andamento";
            try{if(Forms.Application.OpenForms.Cast<Forms.Form>().Any(f=>f.Visible&&f.Modal))return "janela aberta";}catch{}
            if(PlatformExecutor.IsBusy&&!def.Atributo.DuranteJob)return "execução do fluxo em andamento";
            return null;
        }
        /// <summary>Arquivo de sessão lido pelo servidor MCP (lista os AS abertos) e cache do "ping".</summary>
        static void AtualizarSessao(bool forcar)
        {
            if(!ligado||(!forcar&&DateTime.UtcNow<proximaSessao))return;
            proximaSessao=DateTime.UtcNow.AddSeconds(3);
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            string modelo=doc?.Name??"";bool salvo=false;
            try{salvo=doc!=null&&File.Exists(doc.Name)&&!RMV1.Fluxos.FlowPolicy.UnsavedObjectChanges(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD")));}catch{}
            var estado=new{
                contrato="asrm2.mcp.sessao",protocolo=Protocolo,pid=Environment.ProcessId,pipe=PipeNome,versao=Release.Version,
                dll=Path.GetFileName(typeof(McpHost).Assembly.Location),dllCaminho=typeof(McpHost).Assembly.Location,modelo,modeloExiste=File.Exists(modelo),salvo,
                livre=doc!=null&&doc.Editor.IsQuiescent&&string.IsNullOrEmpty(doc.CommandInProgress),
                jobAtivo=PlatformExecutor.IsBusy,documentosAbertos=AcApp.DocumentManager.Count,
                naFila=fila.Count,atendidos=Atendidos,falhas=Falhas,atualizadoUtc=DateTime.UtcNow};
            string json=JsonSerializer.Serialize(estado);
            estadoCache=json;
            Directory.CreateDirectory(Pasta);
            string tmp=ArquivoSessao+".tmp";File.WriteAllText(tmp,json,new UTF8Encoding(false));File.Move(tmp,ArquivoSessao,true);
        }

        // ---------------- respostas e auditoria ----------------
        static readonly JsonSerializerOptions Json=new(){NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
            DefaultIgnoreCondition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,MaxDepth=64};
        static string Ok(string id,object resultado,long ms)=>JsonSerializer.Serialize(new{id,ok=true,ms,resultado},Json);
        static string Erro(string id,string mensagem,string tipo=null)=>JsonSerializer.Serialize(new{id,ok=false,erro=mensagem,tipo},Json);
        static string Resumo(JsonElement args)
        {
            string s=args.ValueKind==JsonValueKind.Object?args.GetRawText():"";
            return s.Length>400?s.Substring(0,400)+"…":s;
        }
        public static void Registrar(string ferramenta,string detalhe,bool ok,long ms,string tipo)
        {
            try
            {
                lock(travaAuditoria)
                {
                    Directory.CreateDirectory(Pasta);
                    var fi=new FileInfo(Auditoria);
                    if(fi.Exists&&fi.Length>5*1024*1024)File.Move(Auditoria,Path.Combine(Pasta,"auditoria-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".jsonl"),true);
                    string modelo="";try{modelo=AcApp.DocumentManager.MdiActiveDocument?.Name??"";}catch{}
                    File.AppendAllText(Auditoria,JsonSerializer.Serialize(new{quando=DateTime.Now,pid=Environment.ProcessId,ferramenta,ok,ms,tipo,modelo,detalhe})+"\n",new UTF8Encoding(false));
                }
            }
            catch{}
        }
    }

    /// <summary>Recusa esperada (regra do plugin), sem pilha de exceção na resposta.</summary>
    public sealed class RecusaMcp:Exception{public RecusaMcp(string m):base(m){}}
}
