// Regras de perfis e planejamento. Independente do AutoCAD/Advance Steel.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RMV1.Fluxos
{
    public sealed partial class FlowSettings
    {
        public string Profile { get; set; }
        public bool Plates { get; set; } = true;
        public bool Beams { get; set; } = true;
        public bool Assemblies { get; set; } = true;
        public bool ConnectionSheets { get; set; }
        public bool IncludeRailing { get; set; }
        public bool IncludeStairs { get; set; }
        public bool KeepConnectionPlates { get; set; } = true;
        public bool PreserveItem { get; set; } = true;
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool FillMissingMarks { get; set; }
        public bool StampDrawingCode { get; set; } = true;
        public bool WholeModel { get; set; }
        public int MaximumPlateSheets { get; set; }
        public List<string> Handles { get; set; } = new List<string>();
        public List<SheetGroup> SheetOrder { get; set; } = new List<SheetGroup>();
    }
    public sealed class SheetGroup
    {
        public string Kind { get; set; }
        public string Prefix { get; set; }
        public int Start { get; set; } = 1;
        public int ProcessKey { get; set; }
        public int ExpectedSelector { get; set; }
    }
    public sealed class FlowProject
    {
        public int SchemaVersion { get; set; } = 1;
        public string ModelPath { get; set; }
        public string ModelGuid { get; set; }
        public string ActiveProfile { get; set; }
        public Dictionary<string, FlowSettings> Profiles { get; set; } = new Dictionary<string, FlowSettings>();
        public FlowSettings Active => Profiles.TryGetValue(ActiveProfile ?? "", out var x) ? x : throw new InvalidOperationException("Escolha um perfil de fluxo.");
    }
    public sealed partial class FlowPart
    {
        public string Handle { get; set; }
        public string Kind { get; set; }
        public string Item { get; set; }
        public string Assembly { get; set; }
        public string Role { get; set; }
        public string Material { get; set; }
        public string Signature { get; set; }
        public bool MainPart { get; set; }
        public bool HasConnections { get; set; }
        public string MainHandle { get; set; }
    }
    public sealed class FlowJob
    {
        public string Kind { get; set; }
        public int ProcessKey { get; set; }
        public int ExpectedSelector { get; set; }
        public List<string> Handles { get; set; } = new List<string>();
    }
    public sealed class ProcessInfo
    { public int Key { get; set; } public string Name { get; set; } public int Steps { get; set; } public int Selector { get; set; } }
    public sealed class MarkAssignment
    { public string Handle { get; set; } public string Kind { get; set; } public string Mark { get; set; } }
    public sealed class FlowPlan
    {
        public string Engine { get; set; } = "PAG-AS-FLUXOS-1.1";
        public string Profile { get; set; }
        public string ModelPath { get; set; }
        public string Fingerprint { get; set; }
        public string Status { get; set; } = "PLANEJADO_SEM_EXECUTAR";
        public List<FlowJob> Jobs { get; set; } = new List<FlowJob>();
        public List<string> Blockers { get; set; } = new List<string>();
        public List<string> Notes { get; set; } = new List<string>();
    }
    public sealed class SheetRecord
    {
        public string File { get; set; }
        public string Kind { get; set; }
        public string Code { get; set; }
    }
    public sealed class DetailRecord
    {
        public string File { get; set; }
        public string Title { get; set; }
        public string Type { get; set; }
        public string Scale { get; set; }
        public string MarkSource { get; set; } = "native-position-list";
        public List<string> MainMarks { get; set; } = new List<string>();
        public List<string> SingleMarks { get; set; } = new List<string>();
    }
    public static partial class FlowPolicy
    {
        public static readonly string[] Profiles = { "PLATAFORMA_GUARDA_CORPO", "PLATAFORMA_PECAS", "TANQUE", "CHUTE", "ESTRUTURA" };
        public static readonly string[] Kinds = { "conjuntos", "ligacoes", "vigas", "chapas" };
        public static string Name(string p) => p == "PLATAFORMA_GUARDA_CORPO" ? "Plataforma e guarda-corpo (fluxo existente)"
            : p == "PLATAFORMA_PECAS" ? "Plataforma — chapas, vigas e conjuntos" : p == "TANQUE" ? "Tanque / equipamento" : p == "CHUTE" ? "Chute de transferência" : p == "ESTRUTURA" ? "Estrutura metálica" : p;
        public static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s ?? "")));
        public static List<string> ResolveScope(FlowSettings settings, IEnumerable<FlowPart> model)
        {
            if (!settings.WholeModel) return settings.Handles ?? new List<string>();
            return model.Where(p => p.Kind == "chapa" || p.Kind == "viga")
                .Select(p => p.Handle).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(h => h, StringComparer.OrdinalIgnoreCase).ToList();
        }
        public static void CheckDerivedPaths(string model, IEnumerable<string> drawings)
        {
            string expected = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(model), Path.GetFileNameWithoutExtension(model))) + Path.DirectorySeparatorChar;
            foreach (string drawing in drawings)
                if (!Path.GetFullPath(drawing).StartsWith(expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Derivado fora da pasta deste modelo: " + drawing + ". Reassociar a cópia antes de detalhar.");
        }
        public static FlowSettings Defaults(string profile)
        {
            if (!Profiles.Contains(profile, StringComparer.Ordinal)) throw new InvalidOperationException("Perfil desconhecido: " + profile);
            var s = new FlowSettings { Profile = profile, MaximumPlateSheets = profile == "TANQUE" ? 3 : 0,
                IncludeRailing = profile == "PLATAFORMA_GUARDA_CORPO" || profile == "PLATAFORMA_PECAS", IncludeStairs = profile == "PLATAFORMA_GUARDA_CORPO" || profile == "PLATAFORMA_PECAS" };
            var order = profile == "TANQUE" ? new[] { "conjuntos", "ligacoes", "chapas", "vigas" }
                : profile == "CHUTE" ? new[] { "conjuntos", "chapas", "ligacoes", "vigas" } : new[] { "conjuntos", "vigas", "ligacoes", "chapas" };
            foreach (string kind in order)
                s.SheetOrder.Add(new SheetGroup { Kind = kind, Prefix = kind == "conjuntos" ? "DF" : kind == "ligacoes" ? "DL" : kind == "vigas" ? "DV" : "DP",
                    ProcessKey = kind == "conjuntos" ? 27 : kind == "ligacoes" ? 0 : 52,
                    ExpectedSelector = kind == "conjuntos" || kind == "ligacoes" ? 13 : 15 });
            return s;
        }
        public static void Validate(FlowProject project, string model, string guid)
        {
            if (project.SchemaVersion != 1) throw new InvalidOperationException("Versão do arquivo de fluxo não suportada.");
            if (!string.Equals(Path.GetFullPath(project.ModelPath ?? ""), Path.GetFullPath(model), StringComparison.OrdinalIgnoreCase)
                || project.ModelGuid != guid) throw new InvalidOperationException("O arquivo de fluxo pertence a outro DWG. Cadastre o fluxo desta cópia.");
            var s = project.Active;
            if (s.Profile != project.ActiveProfile || !Profiles.Contains(s.Profile, StringComparer.Ordinal)) throw new InvalidOperationException("Perfil ativo inconsistente.");
            if(s.Profile=="PLATAFORMA_GUARDA_CORPO")return; // O fluxo existente não usa o escopo deste módulo.
            // 28/10/2026 (ensaio, item 2): com "Modelo completo" a lista guardada não decide nada (Plan usa as peças do modelo atual);
            // exigir a lista aqui fazia o Tanque com Modelo completo nunca gerar quando ela estava vazia ou velha.
            if (!s.WholeModel && (s.Handles == null || s.Handles.Count == 0)) throw new InvalidOperationException(LoteVazio);
            s.Handles ??= new List<string>();
            if (s.Handles.Any(h => string.IsNullOrEmpty(h) || !h.All(Uri.IsHexDigit)) || s.Handles.Distinct(StringComparer.OrdinalIgnoreCase).Count() != s.Handles.Count)
                throw new InvalidOperationException("Escopo contém handle inválido ou repetido.");
            if (!s.PreserveItem && s.Profile != "PLATAFORMA_GUARDA_CORPO") throw new InvalidOperationException("A numeração global não está habilitada nos fluxos híbridos. Preserve as marcas e resolva divergências antes de detalhar.");
            if (s.MaximumPlateSheets < 0) throw new InvalidOperationException("Limite de pranchas inválido.");
            if (s.SheetOrder.Count != Kinds.Length || s.SheetOrder.Select(g => g.Kind).Distinct().Count() != Kinds.Length || s.SheetOrder.Any(g => !Kinds.Contains(g.Kind)))
                throw new InvalidOperationException("A sequência deve conter cada grupo de desenho exatamente uma vez.");
            if (s.SheetOrder.Any(g => g.Start < 1 || string.IsNullOrWhiteSpace(g.Prefix) || !g.Prefix.All(c => char.IsLetterOrDigit(c) || c == '_'))
                || s.SheetOrder.Select(g => g.Prefix).Distinct(StringComparer.OrdinalIgnoreCase).Count() != s.SheetOrder.Count)
                throw new InvalidOperationException("Prefixos precisam ser distintos, sem espaços, com início maior que zero.");
        }
        public const string LoteVazio = "Nenhuma peça escolhida para o lote deste perfil. Use Avançado > Escolher peças, ou marque \"Modelo completo\" em Projeto > Perfil e opções. Nada foi gerado.";
        public const string ModeloSemPecas = "\"Modelo completo\", mas o DWG não tem chapas nem vigas do Advance Steel (nem chapas do Revit) para detalhar. Crie ou importe as peças e tente de novo.";
        /// <summary>28/10/2026 (ensaio, item 2): antes uma linha "Peça do escopo não encontrada: &lt;handle&gt;" por peça, sem dizer o que fazer.</summary>
        public static string LoteSumido(int faltam, int total) => faltam + " de " + total + " peça(s) do lote escolhido não existem mais no modelo (apagadas ou recriadas, por exemplo pelas Chapas do Revit). "
            + "Escolha as peças de novo em Avançado > Escolher peças, ou marque \"Modelo completo\" em Projeto > Perfil e opções.";
        public static bool Allowed(FlowSettings s, FlowPart p)
        {
            string role = p.Role ?? "";
            if (!s.IncludeRailing && (role.StartsWith("Railing", StringComparison.OrdinalIgnoreCase) || role.StartsWith("Handrail", StringComparison.OrdinalIgnoreCase))) return false;
            if (!s.IncludeStairs && (role.StartsWith("Stair", StringComparison.OrdinalIgnoreCase) || role.StartsWith("Tread", StringComparison.OrdinalIgnoreCase))) return false;
            return true;
        }
        public static bool ValidMark(string mark)
        {
            if(string.IsNullOrWhiteSpace(mark))return false;
            string value=mark.Trim();
            if(long.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out long number)&&number<=0)return false;
            return !new[]{"indefinido","undefined","unassigned","not defined","não definido","<undefined>","?","-"}.Contains(value,StringComparer.OrdinalIgnoreCase);
        }
        static bool EffectiveAllowed(FlowSettings settings,FlowPart part,Dictionary<string,FlowPart> lookup)
        {
            if(Allowed(settings,part))return true;
            // Chapas de base do guarda-corpo soldadas à viga são peças desse conjunto estrutural.
            // O vínculo nativo com a peça principal é obrigatório; não classificar só pelo nome.
            return settings.KeepConnectionPlates && part.Kind=="chapa" && !part.MainPart
                && (part.Role??"").StartsWith("Railing_Baseplate",StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrEmpty(part.MainHandle) && lookup.TryGetValue(part.MainHandle,out var head)
                && head.MainPart && Allowed(settings,head);
        }
        public static List<MarkAssignment> MissingMarkAssignments(FlowProject project,IEnumerable<FlowPart> model)
        {
            var all=model.ToList();var s=project.Active;
            // RMV1 supplies an explicit native fabrication scope for platform mark preparation.
            if(s.WholeModel)s.Handles=ResolveScope(s,all);
            Validate(project,project.ModelPath,project.ModelGuid);
            var lookup=all.ToDictionary(p=>p.Handle,StringComparer.OrdinalIgnoreCase);
            int sumidas=s.Handles.Count(h=>!lookup.ContainsKey(h));if(sumidas>0)throw new InvalidOperationException(LoteSumido(sumidas,s.Handles.Count));
            var eligible=all.Where(p=>s.Handles.Contains(p.Handle,StringComparer.OrdinalIgnoreCase)&&EffectiveAllowed(s,p,lookup)).ToList();
            var topologyIssues=AssemblyTopologyIssues(s,eligible);
            if(topologyIssues.Count>0)throw new InvalidOperationException(Summary(topologyIssues,PendenciasArquivo(project.ModelPath,project.ActiveProfile)));   // item 19: linguagem do usuário
            var assignments=new List<MarkAssignment>();
            Func<string> Allocator(IEnumerable<string> values)
            {
                var reserved=new HashSet<string>(values.Where(ValidMark),StringComparer.OrdinalIgnoreCase);long next=1;
                foreach(string mark in reserved)
                    if(int.TryParse(mark,NumberStyles.None,CultureInfo.InvariantCulture,out int n))next=Math.Max(next,(long)n+1);
                return ()=>{
                    while(next<=int.MaxValue&&reserved.Contains(next.ToString(CultureInfo.InvariantCulture)))next++;
                    if(next>int.MaxValue)throw new InvalidOperationException("Sequência de marcas esgotada. Defina uma série antes de completar as peças.");
                    string mark=(next++).ToString(CultureInfo.InvariantCulture);reserved.Add(mark);return mark;
                };
            }
            var nextItem=Allocator(all.Select(p=>p.Item));var nextAssembly=Allocator(all.Select(p=>p.Assembly));
            var assemblyMembers=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(s.Assemblies||s.ConnectionSheets)
                foreach(var head in eligible.Where(p=>p.MainPart).OrderBy(p=>p.Handle,StringComparer.OrdinalIgnoreCase))
                {
                    var members=all.Where(p=>p.Handle.Equals(head.Handle,StringComparison.OrdinalIgnoreCase)||string.Equals(p.MainHandle,head.Handle,StringComparison.OrdinalIgnoreCase)).ToList();
                    if(members.Any(p=>!eligible.Contains(p)))throw new InvalidOperationException("Conjunto "+head.Handle+": inclua todos os membros no escopo antes de completar marcas.");
                    foreach(var member in members)assemblyMembers.Add(member.Handle);
                    if(members.All(p=>ValidMark(p.Assembly)))continue;
                    if(members.Any(p=>ValidMark(p.Assembly)))throw new InvalidOperationException("Conjunto "+head.Handle+": marcas de montagem parcialmente definidas; conferir o vínculo antes de completar.");
                    string mark=nextAssembly();
                    foreach(var member in members)assignments.Add(new MarkAssignment{Handle=member.Handle,Kind="conjunto",Mark=mark});
                }
            var unassigned = eligible.Where(p => !ValidMark(p.Item) && (p.Kind == "chapa" && s.Plates || p.Kind == "viga" && s.Beams || assemblyMembers.Contains(p.Handle)))
                .OrderBy(p => p.Handle, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var part in unassigned)
                assignments.Add(new MarkAssignment { Handle = part.Handle, Kind = "item", Mark = nextItem() });
            return assignments;
        }
        /// <summary>Arquivo das pendências do plano (FlowStore.Output(modelo, perfil)\plano.json; mesma conta, o Core não vê o FlowStore).</summary>
        public static string PendenciasArquivo(string model,string profile)=>string.IsNullOrEmpty(model)||string.IsNullOrEmpty(profile)?null
            :Path.Combine(Path.GetDirectoryName(Path.GetFullPath(model))??"","Automacao_RMV1",Path.GetFileNameWithoutExtension(model),profile,"plano.json");
        public static string BlockerSummary(FlowPlan plan,int maximum=12)=>Summary(plan.Blockers,PendenciasArquivo(plan.ModelPath,plan.Profile),maximum);
        static readonly System.Text.RegularExpressions.Regex SemMarcaRx=new(@"^Peça \S+ sem marca válida para (\w+)\.$");
        /// <summary>28/10/2026 (ensaio de interface, item 19): o resumo mostrava "Componente kInShop [1006, 1040…]", "Peça 1006 sem marca válida
        /// para vigas" (handles internos), terminava em "Mais 256 pendências no arquivo plano.json" sem caminho e mandava usar Completar ITEM,
        /// que recusa enquanto falta a peça principal. Agora: as pendências do mesmo tipo viram UMA linha em linguagem do usuário (com nomes
        /// das peças), a ordem certa (primeiro a principal, depois Completar ITEM) e o caminho completo do arquivo com a lista inteira.</summary>
        public static string Summary(IEnumerable<string> blockers,string arquivo,int maximum=12)
        {
            var all=(blockers??Enumerable.Empty<string>()).ToList();
            int conjuntos=0,pecas=0;var nomes=new List<string>();var semMarca=new SortedDictionary<string,int>(StringComparer.Ordinal);var resto=new List<string>();
            foreach(string b in all)
            {
                var sp=SemPrincipalRx.Match(b);
                if(sp.Success){conjuntos++;pecas+=int.Parse(sp.Groups[1].Value,CultureInfo.InvariantCulture);nomes.AddRange(sp.Groups[2].Value.Split(new[]{"; "},StringSplitOptions.RemoveEmptyEntries));continue;}
                var sm=SemMarcaRx.Match(b);
                if(sm.Success){semMarca[sm.Groups[1].Value]=semMarca.TryGetValue(sm.Groups[1].Value,out int n)?n+1:1;continue;}
                resto.Add(b);
            }
            var lines=new List<string>();
            if(conjuntos>0)lines.Add(conjuntos+" conjunto(s) soldado(s) sem peça principal de montagem ("+pecas+" peça(s)"+(nomes.Count>0?"; ex.: "+string.Join(", ",nomes.Distinct(StringComparer.Ordinal).Take(3)):"")+"). Defina a peça principal no AS (Conjunto > Peça principal) ou desligue Conjuntos e Ligações em Projeto > Perfil e opções.");
            if(semMarca.Count>0)lines.Add(semMarca.Values.Sum()+" peça(s) sem marca (ITEM) válida ("+string.Join(", ",semMarca.Select(k=>k.Key+": "+k.Value))+").");
            int max=Math.Max(1,maximum);lines.AddRange(resto.Take(max));
            if(resto.Count>max)lines.Add("Mais "+(resto.Count-max)+" pendência(s) no arquivo "+(arquivo??"plano.json")+".");
            else if(conjuntos+semMarca.Count>0&&arquivo!=null)lines.Add("Lista completa das peças: "+arquivo+".");
            if(semMarca.Count>0)
                lines.Insert(0,(conjuntos>0?"Ordem certa: 1) defina a peça principal dos conjuntos (o Completar ITEM recusa conjunto sem principal); 2) depois: ":"")
                    +"Há peças sem ITEM/marca. Use Avançado > Completar ITEM (marca só as peças sem marca) ou marque “Criar só as marcas que faltam” em Projeto > Perfil e opções.");
            return string.Join("\n",lines);
        }
        public static FlowPlan Plan(FlowProject project, IEnumerable<FlowPart> model, string path, string guid, ISet<string> existingSheetKinds = null)
        {
            var all = model.ToList(); var s = project.Active;
            // 28/10/2026 (ensaio, item 2): Modelo completo = as peças do modelo ATUAL; num tanque só com chapas do Revit (PAGCH) o
            // escopo nativo é vazio e as chapas entram pelo grupo planificacao (ScopeWithDevelopments; com peças nativas = ResolveScope)
            if (s.WholeModel) s.Handles = ScopeWithDevelopments(s, all);
            Validate(project, path, guid);
            if (all.GroupBy(p => p.Handle, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() != 1)) throw new InvalidOperationException("Inventário contém instâncias repetidas.");
            var lookup = all.ToDictionary(p => p.Handle, StringComparer.OrdinalIgnoreCase);
            var parts = new List<FlowPart>(); var plan = new FlowPlan { Profile = s.Profile, ModelPath = path };
            if (s.WholeModel && s.Handles.Count == 0) plan.Blockers.Add(ModeloSemPecas);
            int sumidas = s.Handles.Count(h => !lookup.ContainsKey(h));
            if (sumidas > 0) plan.Blockers.Add(LoteSumido(sumidas, s.Handles.Count));
            foreach (string handle in s.Handles)
            { if (lookup.TryGetValue(handle, out var p) && EffectiveAllowed(s, p,lookup)) parts.Add(p); }
            plan.Blockers.AddRange(AssemblyTopologyIssues(s,parts));
            int retained=parts.Count(p=>!Allowed(s,p));
            if(retained>0)plan.Notes.Add(retained+" chapas de ligação mantidas por pertencerem aos conjuntos estruturais; guarda-corpos completos continuam sujeitos ao filtro.");
            foreach (var group in s.SheetOrder)
            {
                bool enabled = group.Kind == "chapas" ? s.Plates : group.Kind == "vigas" ? s.Beams : group.Kind == "conjuntos" ? s.Assemblies : s.ConnectionSheets;
                if (!enabled) continue;
                var selected = parts.Where(p => group.Kind == "chapas" ? p.Kind == "chapa" : group.Kind == "vigas" ? p.Kind == "viga" : p.MainPart).ToList();
                // 30/10/2026 (tanque): no perfil TANQUE cada chapa/viga solta é "conjunto" de uma peça só, e a prancha DF-01 repetia os desenhos
                // de DP-01 e DV-01 (e a lista saía duas vezes). Peça principal SEM outras peças presas, cuja própria prancha (chapas ou vigas)
                // já é gerada, não ganha prancha de conjunto: ela já está desenhada. Sem a prancha própria (Chapas/Vigas desligadas) a peça
                // isolada continua no conjunto, como antes (test-snapshot-safety.ps1).
                if (group.Kind == "conjuntos" && s.Profile == "TANQUE")
                {
                    bool Attached(FlowPart p) => all.Any(q => string.Equals(q.MainHandle, p.Handle, StringComparison.OrdinalIgnoreCase) && !string.Equals(q.Handle, p.Handle, StringComparison.OrdinalIgnoreCase));
                    bool DrawnAlone(FlowPart p) => !Attached(p) && ((p.Kind == "chapa" && s.Plates) || (p.Kind == "viga" && s.Beams));
                    int dup = selected.Count(DrawnAlone);
                    selected = selected.Where(p => !DrawnAlone(p)).ToList();
                    if (dup > 0) plan.Notes.Add("conjuntos: " + dup + " peça(s) sem outras peças presas já saem em chapas/vigas e não repetem na prancha de conjunto; " + (selected.Count == 0 ? "não há conjunto de montagem neste modelo." : selected.Count + " conjunto(s) de montagem."));
                }
                if (selected.Count == 0) { plan.Notes.Add(group.Kind + ": sem peças elegíveis neste escopo."); continue; }
                if (group.ProcessKey <= 0) plan.Blockers.Add(group.Kind + ": configure um processo de desenho específico. Nenhum processo do guarda-corpo será herdado.");
                int expected = group.Kind == "chapas" || group.Kind == "vigas" ? 15 : 13;
                if (group.ExpectedSelector != expected) plan.Blockers.Add(group.Kind + ": seletor incompatível; são exigidos processos de objetos selecionados.");
                foreach (var p in selected)
                {
                    if (!ValidMark(group.Kind == "chapas" || group.Kind == "vigas" ? p.Item : p.Assembly)) plan.Blockers.Add("Peça " + p.Handle + " sem marca válida para " + group.Kind + ".");
                    if (string.IsNullOrEmpty(p.Signature)) plan.Blockers.Add("Peça " + p.Handle + " sem assinatura geométrica.");
                    if (string.IsNullOrWhiteSpace(p.Material)||p.Material.Trim()=="-")plan.Blockers.Add("Peça "+p.Handle+" sem material definido para detalhamento.");
                }
                // O filtro de IDs controla a geometria pedida, mas títulos e listas nativos
                // podem contabilizar todas as instâncias da marca no DWG. Até existir uma
                // contagem de lote própria, não emitir uma marca parcialmente selecionada.
                bool singles = group.Kind == "chapas" || group.Kind == "vigas";
                var selectedHandles = new HashSet<string>(selected.Select(p => p.Handle), StringComparer.OrdinalIgnoreCase);
                foreach (var mark in selected.Select(p => singles ? p.Item : p.Assembly).Where(ValidMark).Distinct(StringComparer.Ordinal))
                {
                    int outside = all.Count(p => (singles ? p.Kind == (group.Kind == "chapas" ? "chapa" : "viga") && p.Item == mark : p.MainPart && p.Assembly == mark)
                        && !selectedHandles.Contains(p.Handle));
                    if (outside > 0) plan.Blockers.Add(group.Kind + ": marca " + mark + " possui " + outside + " instâncias fora do lote efetivo. Inclua todas as instâncias desta marca ou separe o lote em outro DWG; títulos e listas nativos podem usar a quantidade global.");
                }
                // O conjunto não pode incluir silenciosamente peças não autorizadas no lote.
                foreach (var head in selected.Where(p => group.Kind == "conjuntos" || group.Kind == "ligacoes"))
                    if (all.Any(p => p.MainHandle == head.Handle && (!s.Handles.Contains(p.Handle, StringComparer.OrdinalIgnoreCase) || !EffectiveAllowed(s, p,lookup))))
                        plan.Blockers.Add("Conjunto " + head.Assembly + ": há peças anexadas fora do escopo ou desligadas. Inclua o conjunto completo ou desligue seu detalhamento.");
                plan.Jobs.Add(new FlowJob { Kind = group.Kind, ProcessKey = group.ProcessKey, ExpectedSelector = group.ExpectedSelector,
                    Handles = selected.Select(p => p.Handle).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList() });
            }
            MergePartJobs(s, plan, lookup, existingSheetKinds);   // 31/10/2026: chapas e vigas numa folha só quando o projeto é pequeno (RMV1_FolhaUnica.cs)
            if (plan.Jobs.Count == 0) plan.Blockers.Add("Nenhum grupo de desenho habilitado contém peças elegíveis.");
            foreach (var g in parts.Where(p => ValidMark(p.Item)).GroupBy(p => p.Item, StringComparer.Ordinal))
                if (g.Select(p => p.Signature).Distinct().Count() > 1) plan.Blockers.Add("ITEM " + g.Key + ": assinaturas de peça divergentes; conferir identidade antes de desenhar.");
            plan.Blockers = plan.Blockers.Distinct().ToList();
            plan.Fingerprint = Hash(JsonSerializer.Serialize(s) + "|" + guid + "|" + string.Join("|", parts.OrderBy(p => p.Handle, StringComparer.Ordinal).Select(p => JsonSerializer.Serialize(p))));
            plan.Notes.Add("As ligações existentes aparecem nos conjuntos conforme o estilo do AS. Pranchas exclusivas de ligações exigem processo próprio.");
            plan.Notes.Add("Não cria nem dimensiona ligações; não usa o modelo demonstrativo RMV1LIG e não renumera ITEM.");
            return plan;
        }
        public static List<SheetRecord> AssignCodes(FlowSettings settings, IEnumerable<SheetRecord> existing, IEnumerable<SheetRecord> added)
        {
            var previous = existing.ToList();
            CheckSheetCodes(previous); // Rejeitar estado inválido antes de atribuir ou trocar códigos.
            var result = previous.Select(r => new SheetRecord { File = r.File, Kind = r.Kind, Code = r.Code }).ToList();
            foreach (var group in settings.SheetOrder)
            {
                long n = group.Start;
                string NextCode()
                {
                    if (n > int.MaxValue) throw new InvalidOperationException("Sequência de " + group.Kind + " esgotada. Reconcilie os códigos antes de incluir outra prancha.");
                    return group.Prefix + "-" + (n++).ToString("00", CultureInfo.InvariantCulture);
                }
                foreach (var sheet in result.Where(r => SheetBelongsToGroup(r.Kind, group.Kind)).OrderBy(r => r.File, StringComparer.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrEmpty(sheet.Code) || !sheet.Code.StartsWith(group.Prefix + "-", StringComparison.Ordinal)) sheet.Code = "";
                    else if (TryCodeNumber(sheet.Code, out int old)) n = Math.Max(n, (long)old + 1);
                }
                foreach (var sheet in result.Where(r => SheetBelongsToGroup(r.Kind, group.Kind) && string.IsNullOrEmpty(r.Code))) sheet.Code = NextCode();
                foreach (var sheet in added.Where(r => SheetBelongsToGroup(r.Kind, group.Kind)).OrderBy(r => r.File, StringComparer.OrdinalIgnoreCase))
                    if (!result.Any(r => string.Equals(r.File, sheet.File, StringComparison.OrdinalIgnoreCase)))
                        result.Add(new SheetRecord { File = sheet.File, Kind = sheet.Kind, Code = NextCode() });
            }
            if (result.GroupBy(r => r.Code, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() != 1)) throw new InvalidOperationException("Códigos de prancha duplicados: ajuste prefixos e sequência.");
            return settings.SheetOrder.SelectMany(g => result.Where(r => SheetBelongsToGroup(r.Kind, g.Kind))
                .OrderBy(r => int.TryParse(r.Code.Substring(g.Prefix.Length+1),out int number)?number:int.MaxValue)).ToList();
        }
        static bool TryCodeNumber(string code, out int number)
        {
            number = 0;
            int separator = code?.IndexOf('-') ?? -1;
            return separator > 0 && code.Take(separator).All(c => char.IsLetterOrDigit(c) || c == '_')
                && int.TryParse(code.Substring(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0;
        }
        public static void CheckSheetCodes(IEnumerable<SheetRecord> sheets)
        {
            foreach (var sheet in sheets)
                if (!string.IsNullOrEmpty(sheet.Code) && !TryCodeNumber(sheet.Code, out _))
                    throw new InvalidOperationException("Código de prancha inválido: " + sheet.Code + ". Use prefixo e número inteiro positivo; reconcilie o estado antes de detalhar.");
        }
        public static string JobFingerprint(FlowJob job) => Hash(JsonSerializer.Serialize(job));
        public static void CheckProcesses(FlowPlan plan,IEnumerable<ProcessInfo> processes)
        {
            foreach(var job in plan.Jobs)
            {
                var matches=processes.Where(x=>x.Key==job.ProcessKey).ToList();
                if(matches.Count!=1||matches[0].Steps!=1||matches[0].Selector!=job.ExpectedSelector)
                    throw new InvalidOperationException("Processo "+job.ProcessKey+" de "+job.Kind+" não respeita o filtro selecionado esperado. Nenhum desenho solicitado.");
            }
        }
        public static void CheckSheetLimit(FlowSettings settings,IEnumerable<SheetRecord> sheets)
        {
            if(settings.MaximumPlateSheets>0&&sheets.Count(s=>s.Kind=="chapas"||s.Kind==PartsKind)>settings.MaximumPlateSheets)
                throw new InvalidOperationException("As chapas excederam o limite de "+settings.MaximumPlateSheets+" pranchas. Ajustar processo/escala antes de liberar.");
        }
        public static List<string> RunCompletionIssues(FlowSettings settings, FlowPlan plan, string status, IEnumerable<SheetRecord> sheets)
        {
            var records = sheets.ToList();
            var active = records.Where(s => plan.Jobs.Any(j => j.Kind == s.Kind)).ToList();
            var issues = new List<string>();
            if (status != "CONCLUIDO_REQUER_CONFERENCIA")
                issues.Add("Execução não concluída (" + (string.IsNullOrWhiteSpace(status) ? "sem estado" : status) + "). Conferir e recuperar a execução antes de liberar as pranchas.");
            try { CheckSheetLimit(settings, active); } catch (InvalidOperationException error) { issues.Add(error.Message); }
            try { CheckSheetCodes(records); } catch (InvalidOperationException error) { issues.Add(error.Message); }
            if (active.Any(s => string.IsNullOrEmpty(s.Code))) issues.Add("Há prancha ativa sem código atribuído.");
            return issues;
        }
        public static List<string> CoverageIssues(FlowPlan plan,IEnumerable<FlowPart> parts,IEnumerable<SheetRecord> sheets,IEnumerable<DetailRecord> details)
        {
            var lookup=parts.ToDictionary(p=>p.Handle,StringComparer.OrdinalIgnoreCase);
            var issues=new List<string>();
            foreach(var job in plan.Jobs)
            {
                bool singles=IsPartSheetKind(job.Kind);
                var expected=new HashSet<string>(job.Handles.Select(h=>singles?lookup[h].Item:lookup[h].Assembly),StringComparer.Ordinal);
                var files=new HashSet<string>(sheets.Where(s=>s.Kind==job.Kind).Select(s=>s.File),StringComparer.OrdinalIgnoreCase);
                var occurrences=details.Where(d=>files.Contains(d.File)).SelectMany(d=>(singles?d.SingleMarks:d.MainMarks).Distinct(StringComparer.Ordinal)).ToList();
                var actual=new HashSet<string>(occurrences,StringComparer.Ordinal);
                foreach(var mark in expected.Except(actual).OrderBy(x=>x,StringComparer.Ordinal))issues.Add(job.Kind+": marca "+mark+" sem detalhe nativo nas pranchas deste grupo.");
                foreach(var mark in actual.Except(expected).OrderBy(x=>x,StringComparer.Ordinal))issues.Add(job.Kind+": detalhe nativo de marca fora do lote: "+mark+".");
                foreach(var duplicate in occurrences.GroupBy(x=>x,StringComparer.Ordinal).Where(g=>g.Count()>1))issues.Add(job.Kind+": marca "+duplicate.Key+" repetida em "+duplicate.Count()+" detalhes nativos.");
            }
            return issues;
        }
    }
}
