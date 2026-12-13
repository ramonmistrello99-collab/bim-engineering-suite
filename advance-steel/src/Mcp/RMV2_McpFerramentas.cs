// AS RM 2.0 - MCP: registro das ferramentas do plugin. Cada ferramenta é um método estático com [Ferramenta("nome")]
// que recebe os argumentos JSON e devolve um objeto serializável. A descrição e o esquema dos argumentos ficam em
// mcp/ferramentas.json (fonte única para o servidor MCP); o teste test-mcp-ferramentas.py confere que os dois lados batem.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace RMV1.Mcp
{
    /// <summary>Onde a ferramenta roda: Livre = sem documento (fio principal); Aplicacao = fio principal com o AS livre e o documento
    /// travado (LockDocument) - o PADRÃO; Comando = dentro de ExecuteInCommandContextAsync do documento ativo.
    /// 07/11/2026 (ensaio no host, Plataforma_e15): pedido com Comando ficou parado para sempre (o AutoCAD não executou o callback
    /// chamado fora do evento Idle, com a janela do AS sem foco) e travou a fila do MCP. O inventário roda no contexto de aplicação
    /// (é assim que a A-API roda materials-plan); use Comando só se uma ferramenta exigir e com ensaio no host.</summary>
    /// Sessao (08/11/2026, F3): fio principal com o AS livre, SEM travar o documento ativo - para o que abre outra folha no editor e volta
    /// (Desenhista.CorrigirRevisao) ou publica PDF (Desenhista.Publicar), como os comandos CommandFlags.Session do plugin.
    public enum Contexto{Livre,Aplicacao,Comando,Sessao}

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class FerramentaAttribute:Attribute
    {
        public FerramentaAttribute(string nome){Nome=nome;}
        public string Nome{get;}
        /// <summary>Altera o modelo/arquivos: exige modelo salvo e fica marcada na auditoria.</summary>
        public bool Escrita{get;set;}
        /// <summary>Escrita que roda com o modelo sujo (salvar_modelo, fluxo_cancelar): não exige o arquivo salvo como ponto de volta.</summary>
        public bool PodeSemSalvar{get;set;}
        public Contexto Contexto{get;set;}=Contexto.Aplicacao;
        /// <summary>Quanto o pedido espera na fila pelo AS livre antes de desistir (sem ter feito nada).</summary>
        public int EsperaMaximaS{get;set;}=120;
        /// <summary>Pode rodar com a execução do fluxo (job) em andamento.</summary>
        public bool DuranteJob{get;set;}
    }

    public static class Ferramentas
    {
        public sealed class Definicao{public MethodInfo Metodo;public FerramentaAttribute Atributo;}
        static Dictionary<string,Definicao> tabela;
        static Dictionary<string,Definicao> Tabela=>tabela??=typeof(Ferramentas).Assembly.GetTypes()
            .Where(t=>t.Namespace=="RMV1.Mcp")
            .SelectMany(t=>t.GetMethods(BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic))
            .Select(m=>new Definicao{Metodo=m,Atributo=m.GetCustomAttribute<FerramentaAttribute>()})
            .Where(d=>d.Atributo!=null)
            .ToDictionary(d=>d.Atributo.Nome,StringComparer.Ordinal);
        public static Definicao Achar(string nome)=>nome!=null&&Tabela.TryGetValue(nome,out var d)?d:null;
        public static object Lista()=>Tabela.Values.OrderBy(d=>d.Atributo.Nome,StringComparer.Ordinal)
            .Select(d=>new{nome=d.Atributo.Nome,escrita=d.Atributo.Escrita,contexto=d.Atributo.Contexto.ToString(),espera_s=d.Atributo.EsperaMaximaS}).ToList();

        public static async Task<object> Executar(Definicao def,JsonElement args)
        {
            if(def.Atributo.Escrita&&!def.Atributo.PodeSemSalvar)Guardas.ModeloSalvo();
            if(def.Atributo.Contexto==Contexto.Livre)return Chamar(def,args);
            if(def.Atributo.Contexto==Contexto.Sessao){try{return Chamar(def,args);}finally{AcordarCom();}}
            var doc=AcApp.DocumentManager.MdiActiveDocument??throw new RecusaMcp("Nenhum documento aberto no AS.");
            if(def.Atributo.Contexto==Contexto.Aplicacao){using(doc.LockDocument())return Chamar(def,args);}
            object resultado=null;Exception falha=null;
            string nome=doc.Name;
            await AcApp.DocumentManager.ExecuteInCommandContextAsync(async _=>
            {
                try
                {
                    if(AcApp.DocumentManager.MdiActiveDocument!=doc||doc.Name!=nome)throw new RecusaMcp("O documento ativo mudou antes da execução; nada foi feito.");
                    resultado=Chamar(def,args);
                }
                catch(Exception ex){falha=ex;}
                await Task.CompletedTask;
            },null);
            if(falha!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(falha is TargetInvocationException t&&t.InnerException!=null?t.InnerException:falha).Throw();
            return resultado;
        }
        /// <summary>11/11/2026 (medido no host, plataforma 1010): depois de uma ferramenta de Sessão abrir e fechar folhas no editor
        /// (folha_pdf, folha_revisar, folha_corrigir...), o COM do AS fica SEM documento ativo e não quiescente
        /// (GetAcadState().IsQuiescent=false, ActiveDocument vazio, RPC_E_SERVERCALL_RETRYLATER) até um comando rodar no modelo - e o
        /// job do fluxo iniciado em seguida para em "o modelo não está aberto em nenhuma aba" (09/11 e 11/11/2026). Uma expressão
        /// LISP sem efeito na fila do documento ativo basta para o COM voltar (ensaiado: "(princ)" -> quiescente, modelo ativo).</summary>
        static void AcordarCom()
        {
            try{AcApp.DocumentManager.MdiActiveDocument?.SendStringToExecute("(princ) ",true,false,false);}catch{}
        }
        static object Chamar(Definicao def,JsonElement args)
        {
            try{return def.Metodo.Invoke(null,new object[]{args});}
            catch(TargetInvocationException t)when(t.InnerException!=null){System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(t.InnerException).Throw();throw;}
        }
    }

    /// <summary>Leitura dos argumentos JSON (nomes em português, sem acento, minúsculas).</summary>
    public static class A
    {
        public static readonly JsonElement Vazio=JsonDocument.Parse("{}").RootElement.Clone();
        static bool Tem(JsonElement a,string k,out JsonElement v){v=default;return a.ValueKind==JsonValueKind.Object&&a.TryGetProperty(k,out v)&&v.ValueKind!=JsonValueKind.Null&&v.ValueKind!=JsonValueKind.Undefined;}
        public static string Texto(JsonElement a,string k,string padrao=null)=>Tem(a,k,out var v)?(v.ValueKind==JsonValueKind.String?v.GetString():v.GetRawText()):padrao;
        public static int Int(JsonElement a,string k,int padrao)=>Tem(a,k,out var v)&&v.TryGetInt32(out int n)?n:(Tem(a,k,out v)&&v.ValueKind==JsonValueKind.String&&int.TryParse(v.GetString(),out n)?n:padrao);
        public static double Num(JsonElement a,string k,double padrao)=>Tem(a,k,out var v)&&v.TryGetDouble(out double n)?n:padrao;
        public static bool Bool(JsonElement a,string k,bool padrao)=>Tem(a,k,out var v)?(v.ValueKind==JsonValueKind.True||(v.ValueKind==JsonValueKind.String&&(v.GetString()=="true"||v.GetString()=="sim"))):padrao;
        public static List<string> Lista(JsonElement a,string k)
        {
            if(!Tem(a,k,out var v))return new();
            if(v.ValueKind==JsonValueKind.Array)return v.EnumerateArray().Select(x=>x.ValueKind==JsonValueKind.String?x.GetString():x.GetRawText()).Where(s=>!string.IsNullOrWhiteSpace(s)).ToList();
            return (v.ValueKind==JsonValueKind.String?v.GetString():v.GetRawText()).Split(new[]{',',';',' '},StringSplitOptions.RemoveEmptyEntries).ToList();
        }
    }

    static class Guardas
    {
        public static void ModeloSalvo()
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument??throw new RecusaMcp("Nenhum documento aberto no AS.");
            if(!System.IO.File.Exists(doc.Name))throw new RecusaMcp("O modelo nunca foi salvo. Peça ao usuário para salvar (Ctrl+S) antes de alterar.");
            if(RMV1.Fluxos.FlowPolicy.UnsavedObjectChanges(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD"))))
                throw new RecusaMcp("O modelo tem alterações não salvas. Peça ao usuário para salvar (Ctrl+S); assim o arquivo salvo fica como ponto de volta antes de qualquer alteração pela IA.");
        }
    }
}
