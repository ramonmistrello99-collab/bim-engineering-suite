// RMV1_Runtime.ArranjoTanque.cs - AS RM 1.1: ARRANJO GERAL do tanque (planta, elevações e isométrica na MENOR quantidade de folhas A1), 30/10/2026.
// Antes: o fluxo do TANQUE só gerava folhas de peças (DP/DV/DF/DL) e de planificação (FP): nenhuma folha de conjunto geral (usuário: "O FLUXO DO
// TANQUE NÃO ESTÁ ... GERANDO OS DESENHOS COMPLETOS ... ELEVAÇÃO, CORTES, PLANTAS, ISOMÉTRICOS"). A plataforma já tem o arranjo por câmeras do AS
// (as_arranjo_geral_auto.ps1: planta + elevações + isométrica numa folha A1, ou 2 se não couber); o fluxo antigo, porém, só roda para plataforma
// (duas travas de perfil + cadastro de obra). Aqui o fluxo do tanque chama um embrulho próprio (Scripts_Claude\arranjo_tanque.ps1) por processo
// externo, como o executor da plataforma faz, e carimba a folha com o mesmo desenhista das listas (atributos + linha de revisão).
// Ordem em Gerar: pranchas nativas -> ARRANJO (salva o modelo, cria câmeras) -> planificação FP -> lista de materiais; assim o hash do modelo que as
// folhas FP e a lista gravam já é o final. A folha GA vive na pasta Details, fora de estado.json e do pacote de emissão (primeira entrega desta
// função): ela é conferida por evidência própria (arranjo.json): arquivo, hash e as peças do plano (impressão digital), não pelo hash do modelo.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using RMV1.Fluxos;
using RMV1.Materials;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace RMV1
{
    // ArranjoFolha/ArranjoEvidencia e a conferência da emissão ficam em src/Planificacao/RMV1_PlanificacaoPolicy.cs (a emissão já depende dele)
    public static partial class Runtime
    {
        public const string ArranjoPrefixo="DM";
        public static bool ArranjoAtivo(FlowProject p)=>p.ActiveProfile=="TANQUE";
        public static string ArranjoEstado(FlowProject p)=>Path.Combine(Output(p),"arranjo.json");
        public static string ArranjoPasta(FlowProject p)=>Path.Combine(Output(p),"arranjo");
        /// <summary>Código da n-ésima folha de arranjo (DM-01...); GA se o perfil já usa DM para outro grupo.</summary>
        public static string ArranjoCodigo(FlowProject p,int n)
        {
            string prefix=p.Active.SheetOrder.Any(g=>string.Equals(g.Prefix,ArranjoPrefixo,StringComparison.OrdinalIgnoreCase))?"GA":ArranjoPrefixo;
            return prefix+"-"+n.ToString("00");
        }
        /// <summary>Marca de andamento do Gerar (hora, thread) em gerar-diag.log da pasta de saída; nunca derruba o comando.</summary>
        public static void GerarDiag(FlowProject p,string text)
        {
            try{File.AppendAllText(Path.Combine(Output(p),"gerar-diag.log"),DateTime.Now.ToString("HH:mm:ss.fff")+" [t"+Environment.CurrentManagedThreadId+"] "+text+Environment.NewLine,new UTF8Encoding(false));}catch{}
        }
        public static ArranjoEvidencia ArranjoLer(FlowProject p)
        {
            string path=ArranjoEstado(p);return File.Exists(path)?JsonSerializer.Deserialize<ArranjoEvidencia>(File.ReadAllText(path)):null;
        }
        /// <summary>Pendências do arranjo geral para a conferência. Sem evidência não há pendência (função nova: modelos já emitidos não passam a falhar).</summary>
        public static List<string> ArranjoPendencias(FlowProject p)
        {
            var issues=new List<string>();if(!ArranjoAtivo(p))return issues;
            var e=ArranjoLer(p);if(e==null)return issues;
            foreach(var s in e.Sheets)
            {
                if(!File.Exists(s.File))issues.Add(s.Code+": folha de arranjo geral não encontrada ("+s.File+"); gere novamente.");
                else if(!string.Equals(Hash(s.File),s.Sha256,StringComparison.OrdinalIgnoreCase))issues.Add(s.Code+": folha de arranjo geral alterada depois da geração; gere novamente.");
            }
            if(!string.Equals(e.PlanFingerprint,FlowRunner.Plan(p).Fingerprint,StringComparison.Ordinal))issues.Add("As peças do plano mudaram depois do arranjo geral; gere novamente.");
            return issues;
        }
        /// <summary>Tipo das folhas de arranjo geral na emissão (o mesmo SHEET_KINDS de emissao_rmv1.py).</summary>
        public const string ArranjoKind=PlanificacaoPolicy.ArranjoKind;
        /// <summary>Folhas de arranjo geral registradas (vazio sem evidência ou fora do tanque), como registros de prancha da emissão.</summary>
        public static List<SheetRecord> ArranjoSheets(FlowProject p)
        {
            var e=ArranjoAtivo(p)?ArranjoLer(p):null;
            return e==null?new():e.Sheets.Select(s=>new SheetRecord{File=s.File,Code=s.Code,Kind=ArranjoKind}).ToList();
        }
        static string ArranjoScript()=>new[]{Path.Combine(Home,"Legacy","Scripts_Claude","arranjo_tanque.ps1"),Path.Combine(Home,"bin","Legacy","Scripts_Claude","arranjo_tanque.ps1")}.FirstOrDefault(File.Exists)
            ??throw new InvalidOperationException("arranjo_tanque.ps1 não encontrado no pacote AS RM 1.1.");
        static readonly StringBuilder arranjoLog=new();static readonly object arranjoGate=new();
        /// <summary>
        /// Lança o embrulho do arranjo num Windows PowerShell à parte e DEVOLVE NA HORA (não espera o processo). Ao terminar (bem ou mal), o próprio embrulho
        /// manda ao AS, por COM, o comando de continuação (parâmetro -Continuar = RMV1_GERARFIM), como o executor da plataforma faz com os RMV1T_*: um comando
        /// de verdade começa num contexto de comando limpo. Antes o plugin esperava o processo e seguia por ExecuteInCommandContextAsync/SendStringToExecute
        /// de dentro do Idle, e o AutoCAD nunca executava a continuação (Gerar parava em silêncio; ensaios limpo6 e limpo10-13, 30/10/2026).
        /// </summary>
        public static void ArranjoIniciar(FlowProject p,string continuar)
        {
            string model=Model,details=Path.Combine(Path.GetDirectoryName(model),Path.GetFileNameWithoutExtension(model),"Details"),folder=ArranjoPasta(p);
            Directory.CreateDirectory(folder);
            string resultPath=Path.Combine(folder,"arranjo_tanque.json");if(File.Exists(resultPath))File.Delete(resultPath);   // sem resultado velho: arquivo ausente = embrulho não terminou
            var start=new ProcessStartInfo("powershell.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,WorkingDirectory=Home};
            // mesmo cuidado do executor da plataforma (26/10/2026): PSModulePath do 5.1, senão um AS aberto por pwsh 7 herda módulos do 7
            string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            start.Environment["PSModulePath"]=string.Join(";",new[]{Path.Combine(windows,"System32","WindowsPowerShell","v1.0","Modules"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindowsPowerShell","Modules")});
            string python=Dependency("pythonExecutable");
            start.Environment["PATH"]=Path.GetDirectoryName(python)+";"+Environment.GetEnvironmentVariable("PATH");
            start.Environment["PYTHONUTF8"]="1";start.Environment["RMV1_AS_PID"]=Environment.ProcessId.ToString();start.Environment["RMV1_MODEL_PATH"]=model;
            foreach(string a in new[]{"-NoProfile","-ExecutionPolicy","Bypass","-File",ArranjoScript(),"-Modelo",model,"-Detalhes",details,"-Trabalho",folder,"-Refazer","-Continuar",continuar})start.ArgumentList.Add(a);
            lock(arranjoGate)arranjoLog.Clear();
            var process=new Process{StartInfo=start,EnableRaisingEvents=true};
            process.OutputDataReceived+=(s,e)=>{if(e.Data!=null)lock(arranjoGate)arranjoLog.AppendLine(e.Data);};
            process.ErrorDataReceived+=(s,e)=>{if(e.Data!=null)lock(arranjoGate)arranjoLog.AppendLine("ERRO: "+e.Data);};
            if(!process.Start())throw new InvalidOperationException("Não foi possível iniciar o arranjo geral.");
            process.BeginOutputReadLine();process.BeginErrorReadLine();
        }
        /// <summary>Conclui o arranjo depois que o embrulho terminou (chamado pelo comando de continuação): lê o resultado, carimba e grava a evidência.</summary>
        public static ArranjoEvidencia ArranjoConcluir(FlowProject p)
        {
            string model=Model,folder=ArranjoPasta(p),resultPath=Path.Combine(folder,"arranjo_tanque.json");string log;lock(arranjoGate)log=arranjoLog.ToString().Trim();
            if(!File.Exists(resultPath))throw new InvalidOperationException("O arranjo geral não registrou o resultado.\n"+log);
            using var result=JsonDocument.Parse(File.ReadAllText(resultPath,Encoding.UTF8));var root=result.RootElement;
            if(root.TryGetProperty("erro",out var erro)&&!string.IsNullOrWhiteSpace(erro.GetString()))throw new InvalidOperationException("O arranjo geral parou: "+erro.GetString()+"\n"+log);
            var sheets=new List<ArranjoFolha>();int n=0;
            foreach(var f in root.GetProperty("folhas").EnumerateArray())sheets.Add(new ArranjoFolha{File=f.GetProperty("arquivo").GetString(),Code=ArranjoCodigo(p,++n)});
            if(sheets.Count==0)throw new InvalidOperationException("O arranjo geral não produziu folha.\n"+log);
            ArranjoCarimbar(p,sheets,folder);
            foreach(var s in sheets)s.Sha256=Hash(s.File);
            var e=new ArranjoEvidencia{ModelPath=model,PlanFingerprint=FlowRunner.Plan(p).Fingerprint,Scale=root.TryGetProperty("escala",out var sc)?sc.GetString()??"":"",Objects=root.TryGetProperty("objetos",out var ob)?ob.GetInt32():0,
                OutsideBody=root.TryGetProperty("foraDoCorpo",out var fo)&&fo.ValueKind==JsonValueKind.Array?fo.EnumerateArray().Select(x=>x.GetString()).ToList():new(),Sheets=sheets,GeneratedUtc=DateTime.UtcNow.ToString("O"),Log=log};
            Save(ArranjoEstado(p),e);return e;
        }
        /// <summary>QUADRO DE MARCAS na primeira folha de arranjo (coluna da direita reservada pelo arranjo), com as marcas da lista de materiais, e
        /// refaz o hash da evidência (a folha mudou). Chamado ao fim de Materials(true), depois que a lista conferida existe. Devolve a mensagem ou null.</summary>
        public static string ArranjoQuadro(FlowProject p,MaterialPackage package)
        {
            var e=ArranjoAtivo(p)?ArranjoLer(p):null;
            if(e==null||e.Sheets.Count==0||package?.GlobalRows==null)return null;
            var first=e.Sheets[0];
            // quadro de fixações (parafusos do modelo) logo abaixo do quadro de marcas; se a leitura falhar o quadro de marcas sai sozinho
            List<MaterialsAdapter.FastenerLine> fix=null;try{fix=FastenerLines();}catch(Exception error){GerarDiag(p,"fixações NÃO lidas: "+error.Message.Split('\n')[0]);}
            var item=MaterialsAdapter.MarksBoardSheet(first.File,package.GlobalRows,fasteners:fix) as Dictionary<string,object>;if(item==null)return null;
            // DesenharTabelas apaga a camada da lista (RMV1-LISTA) antes de desenhar, e a linha de revisão do carimbo vive nela: o mesmo item leva
            // atributos e revisão de novo, senão o quadro apagaria a revisão que o carimbo acabou de gravar (achado do agente, 30/10/2026)
            ArranjoCarimboNoItem(first,item);
            string spec=Path.Combine(ArranjoPasta(p),"arranjo-quadro.json");
            File.WriteAllText(spec,JsonSerializer.Serialize(new[]{item},new JsonSerializerOptions{WriteIndented=true}),new UTF8Encoding(false));
            string log=Base.Desenho.Desenhista.DesenharTabelas(spec,MaterialsAdapter.DrawingLayer);
            if(log!=null&&log.Contains("ERRO"))throw new InvalidOperationException("Quadro de marcas do arranjo geral: "+log);
            string marcas=ArranjoMarcas(p,package);       // marcas nativas do AS (estilos 146/147) ou, sem elas, balões do quadro com chamada até a peça
            foreach(var s in e.Sheets)s.Sha256=Hash(s.File);
            Save(ArranjoEstado(p),e);
            return "Quadro de marcas"+(fix==null?"":" e de fixações ("+MaterialsAdapter.GroupFasteners(fix).Sum(g=>g.Count)+" parafuso(s))")+" desenhado em "+first.Code+" ("+package.GlobalRows.Count+" marca(s)). "+marcas;
        }
        /// <summary>
        /// Nome das vistas dos detalhes nativos do tanque (usuário, DV-01: "faltou o nome das elevações"): ELEVAÇÃO / VISTA SUPERIOR / VISTA INFERIOR nos detalhes com 2 ou mais
        /// vistas, só pela geometria da folha (Desenhista.NomearVistas). Roda ANTES da lista de materiais: a prova da lista guarda o hash das folhas e a lista é gravada depois.
        /// Falha daqui não derruba a geração.
        /// </summary>
        public static string VistasNativas(FlowProject p)
        {
            try
            {
                if(!ArranjoAtivo(p))return null;
                var sheets=ActiveSheets(p);if(sheets.Count==0)return null;
                string spec=Path.Combine(Output(p),"vistas-nativas.json");
                File.WriteAllText(spec,JsonSerializer.Serialize(sheets.Select(s=>new{arquivo=s.File}),new JsonSerializerOptions{WriteIndented=true}),new UTF8Encoding(false));
                string log=Base.Desenho.Desenhista.NomearVistas(spec);
                if(log!=null&&log.Contains("ERRO"))throw new InvalidOperationException(log.Trim());
                GerarDiag(p,"nomes das vistas: "+(log??"").Replace("\r","").Replace("\n"," | ").Trim());
                return log;
            }
            catch(Exception error){GerarDiag(p,"nomes das vistas NÃO escritos: "+error.Message.Split('\n')[0]+" | "+string.Join(" ; ",(error.StackTrace??"").Split('\n').Take(3).Select(l=>l.Trim())));return null;}
        }
        public const string ArranjoCamadaMarcas="PAG-MARCAS";
        /// <summary>
        /// Marcas do arranjo geral com linha de chamada (30/10/2026; usuário: "essas tag tinha que ser melhor posicionadas e podia ter uma linha de chamada para o
        /// local exato da peça"). As marcas nativas do AS (1..19, sem chamada, e que nem batiam com o quadro 1000..1015) são apagadas na geração do arranjo; aqui o
        /// script marcas_tanque.py calcula balão + chamada de cada marca do quadro (geometria real das peças) e o desenhista grava na camada PAG-MARCAS.
        /// O mapa peça -> marca usa o handle COM (handle do AS + 1), o mesmo das caixas e da geometria do arranjo. Falha daqui não derruba o quadro.
        /// </summary>
        static string ArranjoMarcas(FlowProject p,MaterialPackage package)
        {
            try
            {
                string folder=ArranjoPasta(p);
                // 04/11/2026 (usuário: marcas "igual do Revit nativo"): com os estilos 146/147 no banco do AS, o próprio AS desenhou a marca da PEÇA com
                // chamada, ligada à peça (as_arranjo_geral_auto.ps1 grava marcas_nativas.json). Então NÃO desenha balões por cima; sem marca nativa
                // nenhuma (estilos ausentes, folha velha) segue o caminho antigo abaixo.
                int nativas=MarcasNativasArranjo(folder);
                if(nativas>0){GerarDiag(p,"marcas do arranjo: "+nativas+" marca(s) nativa(s) do AS (estilos 146/147) - balões do fluxo não desenhados");
                    return "Marcas nativas do AS (marca da peça com chamada): "+nativas+" nas vistas do arranjo.";}
                string script=new[]{Path.Combine(Home,"scripts","marcas_tanque.py"),Path.Combine(Home,"bin","scripts","marcas_tanque.py")}.FirstOrDefault(File.Exists)
                    ??throw new InvalidOperationException("marcas_tanque.py não encontrado no pacote AS RM 1.1.");
                var itens=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                foreach(var row in package.GlobalRows)
                    foreach(string h in row.Handles)
                        if(long.TryParse(h,System.Globalization.NumberStyles.HexNumber,null,out long v))itens[(v+1).ToString("X")]=row.Item;
                string map=Path.Combine(folder,"itens_marcas.json");
                File.WriteAllText(map,JsonSerializer.Serialize(new{itens}),new UTF8Encoding(false));
                string saida=PlanificacaoFlow.RodaScript(script,folder,map);
                string ops=Path.Combine(folder,"marcas_ops.json");
                if(!File.Exists(ops))throw new InvalidOperationException("marcas_tanque.py não gravou marcas_ops.json: "+saida);
                string log=Base.Desenho.Desenhista.DesenharOps(ops,ArranjoCamadaMarcas);
                if(log!=null&&log.Contains("ERRO"))throw new InvalidOperationException(log);
                GerarDiag(p,"marcas do arranjo: "+saida.Trim());
                return "Marcas com chamada: "+itens.Values.Distinct().Count()+" marca(s) nas vistas do arranjo.";
            }
            catch(Exception error){GerarDiag(p,"marcas do arranjo NÃO desenhadas: "+error.Message.Split('\n')[0]);return "AVISO: marcas com chamada NÃO desenhadas ("+error.Message.Split('\n')[0]+").";}
        }
        /// <summary>Total de marcas nativas do AS nas folhas do arranjo (marcas_nativas.json do as_arranjo_geral_auto.ps1); 0 sem o arquivo ou se ilegível.</summary>
        internal static int MarcasNativasArranjo(string folder)
        {
            try
            {
                string f=Path.Combine(folder,"marcas_nativas.json");if(!File.Exists(f))return 0;
                using var doc=JsonDocument.Parse(File.ReadAllText(f));
                if(!doc.RootElement.TryGetProperty("folhas",out var fs)||fs.ValueKind!=JsonValueKind.Object)return 0;
                int n=0;foreach(var x in fs.EnumerateObject())if(x.Value.TryGetProperty("marcas",out var m)&&m.TryGetInt32(out int k))n+=k;
                return n;
            }
            catch{return 0;}
        }
        public const string ArranjoTitulo="ARRANJO GERAL - PLANTA, ELEVAÇÕES E ISOMÉTRICA";
        /// <summary>Atributos do carimbo (número DM-nn, título, projeto...) e linha de revisão de uma folha de arranjo, no item do spec do desenhador.</summary>
        static void ArranjoCarimboNoItem(ArranjoFolha s,Dictionary<string,object> row)
        {
            var issue=Issue();var today=DateTime.Today;
            var stamp=new Dictionary<string,string>(StampAttributes(issue,today),StringComparer.OrdinalIgnoreCase);
            stamp["DRAWING_NO"]=s.Code;stamp["TITULO"]=string.IsNullOrEmpty(s.Title)?ArranjoTitulo:s.Title;
            row["atributos"]=stamp;
            var cells=RevisionCells(issue,today);
            if(cells.Count>0)row["revisao"]=new{linhas=new[]{new{y=cells[0].Y,celulas=cells.Select(c=>new{txt=c.Text,xa=c.Xa,xb=c.Xb,al=c.Align}).ToArray()}}};
        }
        static void ArranjoCarimbar(FlowProject p,List<ArranjoFolha> sheets,string folder)
        {
            var items=new List<object>();
            foreach(var s in sheets)
            {
                var row=new Dictionary<string,object>{["arquivo"]=s.File};ArranjoCarimboNoItem(s,row);
                items.Add(row);
            }
            string spec=Path.Combine(folder,"arranjo-carimbo.json");
            File.WriteAllText(spec,JsonSerializer.Serialize(items,new JsonSerializerOptions{WriteIndented=true}),new UTF8Encoding(false));
            string log=Base.Desenho.Desenhista.DesenharTabelas(spec,MaterialsAdapter.DrawingLayer);
            if(log!=null&&log.Contains("ERRO"))throw new InvalidOperationException("Carimbo do arranjo geral: "+log);
        }
    }
}
