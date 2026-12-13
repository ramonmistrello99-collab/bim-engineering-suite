// Regras adicionais apenas do snapshot R.M.V1. Nenhuma alteração no módulo Fluxos original.
using System;
using System.Collections.Generic;
using System.Linq;
namespace RMV1.Fluxos
{
    public sealed partial class FlowPart
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public string AssemblyTopologyIssue { get; set; }
        /// <summary>28/10/2026 (ensaio, item 19): nome da peça para o usuário (seção do perfil ou "CHAPA e"). Nunca gravado (inventário,
        /// impressão digital e plano.json não mudam).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public string Nome { get; set; }
    }
    public sealed partial class FlowSettings
    {
        // Folhas de planificação (grupo planificacao). Gravado só quando true: JSON e impressão digital dos projetos existentes não mudam.
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool DisablePlateDevelopments {get;set;}
    }
    public static partial class FlowPolicy
    {
        /// <summary>Tipo das chapas de caldeiraria (PAGCH) tiradas das pranchas nativas: ficam só nas folhas de planificação FP.</summary>
        public const string DevelopmentKind="caldeiraria";
        /// <summary>Handles PAGCH a separar do fluxo nativo (null = nenhum). Registrado pelo host do AS; offline fica null.</summary>
        public static Func<ISet<string>> PlateDevelopmentHandles;
        /// <summary>DBMOD com alteração de OBJETOS do desenho (bit 1). Vista (16), janela (8) e variáveis (4) não mudam peças nem o DWG
        /// salvo que a emissão arquiva; exigir QSAVE por elas mudava o hash do arquivo e invalidava folhas/lista já conferidas.</summary>
        public static bool UnsavedObjectChanges(int dbmod)=>(dbmod&1)!=0;
        static string GuidKey(string g)=>(g??"").Trim().Trim('{','}').ToLowerInvariant();
        /// <summary>Modelo movido de pasta/PC (caminho do OneDrive muda com o usuário): mesmo FingerprintGuid e mesmo nome de arquivo,
        /// caminho diferente -> o cadastro passa a apontar para o caminho atual. GUID diferente (cópia de outro modelo) não é tocado.</summary>
        public static bool RebaseModelPath(FlowProject p,string currentModel,string currentGuid,out string previous)
        {
            previous=null;
            if(p==null||string.IsNullOrWhiteSpace(p.ModelPath)||string.IsNullOrWhiteSpace(currentModel))return false;
            string a=System.IO.Path.GetFullPath(p.ModelPath),b=System.IO.Path.GetFullPath(currentModel);
            if(string.Equals(a,b,StringComparison.OrdinalIgnoreCase))return false;
            if(GuidKey(p.ModelGuid)!=GuidKey(currentGuid)||!string.Equals(System.IO.Path.GetFileName(a),System.IO.Path.GetFileName(b),StringComparison.OrdinalIgnoreCase))return false;
            previous=p.ModelPath;p.ModelPath=currentModel;return true;
        }
        public static List<string> DevelopmentHandles(IEnumerable<FlowPart> model)=>model.Where(p=>p.Kind==DevelopmentKind).Select(p=>p.Handle).OrderBy(h=>h,StringComparer.OrdinalIgnoreCase).ToList();
        /// <summary>Escopo sem nenhuma chapa/viga nativa (ex.: chute/tanque só com chapas do Revit): só o grupo planificacao trabalha.</summary>
        public static bool NativeScopeEmpty(FlowSettings s,IEnumerable<FlowPart> model)
        {
            var all=model.ToList();var lookup=all.ToDictionary(p=>p.Handle,StringComparer.OrdinalIgnoreCase);
            return (s.WholeModel?ResolveScope(s,all):s.Handles??new List<string>()).All(h=>!lookup.TryGetValue(h,out var p)||(p.Kind!="chapa"&&p.Kind!="viga"));
        }
        /// <summary>Escopo salvo do modelo completo: o nativo; se não houver chapas/vigas nativas, as chapas de caldeiraria (o escopo nunca fica vazio).
        /// Com peças nativas é exatamente ResolveScope (impressão digital inalterada).</summary>
        public static List<string> ScopeWithDevelopments(FlowSettings s,IEnumerable<FlowPart> model)
        {
            var all=model.ToList();var r=ResolveScope(s,all);
            return r.Count==0&&s.WholeModel&&!s.DisablePlateDevelopments?DevelopmentHandles(all):r;
        }
        // Recebe somente arestas nativas kInShop. Nunca agrupa pela string de marca.
        // Escolher principal ou renumerar não é responsabilidade deste resolvedor.
        public static List<string> ResolveShopTopology(IEnumerable<FlowPart> model,IDictionary<string,List<string>> links)
        {
            var all=model.ToList();
            var dev=PlateDevelopmentHandles?.Invoke();if(dev!=null)dev=new HashSet<string>(dev,StringComparer.OrdinalIgnoreCase);
            if(all.Any(p=>string.IsNullOrWhiteSpace(p.Handle))||all.Select(p=>p.Handle).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=all.Count)
                throw new InvalidOperationException("Inventário de topologia contém handle vazio ou repetido.");
            var byHandle=all.ToDictionary(p=>p.Handle,StringComparer.OrdinalIgnoreCase);
            var graph=all.ToDictionary(p=>p.Handle,p=>new HashSet<string>(StringComparer.OrdinalIgnoreCase),StringComparer.OrdinalIgnoreCase);
            var unresolved=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var p in all){p.MainHandle=null;p.HasConnections=false;p.AssemblyTopologyIssue=null;}
            foreach(var edge in links??new Dictionary<string,List<string>>())
            {
                if(!byHandle.ContainsKey(edge.Key))throw new InvalidOperationException("Origem kInShop fora do inventário: "+edge.Key);
                foreach(string target in edge.Value??new List<string>())
                {
                    if(string.Equals(target,edge.Key,StringComparison.OrdinalIgnoreCase))continue;
                    if(string.IsNullOrWhiteSpace(target)||!byHandle.ContainsKey(target)){unresolved.Add(edge.Key);continue;}
                    graph[edge.Key].Add(target);graph[target].Add(edge.Key);
                }
            }
            var visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var issues=new List<string>();
            foreach(var start in all.OrderBy(p=>p.Handle,StringComparer.OrdinalIgnoreCase))
            {
                if(visited.Contains(start.Handle))continue;
                var component=new List<FlowPart>();var queue=new Queue<string>();queue.Enqueue(start.Handle);
                while(queue.Count>0){string h=queue.Dequeue();if(!visited.Add(h))continue;component.Add(byHandle[h]);foreach(string n in graph[h])queue.Enqueue(n);}
                component=component.OrderBy(p=>p.Handle,StringComparer.OrdinalIgnoreCase).ToList();
                // Componente só de chapas PAGCH: sai das pranchas nativas (escopo, DP e DF próprio) e fica com o grupo planificacao.
                // Conjunto misto (PAGCH ligada a peças comuns) continua no fluxo nativo como antes.
                if(dev!=null&&dev.Count>0&&component.All(p=>dev.Contains(p.Handle)&&!unresolved.Contains(p.Handle)))
                {
                    foreach(var p in component){p.Kind=DevelopmentKind;p.MainPart=false;p.MainHandle=null;p.HasConnections=component.Count>1;p.AssemblyTopologyIssue=null;}
                    continue;
                }
                var heads=component.Where(p=>p.MainPart).ToList();
                string label=string.Join(", ",component.Take(8).Select(p=>p.Handle))+(component.Count>8?"…":"");
                string issue=null;
                if(component.Any(p=>unresolved.Contains(p.Handle)))issue="Componente kInShop ["+label+"]: membros fora do inventário; conferir a montagem completa.";
                else if(heads.Count==0)issue=SemPrincipal(component.Count,component.Select(p=>p.Nome),label);
                else if(heads.Count>1)issue="Componente kInShop ["+label+"]: mais de um principal ("+string.Join(", ",heads.Select(p=>p.Handle))+"); conferir sem substituir marcas.";
                var marks=component.Select(p=>p.Assembly).Where(ValidMark).Distinct(StringComparer.Ordinal).ToList();
                if(issue==null&&marks.Count>1)issue="Componente kInShop ["+label+"]: marcas de montagem válidas conflitantes; reconciliar preservando as existentes.";
                if(issue==null&&marks.Count==1&&component.Any(p=>!ValidMark(p.Assembly)))issue="Componente kInShop ["+label+"]: montagem parcialmente marcada; reconciliar sem substituir marcas válidas.";
                foreach(var p in component)
                {
                    p.HasConnections=component.Count>1||unresolved.Contains(p.Handle);
                    if(heads.Count==1&&!p.Handle.Equals(heads[0].Handle,StringComparison.OrdinalIgnoreCase))p.MainHandle=heads[0].Handle;
                    p.AssemblyTopologyIssue=issue;
                }
                if(issue!=null)issues.Add(issue);
            }
            return issues;
        }
        /// <summary>Seção do AS sem a classe ("AISC Flat#@§@#Flat 3/16X1 1/2" -> "Flat 3/16X1 1/2").</summary>
        public static string NomeSecao(string secao){if(string.IsNullOrEmpty(secao))return "";int i=secao.LastIndexOf("#@§@#",StringComparison.Ordinal);return (i>=0?secao.Substring(i+5):secao).Trim();}
        /// <summary>28/10/2026 (ensaio, item 19): pendência de conjunto sem principal em linguagem do usuário; o Summary junta todas numa linha.</summary>
        public static string SemPrincipal(int pecas,IEnumerable<string> nomes,string handles)
            =>"Conjunto soldado sem peça principal de montagem: "+pecas+" peça(s) ("+string.Join("; ",(nomes??Enumerable.Empty<string>()).Where(n=>!string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal).Take(3))+") [peças "+handles+"]";
        static readonly System.Text.RegularExpressions.Regex SemPrincipalRx=new(@"^Conjunto soldado sem peça principal de montagem: (\d+) peça\(s\) \(([^)]*)\)");
        static List<string> AssemblyTopologyIssues(FlowSettings settings,IEnumerable<FlowPart> selected)
            =>settings.Assemblies||settings.ConnectionSheets?selected.Select(p=>p.AssemblyTopologyIssue).Where(s=>!string.IsNullOrEmpty(s)).Distinct().ToList():new List<string>();
    }

    // ===== Folha única de peças (chapas e vigas juntas): 31/10/2026 =====
    // RMV1_FolhaUnica.cs - AS RM 1.1: chapas e vigas numa folha só (DP) quando o projeto é pequeno (31/10/2026). Independente do AutoCAD/AS.
    // Pedido do usuário: "DV e DP poderiam ser uma folha só, se o projeto for bem pequeno". Decisões dele: AUTOMÁTICO quando as peças cabem numa folha A1; código
    // DP-01 (o título já é o mesmo, "DESENHOS DE PEÇAS (FABRICAÇÃO)"); se não couber, DUAS folhas como sempre (DP e DV).
    // Como funciona: o plano troca os jobs "chapas" e "vigas" por UM job "pecas" (mesmo processo 52, as peças dos dois). O AS detalha tudo junto e a folha sai com
    // Kind "pecas", com o prefixo e a numeração do grupo "chapas" (DP-01). O resto do fluxo trata "pecas" como as duas coisas (lista, cobertura, emissão).
    // ESTÁVEL ENTRE RODADAS: a decisão olha o estado.json da execução anterior: se já há folhas "pecas", continua junto; se já há folhas "chapas"/"vigas",
    // continua separado (um projeto já detalhado não muda de formato sozinho). Só um projeto sem folhas é decidido pelo tamanho.
    // Desligar: FlowSettings.SeparatePartSheets (JSON do fluxo; configure "mergePartSheets": false). Gravado só quando true.
    public sealed partial class FlowSettings
    {
        /// <summary>true = nunca juntar chapas e vigas (duas folhas, DP e DV). Gravado só quando true: o JSON e a impressão digital dos projetos existentes não mudam.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool SeparatePartSheets { get; set; }
    }

    public sealed partial class FlowPart
    {
        /// <summary>Maior lado (mm) da peça para estimar o detalhe: chapa = maior lado do menor retângulo que a cerca; viga reta = comprimento; viga curva = lado do quadrado
        /// que a cerca. 0 = desconhecido (sem estimativa não se junta). Nunca gravado: inventário e impressão digital não mudam.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public double FootprintLength { get; set; }
        /// <summary>Menor lado (mm) da chapa; 0 em viga (a seção não conta: a folha usa uma altura fixa por vista).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public double FootprintWidth { get; set; }
        [System.Text.Json.Serialization.JsonIgnore]
        public bool FootprintCurved { get; set; }
    }

    public static partial class FlowPolicy
    {
        /// <summary>Tipo da folha de chapas E vigas juntas (código do grupo "chapas": DP-01).</summary>
        public const string PartsKind = "pecas";
        /// <summary>Folha de peças individuais: chapas, vigas ou as duas juntas.</summary>
        public static bool IsPartSheetKind(string kind) => kind == "chapas" || kind == "vigas" || kind == PartsKind;
        /// <summary>A folha "pecas" usa o prefixo e a numeração do grupo "chapas" (DP).</summary>
        public static bool SheetBelongsToGroup(string sheetKind, string groupKind) => sheetKind == groupKind || (groupKind == "chapas" && sheetKind == PartsKind);
        /// <summary>Ordem dos tipos de folha para entrega: a do SheetOrder, com "pecas" no lugar do primeiro de chapas/vigas.</summary>
        public static List<string> SheetKindOrder(IEnumerable<string> groupKinds)
        {
            var r = groupKinds.ToList();
            if (!r.Contains(PartsKind)) { int i = r.FindIndex(k => k == "chapas" || k == "vigas"); r.Insert(i < 0 ? r.Count : i, PartsKind); }
            return r;
        }

        // Folha A1 (841 x 594): a área útil sem moldura, carimbo, NOTAS e lista de materiais; medida nas folhas do tanque (DP-01 e DV-01 de 31/10/2026).
        const double AreaUtil = 330000, LarguraUtil = 770, AlturaUtil = 420;
        // Fator de empacotamento medido: a estimativa dos detalhes (soma das caixas) x o espaço que o AS gastou (caixa das folhas DP-01 e DV-01 do tanque):
        // DP-01 1,66 e DV-01 1,25. 1,7 cobre o pior.
        const double FatorEmpacotamento = 1.7;
        const double EscalaDetalhe = 10;   // o AS usa 1:10 nas peças pequenas; escala maior só diminui o detalhe (a estimativa fica a favor da segurança)

        /// <summary>Caixa estimada (mm de papel) do detalhe de uma peça: título + vistas + cotas. Chapa: lados/escala + 28 de cotas, + 20 de título. Viga reta: comprimento/escala
        /// + 28, altura fixa (3 vistas). Viga curva: quadrado do lado/escala (+ a vista lateral). Null se a peça não tem dimensões.</summary>
        public static (double w, double h)? EstimatedDetailSize(FlowPart p)
        {
            if (p == null || !(p.FootprintLength > 0)) return null;
            double s = EscalaDetalhe, L = p.FootprintLength / s;
            if (p.Kind == "chapa")
            {
                if (!(p.FootprintWidth > 0)) return null;
                return (L + 28, p.FootprintWidth / s + 28 + 20);
            }
            if (p.FootprintCurved) return (L + 28, L + 28 + 20 + (L > 60 ? 40 : 0));
            return (L + 28, L >= 40 ? 95 : 60);
        }

        /// <summary>As peças (uma caixa por marca) cabem numa folha A1? Soma das caixas x fator de empacotamento dentro da área útil e cada caixa dentro da largura/altura útil.
        /// Sem dimensão de alguma peça = não cabe (não se estima). reason explica o "não".</summary>
        public static bool FitsOneSheet(IEnumerable<FlowPart> parts, out string reason)
        {
            double area = 0; int marcas = 0;
            foreach (var g in parts.GroupBy(p => string.IsNullOrWhiteSpace(p.Item) ? p.Handle : p.Item, StringComparer.Ordinal))
            {
                var box = EstimatedDetailSize(g.First());
                if (box == null) { reason = "sem as dimensões da marca " + g.Key + " para estimar a folha"; return false; }
                if (box.Value.w > LarguraUtil || box.Value.h > AlturaUtil) { reason = "a marca " + g.Key + " sozinha não cabe numa folha A1 na escala 1:10"; return false; }
                area += box.Value.w * box.Value.h; marcas++;
            }
            if (marcas == 0) { reason = "sem peças"; return false; }
            reason = null;
            if (area * FatorEmpacotamento > AreaUtil) { reason = marcas + " marcas ocupam cerca de " + Math.Round(area * FatorEmpacotamento / AreaUtil * 100) + " % de uma folha A1 (o limite é 100 %)"; return false; }
            return true;
        }

        /// <summary>Troca os jobs "chapas" e "vigas" por um só ("pecas") quando vale juntar. existingKinds = tipos de folha da execução anterior (null/vazio = projeto novo).
        /// Devolve true se juntou. Escreve em plan.Notes o que decidiu.</summary>
        public static bool MergePartJobs(FlowSettings s, FlowPlan plan, IDictionary<string, FlowPart> lookup, ISet<string> existingKinds)
        {
            var cj = plan.Jobs.FirstOrDefault(j => j.Kind == "chapas"); var vj = plan.Jobs.FirstOrDefault(j => j.Kind == "vigas");
            if (cj == null || vj == null || s.SeparatePartSheets || s.Profile == "PLATAFORMA_GUARDA_CORPO") return false;
            if (cj.ProcessKey != vj.ProcessKey || cj.ExpectedSelector != vj.ExpectedSelector) { plan.Notes.Add("chapas e vigas em folhas separadas: processos de desenho diferentes."); return false; }
            bool join;
            if (existingKinds != null && existingKinds.Contains(PartsKind)) join = true;                                              // já foi gerado junto: continua
            else if (existingKinds != null && (existingKinds.Contains("chapas") || existingKinds.Contains("vigas"))) return false;   // já foi gerado separado: continua (sem nota)
            else
            {
                var handles0 = cj.Handles.Concat(vj.Handles);
                join = FitsOneSheet(handles0.Where(lookup.ContainsKey).Select(h => lookup[h]), out string reason);
                if (!join) { plan.Notes.Add("chapas e vigas em folhas separadas (DP e DV): " + reason + "."); return false; }
            }
            var handles = cj.Handles.Concat(vj.Handles).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            int at = Math.Min(plan.Jobs.IndexOf(cj), plan.Jobs.IndexOf(vj));
            plan.Jobs.Remove(cj); plan.Jobs.Remove(vj);
            plan.Jobs.Insert(Math.Min(at, plan.Jobs.Count), new FlowJob { Kind = PartsKind, ProcessKey = cj.ProcessKey, ExpectedSelector = cj.ExpectedSelector, Handles = handles });
            plan.Notes.Add("chapas e vigas juntas numa folha só (DP): o projeto é pequeno. Para separar em DP e DV: configure \"mergePartSheets\": false.");
            return true;
        }
    }
}
