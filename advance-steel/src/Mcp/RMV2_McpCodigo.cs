// AS RM 2.0 - MCP: trecho de C# escrito pela IA, compilado DENTRO do AS (Roslyn que vem com o AutoCAD 2027) e executado no fio
// principal, num contexto de assembly descartável (collectible). Decisão do usuário 07/11/2026 ("pode ter mais autonomia"):
//   csharp_leitura  -> roda num acesso do AS e numa transação do AutoCAD que são SEMPRE desfeitos no fim (DiscardAllChanges/Abort);
//   csharp_escrita  -> só com o modelo salvo (o arquivo salvo é o ponto de volta); grava (Commit) se o trecho terminar sem erro.
// Todo trecho é guardado em %LOCALAPPDATA%\R.M.V1\MCP\codigo\ (data, modo, código, resultado), como a regra do Revit.
// Limite conhecido: um laço infinito no trecho trava o AS (não dá para interromper o fio principal) - por isso cada chamada pede
// permissão no Claude Code, salvo se o usuário liberar a ferramenta.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.DocumentManagement;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using AcDb=Autodesk.AutoCAD.DatabaseServices;

namespace RMV1.Mcp
{
    /// <summary>O que o trecho recebe. Exemplo de corpo: <c>var p = ctx.Abrir("1A3F"); ctx.Escrever(p.GetType().Name); return p.Layer;</c></summary>
    public sealed class TrechoContexto
    {
        internal readonly StringBuilder saida=new();
        public Autodesk.AutoCAD.ApplicationServices.Document Documento{get;internal set;}
        public AcDb.Database Banco{get;internal set;}
        /// <summary>Transação do AutoCAD aberta para o trecho (desfeita no modo leitura).</summary>
        public AcDb.Transaction Transacao{get;internal set;}
        public bool Escrita{get;internal set;}
        public void Escrever(object texto){if(saida.Length<200_000)saida.AppendLine(texto?.ToString());}
        /// <summary>Abre um objeto do AS pelo handle do AS ou da entidade. Descarte com using quando abrir muitos.</summary>
        public FilerObject Abrir(string handle)=>McpModelo.Abrir(handle);
        /// <summary>Ids de todos os objetos do AS no modelo (abra com DatabaseManager.Open e descarte com using).</summary>
        public Autodesk.AdvanceSteel.CADLink.Database.ObjectId[] IdsDoModelo(){DatabaseManager.GetModelObjectIds(out Autodesk.AdvanceSteel.CADLink.Database.ObjectId[] ids);return ids;}
        /// <summary>Inventário de peças do fluxo (mesmas massas da lista de materiais).</summary>
        public List<RMV1.Materials.MaterialInstance> Inventario()=>Runtime.Inventory();
    }

    static class McpCodigo
    {
        static int contador;
        static string PastaCodigo=>Path.Combine(McpHost.Pasta,"codigo");

        [Ferramenta("csharp_leitura",EsperaMaximaS=180)]
        static object Leitura(JsonElement a)=>Rodar(a,false);
        [Ferramenta("csharp_escrita",Escrita=true,EsperaMaximaS=180)]
        static object Escrita(JsonElement a)=>Rodar(a,true);

        const string Cabecalho=@"using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AdvanceSteel.Modelling;
using Autodesk.AdvanceSteel.Services;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;
using AcDb = Autodesk.AutoCAD.DatabaseServices;
using AcGe = Autodesk.AutoCAD.Geometry;
using AsGe = Autodesk.AdvanceSteel.Geometry;
using AsId = Autodesk.AdvanceSteel.CADLink.Database.ObjectId;
using Loc = Autodesk.AdvanceSteel.ConstructionTypes.AtomicElement.eAssemblyLocation;
using RMV1.Mcp;
";
        internal static string Fonte(string codigo)
        {
            if(codigo.Contains("class TrechoMcp"))return Cabecalho+codigo;
            return Cabecalho+"public static class TrechoMcp\n{\n    public static object Executar(TrechoContexto ctx)\n    {\n"+codigo+"\n    }\n}\n";
        }

        static object Rodar(JsonElement a,bool escrita)
        {
            string codigo=A.Texto(a,"codigo")??throw new RecusaMcp("Informe 'codigo' (corpo de um método que recebe 'ctx' e devolve um objeto, ou uma classe TrechoMcp com Executar(TrechoContexto ctx)).");
            string descricao=A.Texto(a,"descricao","");
            if(codigo.Length>200_000)throw new RecusaMcp("Trecho grande demais (máx. 200 mil caracteres).");
            var doc=AcApp.DocumentManager.MdiActiveDocument??throw new RecusaMcp("Nenhum documento aberto no AS.");
            int n=System.Threading.Interlocked.Increment(ref contador);
            Directory.CreateDirectory(PastaCodigo);
            string baseNome=Path.Combine(PastaCodigo,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"_"+Environment.ProcessId+"_"+n+(escrita?"_ESCRITA":"_leitura"));
            string fonte=Fonte(codigo);
            File.WriteAllText(baseNome+".cs","// "+descricao.Replace("\n"," ")+"\n// modelo: "+doc.Name+"\n"+fonte,new UTF8Encoding(false));
            var rel=Compilar(fonte,"TrechoMcp_"+n,out var erros);
            if(rel==null){Guardar(baseNome,new{status="nao_compilou",erros});return new{status="nao_compilou",erros,arquivo=baseNome+".cs"};}
            var ctx=new TrechoContexto{Documento=doc,Banco=doc.Database,Escrita=escrita};
            var alc=new AssemblyLoadContext("asrm2-trecho-"+n,isCollectible:true);
            object resultado=null;string status;string falha=null;
            try
            {
                var asm=alc.LoadFromStream(new MemoryStream(rel));
                var metodo=asm.GetType("TrechoMcp")?.GetMethod("Executar",BindingFlags.Public|BindingFlags.Static,null,new[]{typeof(TrechoContexto)},null)
                    ??throw new RecusaMcp("O trecho precisa de 'public static object Executar(TrechoContexto ctx)' na classe TrechoMcp.");
                using var trava=doc.LockDocument();
                using var acesso=new DocumentAccess(null,false);
                using var tr=doc.Database.TransactionManager.StartTransaction();
                ctx.Transacao=tr;
                try
                {
                    resultado=metodo.Invoke(null,new object[]{ctx});
                    if(escrita){tr.Commit();acesso.Commit();status="gravado";}
                    else{tr.Abort();acesso.DiscardAllChanges();status="ok (nada gravado)";}
                }
                catch(TargetInvocationException t)
                {
                    try{tr.Abort();}catch{}try{acesso.DiscardAllChanges();}catch{}
                    var e=t.InnerException??t;falha=e.GetType().Name+": "+e.Message+"\n"+Pilha(e);status="erro (desfeito)";
                }
            }
            finally{alc.Unload();}
            object serial;try{serial=JsonSerializer.SerializeToElement(resultado,new JsonSerializerOptions{MaxDepth=32,ReferenceHandler=System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles,
                NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals});}
            catch(Exception ex){serial=resultado?.ToString()+" (não serializável: "+ex.Message+")";}
            string texto=ctx.saida.ToString();
            var r=new{status,modo=escrita?"escrita":"leitura",resultado=serial,saida=texto.Length>0?texto:null,erro=falha,arquivo=baseNome+".cs"};
            Guardar(baseNome,r);
            if(escrita)McpHost.Registrar("csharp_escrita",descricao+" -> "+status+" ("+baseNome+".cs)",falha==null,0,"escrita");
            return r;
        }
        static string Pilha(Exception e){var s=e.StackTrace??"";var linhas=s.Split('\n').Where(l=>l.Contains("TrechoMcp")).Take(5);return string.Join("\n",linhas).Trim();}
        static void Guardar(string baseNome,object r){try{File.WriteAllText(baseNome+".resultado.json",JsonSerializer.Serialize(r,new JsonSerializerOptions{WriteIndented=true,
            NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals}),new UTF8Encoding(false));}catch{}}

        // ---------------- Roslyn do AutoCAD ----------------
        static bool preparado;
        static void Preparar()
        {
            if(preparado)return;preparado=true;
            string acad=Path.GetDirectoryName(typeof(AcApp).Assembly.Location);
            AssemblyLoadContext.Default.Resolving+=(ctx,nome)=>
            {
                if(nome.Name==null||!nome.Name.StartsWith("Microsoft.CodeAnalysis",StringComparison.OrdinalIgnoreCase))return null;
                string f=Path.Combine(acad,nome.Name+".dll");
                return File.Exists(f)?ctx.LoadFromAssemblyPath(f):null;
            };
        }
        internal static byte[] Compilar(string fonte,string nome,out List<string> erros){Preparar();return CompilarRoslyn(fonte,nome,out erros);}
        [MethodImpl(MethodImplOptions.NoInlining)]
        static byte[] CompilarRoslyn(string fonte,string nome,out List<string> erros)
        {
            var refs=new List<Microsoft.CodeAnalysis.MetadataReference>();var vistos=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if(asm.IsDynamic)continue;string loc;try{loc=asm.Location;}catch{continue;}
                if(string.IsNullOrEmpty(loc)||!File.Exists(loc)||!vistos.Add(Path.GetFileName(loc)))continue;
                try{refs.Add(Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(loc));}catch{}
            }
            var arvore=Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(fonte,new Microsoft.CodeAnalysis.CSharp.CSharpParseOptions(Microsoft.CodeAnalysis.CSharp.LanguageVersion.CSharp12));
            var comp=Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(nome,new[]{arvore},refs,
                new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary,
                    platform:Microsoft.CodeAnalysis.Platform.X64,optimizationLevel:Microsoft.CodeAnalysis.OptimizationLevel.Debug));
            using var ms=new MemoryStream();
            var r=comp.Emit(ms);
            erros=r.Diagnostics.Where(d=>d.Severity==Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Take(30)
                .Select(d=>{var l=d.Location.GetLineSpan();return "linha "+(l.StartLinePosition.Line+1-Deslocamento(fonte))+": "+d.GetMessage();}).ToList();
            return r.Success?ms.ToArray():null;
        }
        /// <summary>Linhas acrescentadas antes do código da IA (cabeçalho e, no modo corpo, as 4 linhas da classe/método).</summary>
        static int Deslocamento(string fonte)=>Cabecalho.Count(c=>c=='\n')+(fonte.Contains("public static class TrechoMcp\n{\n    public static object Executar(TrechoContexto ctx)\n    {\n")?4:0);
    }
}
