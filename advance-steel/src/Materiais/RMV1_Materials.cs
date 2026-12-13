// Native-inventory -> BOM adapter. Pure rules: no CAD commands, NC, numbering, SQL, geometry edits or invented part names.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RMV1.Materials
{
    public sealed class MaterialInstance
    {
        public string Handle { get; set; } = "";
        public string Item { get; set; } = "";
        public string AssemblyMark { get; set; } = "";
        public string MainHandle { get; set; } = "";
        public string Kind { get; set; } = ""; // chapa, viga, parafuso, chumbador or fixador.
        public int PhysicalQuantity { get; set; } = 1; // Native count represented by a fastener-pattern handle; metal parts always 1.
        public List<string> ConnectedMainHandles { get; set; } = new();
        public bool MainPart { get; set; }
        public string NativeName { get; set; } = "";
        public string NativeProfile { get; set; } = "";
        public string Material { get; set; }
        public string Signature { get; set; } = "";
        public double? LengthMm { get; set; }
        public double? WidthMm { get; set; }
        public double? ThicknessMm { get; set; }
        public double? UnitMassKg { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public string MassSource { get; set; }   // "planificacao": massa = área líquida do NC x espessura x densidade (chapas sem massa nativa)
        /// <summary>04/11/2026: quando a massa nativa não passa na conferência, os valores brutos do AS (peso exato, rápido, volume x densidade), para a mensagem.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public string MassCheck { get; set; }
        /// <summary>30/10/2026: viga curva (BentBeam/PolyBeam do AS); a lista (coluna NOTAS) diz CURVADO, como a da plataforma.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool Curved { get; set; }
    }
    public sealed class NativeDetailMarkSet
    {
        public string DetailHandle { get; set; } = "";
        public List<string> MainMarks { get; set; } = new();
        public List<string> SingleMarks { get; set; } = new();
    }
    public sealed class PaperBox
    {
        public double X0 { get; set; }
        public double Y0 { get; set; }
        public double X1 { get; set; }
        public double Y1 { get; set; }
        public string Source { get; set; } = "";
        public string Layer { get; set; } = "";
        public bool Valid => double.IsFinite(X0) && double.IsFinite(Y0) && double.IsFinite(X1) && double.IsFinite(Y1) && X1 > X0 && Y1 > Y0 && Math.Abs(X0) < 1E15 && Math.Abs(Y0) < 1E15 && Math.Abs(X1) < 1E15 && Math.Abs(Y1) < 1E15;
        public bool Intersects(PaperBox other, double gap = 0) => X0 < other.X1 + gap && X1 > other.X0 - gap && Y0 < other.Y1 + gap && Y1 > other.Y0 - gap;
    }
    public sealed class MaterialSheet
    {
        public string File { get; set; } = "";
        public string Code { get; set; } = "";
        public string Kind { get; set; } = ""; // conjuntos, ligacoes, chapas or vigas
        public List<NativeDetailMarkSet> Details { get; set; } = new();
        public bool LayoutMeasured { get; set; }
        public string MeasurementFingerprint { get; set; } = "";
        public string FileSha256 { get; set; } = "";
        public PaperBox ReservedArea { get; set; }
        public List<PaperBox> Occupied { get; set; } = new();
    }
    public sealed class CoverageNeed
    {
        public string Handle { get; set; } = "";
        public string GroupKind { get; set; } = "";
    }
    public sealed class MaterialsRequest
    {
        public string Profile { get; set; } = "";
        public string ModelPath { get; set; } = "";
        public string ModelFingerprint { get; set; } = "";
        public string ModelSha256 { get; set; } = "";
        public List<MaterialInstance> Inventory { get; set; } = new();
        public List<string> AuthorizedHandles { get; set; } = new();
        public List<CoverageNeed> RequiredCoverage { get; set; } = new();
        /// <summary>Peças só da lista global (sem BOM em prancha nativa nem cobertura exigida): chapas de caldeiraria das folhas FP.</summary>
        public List<string> GlobalOnlyHandles { get; set; } = new();
        /// <summary>Só lista global, sem pranchas nativas (modelo só com chapas das folhas FP): sem BOM em prancha e sem cobertura nativa.</summary>
        public bool GlobalOnly { get; set; }
        public List<MaterialSheet> Sheets { get; set; } = new();
        public bool RequireMass { get; set; } = true;
        public double CollisionGapMm { get; set; } = 3;
        public bool PlanDedicatedListsWhenBlocked { get; set; } = true;
        public bool FastenerInventoryVerified { get; set; }
        public bool WeldInventoryVerified { get; set; }
        public string ConnectionInventoryFingerprint { get; set; } = "";
        public List<string> UnmappedConnectionHandles { get; set; } = new();
        /// <summary>30/10/2026 (tanque): o carimbo saía só com os campos que o AS preenche (DES., PROJ., CLIENTE, LOCAL, N° BIM Engineering Suite e a linha de
        /// REVISÕES em branco) e a lista nativa do AS ficava por baixo da tabela do plugin. Agora o mesmo spec de tabelas da plataforma
        /// (montar_tabelas.py) leva: atributos do carimbo (tag do bloco -> valor), a linha de revisão e as camadas nativas a apagar.
        /// Vazio = como antes.</summary>
        public Dictionary<string, string> StampAttributes { get; set; } = new();
        public List<RevisionCell> RevisionCells { get; set; } = new();
        public List<string> EraseLayers { get; set; } = new();
    }
    /// <summary>Célula da linha de revisão do carimbo BIM Engineering Suite: texto entre xa e xb (mm, papel), "e" = à esquerda, "c" = centralizado.</summary>
    public sealed class RevisionCell
    {
        public string Text { get; set; } = "";
        public double Xa { get; set; }
        public double Xb { get; set; }
        public string Align { get; set; } = "c";
        public double Y { get; set; }
    }
    public sealed class MaterialRow
    {
        public bool Conflict { get; set; }
        public string Item { get; set; } = "";
        public int Quantity { get; set; }
        public string NativeName { get; set; } = "";
        public string NativeProfile { get; set; } = "";
        public string Material { get; set; }
        public string Kind { get; set; } = "";
        public double? LengthMm { get; set; }
        public double? WidthMm { get; set; }
        public double? ThicknessMm { get; set; }
        public double? UnitMassKg { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public string MassSource { get; set; }   // "planificacao": massa = área líquida do NC x espessura x densidade (chapas sem massa nativa)
        public double? TotalMassKg { get; set; }
        public List<string> Handles { get; set; } = new();
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool Curved { get; set; }
    }
    public sealed class MaterialSheetResult
    {
        public string File { get; set; } = "";
        public string Code { get; set; } = "";
        public string Kind { get; set; } = "";
        public string FileSha256 { get; set; } = "";
        public string MeasurementFingerprint { get; set; } = "";
        public string SourceFileSha256 { get; set; } = "";
        public List<MaterialRow> Rows { get; set; } = new();
        public PaperBox TableBounds { get; set; }
        public bool ReadyForDrawing { get; set; }
    }
    public sealed class MaterialCoverage
    {
        public string Handle { get; set; } = "";
        public string GroupKind { get; set; } = "";
        public List<string> Sheets { get; set; } = new();
        public bool Covered => Sheets.Count > 0;
    }
    public sealed class MaterialPackage
    {
        public string Engine { get; set; } = "RMV1-MATERIAIS-1.0";
        public string ModelPath { get; set; } = "";
        public string Profile { get; set; } = "";
        public string ModelFingerprint { get; set; } = "";
        public string ModelSha256 { get; set; } = "";
        public string NativeInventoryHash { get; set; } = "";
        public string ConnectionInventoryHash { get; set; } = "";
        public string SheetSetHash { get; set; } = "";
        public string ProofHash { get; set; } = "";
        public bool ReadbackVerified { get; set; }
        public string ReadbackProofHash { get; set; } = "";
        public string QuantityBasis { get; set; } = "HANDLES_UNICOS_COM_QUANTIDADE_NATIVA_DE_FIXADORES";
        public bool NativeAssociativeBom { get; set; } = false;
        public bool RequiresRegenerationAfterModelChange { get; set; } = true;
        public List<MaterialSheetResult> Sheets { get; set; } = new();
        public List<MaterialRow> GlobalRows { get; set; } = new();
        public List<MaterialCoverage> Coverage { get; set; } = new();
        public List<DedicatedListPlan> DedicatedListPlans { get; set; } = new();
        public List<string> Errors { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
        public List<string> EmissionPending { get; set; } = new();
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool GlobalOnly { get; set; }
        public bool CanDraw => Errors.Count == 0 && (GlobalOnly ? Sheets.Count == 0 && GlobalRows.Count > 0 : Sheets.Count > 0 && Sheets.All(x => x.ReadyForDrawing));
        public bool ReadyForEmission => CanDraw && ReadbackVerified && EmissionPending.Count == 0;
        public string LegacyTableSpecJson { get; set; } = "[]";
    }
    public sealed class DedicatedListPlan
    {
        public string ProposedCode { get; set; } = "";
        public string SourceSheetCode { get; set; } = "";
        public string SourceSheetFile { get; set; } = "";
        public string Status { get; set; } = "REQUER_CRIAR_E_MEDIR_FOLHA_BM";
        public List<MaterialRow> Rows { get; set; } = new();
        public string Reason { get; set; } = "";
    }
    public sealed class MaterialTableReadback
    {
        public string File { get; set; } = "";
        public string FileSha256 { get; set; } = "";
        public string Layer { get; set; } = "";
        public int ManagedTableCount { get; set; }
        public PaperBox Bounds { get; set; }
        public List<List<string>> Cells { get; set; } = new();
    }
    public sealed class MaterialsReadbackResult
    {
        public bool Verified => Errors.Count == 0;
        public List<string> Errors { get; set; } = new();
        public string ReadbackHash { get; set; } = "";
    }
    public static class MaterialsAdapter
    {
        public const string DrawingLayer = "RMV1-LISTA";
        static readonly StringComparer HandleComparer = StringComparer.OrdinalIgnoreCase;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly string[] SheetKinds = { "conjuntos", "ligacoes", "chapas", "vigas", "pecas" };
        static bool MarkValid(string mark) => !string.IsNullOrWhiteSpace(mark) && !new[] { "?", "-", "indefinido", "undefined" }.Contains(mark.Trim(), StringComparer.OrdinalIgnoreCase) && !mark.TrimStart().StartsWith("-", StringComparison.Ordinal);
        static bool DimValid(double? value) => !value.HasValue || (double.IsFinite(value.Value) && value.Value > 0);
        static bool Fastener(string kind) => kind == "parafuso" || kind == "chumbador" || kind == "fixador";
        static string N(double? value) => value.HasValue ? value.Value.ToString("0.###", Inv) : "";

        public static MaterialPackage Build(MaterialsRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            var package = new MaterialPackage { GlobalOnly = request.GlobalOnly, Profile = request.Profile, ModelPath = request.ModelPath, ModelFingerprint = request.ModelFingerprint, ModelSha256 = request.ModelSha256 };
            if (string.IsNullOrWhiteSpace(request.Profile)) package.Errors.Add("PERFIL: informe o fluxo que originou a lista.");
            if (string.IsNullOrWhiteSpace(request.ModelPath) || string.IsNullOrWhiteSpace(request.ModelFingerprint) || string.IsNullOrWhiteSpace(request.ModelSha256)) package.Errors.Add("ORIGEM: informe caminho, fingerprint e SHA256 do modelo nativo salvo.");
            if (!double.IsFinite(request.CollisionGapMm) || request.CollisionGapMm < 0) package.Errors.Add("LAYOUT: afastamento inválido.");
            var inventory = request.Inventory ?? new();
            var authorized = new HashSet<string>(request.AuthorizedHandles ?? new(), HandleComparer);
            if (authorized.Count == 0 && !request.GlobalOnly) package.Errors.Add("ESCOPO: informe handles autorizados; nenhum fallback para o modelo inteiro.");
            var duplicates = inventory.GroupBy(x => x.Handle ?? "", HandleComparer).Where(g => string.IsNullOrWhiteSpace(g.Key) || g.Count() != 1).ToList();
            foreach (var g in duplicates) package.Errors.Add("HANDLE_DUPLICADO_OU_VAZIO: " + g.Key);
            if (duplicates.Count > 0) return package;
            var all = inventory.ToDictionary(x => x.Handle, HandleComparer);
            foreach (string handle in authorized.Where(h => !all.ContainsKey(h))) package.Errors.Add("ESCOPO: handle não existe no inventário: " + handle);
            var scoped = inventory.Where(x => authorized.Contains(x.Handle)).ToList();
            var globalOnly = new List<MaterialInstance>();
            foreach (string handle in (request.GlobalOnlyHandles ?? new()).Distinct(HandleComparer))
                if (!all.TryGetValue(handle, out var extra)) package.Errors.Add("LISTA_GLOBAL: handle não existe no inventário: " + handle);
                else globalOnly.Add(extra);
            // Sem peças só-globais o hash é o mesmo de antes (projetos sem chapas de caldeiraria não mudam).
            package.NativeInventoryHash = Hash(JsonSerializer.Serialize(scoped.Concat(globalOnly.Where(x => !authorized.Contains(x.Handle))).OrderBy(x => x.Handle, HandleComparer).ToArray()));
            package.ConnectionInventoryHash = Hash(JsonSerializer.Serialize(new { request.FastenerInventoryVerified, request.WeldInventoryVerified, request.ConnectionInventoryFingerprint, Unmapped = (request.UnmappedConnectionHandles ?? new()).OrderBy(x => x, HandleComparer).ToArray() }));
            package.SheetSetHash = ComputeSheetSetHash(request.Sheets ?? new());
            if ((request.Sheets ?? new()).Any(x => x.Kind == "conjuntos" || x.Kind == "ligacoes"))
            {
                if (!request.FastenerInventoryVerified || string.IsNullOrWhiteSpace(request.ConnectionInventoryFingerprint)) package.EmissionPending.Add("FIXADORES: inventário nativo de parafusos/chumbadores dos conjuntos ainda não conferido.");
                if (!request.WeldInventoryVerified || string.IsNullOrWhiteSpace(request.ConnectionInventoryFingerprint)) package.EmissionPending.Add("SOLDAS: inventário/ligação dos objetos nativos de solda ainda não conferido; não declarar os conjuntos completos.");
                foreach (string h in request.UnmappedConnectionHandles ?? new()) package.EmissionPending.Add("LIGACAO_NAO_MAPEADA: objeto nativo " + h + " ainda não incluído/conferido no escopo do conjunto.");
            }
            if (request.GlobalOnly && ((request.Sheets ?? new()).Count > 0 || (request.GlobalOnlyHandles ?? new()).Count == 0)) package.Errors.Add("LISTA_GLOBAL: o modo só-global exige nenhuma prancha nativa e ao menos uma peça.");
            if (!request.GlobalOnly && (request.RequiredCoverage == null || request.RequiredCoverage.Count == 0)) package.Errors.Add("COBERTURA: informe os handles/grupos exigidos pelo plano de desenho; a lista não pode se autodeclarar completa.");
            var coverage = new Dictionary<(string, string), MaterialCoverage>();
            var selectedUnion = new Dictionary<string, MaterialInstance>(HandleComparer);
            var sheetKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var selections = new List<(MaterialSheet source, MaterialSheetResult result, List<MaterialInstance> parts)>();
            foreach (var sheet in request.Sheets ?? new())
            {
                int errorsBefore = package.Errors.Count;
                var result = new MaterialSheetResult { File = sheet.File, Code = sheet.Code, Kind = sheet.Kind, FileSha256 = sheet.FileSha256, SourceFileSha256 = sheet.FileSha256, MeasurementFingerprint = sheet.MeasurementFingerprint };
                package.Sheets.Add(result);
                if (string.IsNullOrWhiteSpace(sheet.File) || !sheetKeys.Add(sheet.File)) package.Errors.Add("PRANCHA_DUPLICADA_OU_VAZIA: " + sheet.File);
                if (!SheetKinds.Contains(sheet.Kind)) package.Errors.Add("TIPO_DE_PRANCHA: " + sheet.Kind);
                if (sheet.Details == null || sheet.Details.Count == 0) package.Errors.Add(sheet.Code + ": sem registros nativos de detalhe; não inferir pela legenda ou nome do arquivo.");
                var mainMarks = new HashSet<string>((sheet.Details ?? new()).SelectMany(x => x.MainMarks ?? new()), StringComparer.Ordinal);
                var singleMarks = new HashSet<string>((sheet.Details ?? new()).SelectMany(x => x.SingleMarks ?? new()), StringComparer.Ordinal);
                foreach (string mark in mainMarks.Concat(singleMarks).Where(x => !MarkValid(x))) package.Errors.Add(sheet.Code + ": marca nativa inválida: " + mark);
                var selected = new Dictionary<string, MaterialInstance>(HandleComparer);
                if (sheet.Kind == "conjuntos" || sheet.Kind == "ligacoes")
                {
                    if (mainMarks.Count == 0) package.Errors.Add(sheet.Code + ": conjunto sem marcas principais nativas.");
                    foreach (string mark in mainMarks)
                    {
                        var mains = scoped.Where(x => x.MainPart && x.AssemblyMark == mark).ToList();
                        if (mains.Count == 0) package.Errors.Add(sheet.Code + ": conjunto não localizado no escopo: " + mark);
                        foreach (var main in mains)
                        {
                            selected[main.Handle] = main;
                            foreach (var child in inventory.Where(x => HandleComparer.Equals(x.MainHandle, main.Handle) || (Fastener(x.Kind) && (x.ConnectedMainHandles ?? new()).Contains(main.Handle, HandleComparer))))
                            {
                                if (!authorized.Contains(child.Handle)) package.Errors.Add(sheet.Code + ": conjunto incompleto; componente fora do escopo: " + child.Handle);
                                else selected[child.Handle] = child;
                            }
                        }
                    }
                }
                else
                {
                    if (singleMarks.Count == 0) package.Errors.Add(sheet.Code + ": folha de peças sem marcas individuais nativas.");
                    // 31/10/2026: a folha "pecas" (chapas e vigas juntas) aceita as duas famílias
                    var kinds = sheet.Kind == "pecas" ? new[] { "chapa", "viga" } : new[] { sheet.Kind == "chapas" ? "chapa" : "viga" };
                    foreach (string mark in singleMarks)
                    {
                        var parts = scoped.Where(x => x.Item == mark && kinds.Contains(x.Kind)).ToList();
                        if (parts.Count == 0) package.Errors.Add(sheet.Code + ": ITEM não localizado no tipo/escopo: " + mark);
                        foreach (var part in parts) selected[part.Handle] = part;
                    }
                }
                if (selected.Count == 0) package.Errors.Add(sheet.Code + ": BOM vazia; emissão bloqueada.");
                foreach (var part in selected.Values)
                {
                    selectedUnion[part.Handle] = part;
                    string keyHandle = part.Handle.ToUpperInvariant();
                    var key = (keyHandle, sheet.Kind);
                    if (!coverage.TryGetValue(key, out var hit)) coverage[key] = hit = new MaterialCoverage { Handle = part.Handle, GroupKind = sheet.Kind };
                    if (!hit.Sheets.Contains(sheet.Code)) hit.Sheets.Add(sheet.Code);
                }
                result.Rows = Rows(selected.Values.ToList(), request, package, sheet.Code);
                int layoutErrorStart = package.Errors.Count;
                PlanTable(sheet, result, request, package);
                if (package.Errors.Count > layoutErrorStart && request.PlanDedicatedListsWhenBlocked)
                {
                    // A route, not an invented drawing: the host creates an approved BM prototype, measures it,
                    // and rebuilds the package with actual file/hash/occupied bounds before emission.
                    const int rowsPerA1List = 100;
                    for (int offset = 0; offset < result.Rows.Count; offset += rowsPerA1List)
                        package.DedicatedListPlans.Add(new DedicatedListPlan { ProposedCode = "BM-" + (package.DedicatedListPlans.Count + 1).ToString("D3", Inv), SourceSheetCode = sheet.Code, SourceSheetFile = sheet.File, Rows = result.Rows.Skip(offset).Take(rowsPerA1List).ToList(), Reason = string.Join(" ", package.Errors.Skip(layoutErrorStart)) });
                }
                result.ReadyForDrawing = errorsBefore == package.Errors.Count;
                selections.Add((sheet, result, selected.Values.ToList()));
            }
            foreach (var need in request.RequiredCoverage ?? new())
            {
                var key = ((need.Handle ?? "").ToUpperInvariant(), need.GroupKind ?? "");
                if (!coverage.TryGetValue(key, out var hit)) coverage[key] = hit = new MaterialCoverage { Handle = need.Handle, GroupKind = need.GroupKind };
                if (!hit.Covered) package.Errors.Add("COBERTURA: " + need.Handle + " não aparece na BOM de " + need.GroupKind + ".");
            }
            package.Coverage = coverage.Values.OrderBy(x => x.Handle, HandleComparer).ThenBy(x => x.GroupKind).ToList();
            // A physical handle appearing in a part drawing AND its assembly is counted only once in the external list.
            foreach (var part in globalOnly) selectedUnion[part.Handle] = part;   // chapas FP: na lista global, sem prancha nativa
            package.GlobalRows = Rows(selectedUnion.Values.ToList(), request, package, "LISTA_EXTERNA");
            if (package.Sheets.Count == 0 && !request.GlobalOnly) package.Errors.Add("PRANCHAS: nenhuma folha recebida.");
            if (package.Errors.Count == 0) package.LegacyTableSpecJson = JsonSerializer.Serialize(selections.Select(x => LegacySheet(x.source, x.result, request)).ToArray(), new JsonSerializerOptions { WriteIndented = true });
            else foreach (var sheet in package.Sheets) sheet.ReadyForDrawing = false;
            package.Errors = package.Errors.Distinct(StringComparer.Ordinal).ToList();
            package.Warnings = package.Warnings.Distinct(StringComparer.Ordinal).ToList();
            package.EmissionPending = package.EmissionPending.Distinct(StringComparer.Ordinal).ToList();
            package.ProofHash = ComputeProofHash(package);
            return package;
        }

        static List<MaterialRow> Rows(List<MaterialInstance> parts, MaterialsRequest request, MaterialPackage package, string context)
        {
            var rows = new List<MaterialRow>();
            foreach (var group in parts.GroupBy(x => x.Item ?? "", StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var first = group.First();
                if (!MarkValid(group.Key)) package.Errors.Add(context + ": ITEM inválido em " + first.Handle);
                if (string.IsNullOrWhiteSpace(first.Signature)) package.Errors.Add(context + ": assinatura geométrica ausente em ITEM " + group.Key);
                string Identity(MaterialInstance p) => string.Join("|", p.Signature, p.Kind, p.NativeProfile, p.Material, N(p.Kind == "chapa" && p.LengthMm.HasValue && p.WidthMm.HasValue ? Math.Max(p.LengthMm.Value, p.WidthMm.Value) : p.LengthMm), N(p.Kind == "chapa" && p.LengthMm.HasValue && p.WidthMm.HasValue ? Math.Min(p.LengthMm.Value, p.WidthMm.Value) : p.WidthMm), N(p.ThicknessMm), N(p.UnitMassKg));
                bool conflict=group.Select(Identity).Distinct(StringComparer.Ordinal).Count()!=1;
                if (conflict) package.Errors.Add(context + ": ITEM_CONFLITANTE " + group.Key + "; geometria/material/perfil/peso divergem entre instâncias.");
                if (group.Select(x => x.NativeName ?? "").Distinct(StringComparer.Ordinal).Count() != 1) package.Errors.Add(context + ": nomes nativos diferentes para ITEM " + group.Key + ". Não escolher nome arbitrariamente.");
                foreach (var part in group)
                {
                    if (part.Kind != "chapa" && part.Kind != "viga" && !Fastener(part.Kind)) package.Errors.Add(context + ": objeto não metálico ou tipo não suportado: " + part.Handle);
                    if (part.PhysicalQuantity <= 0 || (!Fastener(part.Kind) && part.PhysicalQuantity != 1)) package.Errors.Add(context + ": quantidade física nativa inválida no handle " + part.Handle);
                    if (string.IsNullOrWhiteSpace(part.Material)) package.Errors.Add(context + ": material nativo ausente em ITEM " + group.Key);
                    if (!DimValid(part.LengthMm) || !DimValid(part.WidthMm) || !DimValid(part.ThicknessMm)) package.Errors.Add(context + ": dimensão inválida em ITEM " + group.Key);
                    bool validMass = part.UnitMassKg.HasValue && double.IsFinite(part.UnitMassKg.Value) && part.UnitMassKg.Value > 0;
                    if (!validMass)
                    {
                        string message = context + ": massa nativa não disponível em ITEM " + group.Key + (string.IsNullOrWhiteSpace(part.MassCheck) ? "" : " (" + part.MassCheck + ")") + "; não será substituída por zero.";
                        package.EmissionPending.Add(message);
                        if (request.RequireMass) package.Errors.Add(message); else package.Warnings.Add(message);
                    }
                    if (string.IsNullOrWhiteSpace(part.NativeName)) package.Warnings.Add(context + ": nome da peça não informado no modelo para ITEM " + group.Key + "; coluna Nome ficará vazia.");
                    if (part.Kind == "viga" && string.IsNullOrWhiteSpace(part.NativeProfile)) package.Errors.Add(context + ": perfil nativo ausente em ITEM " + group.Key);
                    if (Fastener(part.Kind) && string.IsNullOrWhiteSpace(part.NativeProfile)) package.Errors.Add(context + ": descrição/especificação nativa do fixador ausente em ITEM " + group.Key);
                    if (part.Kind == "viga" && !part.LengthMm.HasValue) package.Errors.Add(context + ": comprimento nativo ausente em ITEM " + group.Key);
                    if (part.Kind == "chapa" && (!part.ThicknessMm.HasValue || !part.WidthMm.HasValue || !part.LengthMm.HasValue)) package.Errors.Add(context + ": dimensões nativas incompletas da chapa ITEM " + group.Key);
                }
                bool massComplete = !conflict && group.All(p => p.UnitMassKg.HasValue && double.IsFinite(p.UnitMassKg.Value) && p.UnitMassKg.Value > 0);
                rows.Add(new MaterialRow { Item = group.Key, Quantity = group.Sum(p => p.PhysicalQuantity), NativeName = first.NativeName ?? "", NativeProfile = first.NativeProfile ?? "", Material = string.IsNullOrWhiteSpace(first.Material) ? null : first.Material, Kind = first.Kind, LengthMm = first.Kind == "chapa" && first.LengthMm.HasValue && first.WidthMm.HasValue ? Math.Max(first.LengthMm.Value, first.WidthMm.Value) : first.LengthMm, WidthMm = first.Kind == "chapa" && first.LengthMm.HasValue && first.WidthMm.HasValue ? Math.Min(first.LengthMm.Value, first.WidthMm.Value) : first.WidthMm, ThicknessMm = first.ThicknessMm, UnitMassKg = massComplete ? first.UnitMassKg : null, MassSource = massComplete ? first.MassSource : null, TotalMassKg = massComplete ? group.Sum(p => p.UnitMassKg.Value * p.PhysicalQuantity) : null, Handles = group.Select(p => p.Handle).OrderBy(h => h, HandleComparer).ToList(), Curved = group.Any(p => p.Curved) });
            }
            foreach(var row in rows)row.Conflict=parts.Where(p=>p.Item==row.Item).Select(p=>N(p.UnitMassKg)+"|"+p.Material+"|"+p.Signature).Distinct(StringComparer.Ordinal).Count()>1
                ||package.Errors.Any(error=>error.Contains("ITEM_CONFLITANTE "+row.Item+";",StringComparison.Ordinal));
            return rows;
        }
        static void PlanTable(MaterialSheet sheet, MaterialSheetResult result, MaterialsRequest request, MaterialPackage package)
        {
            if (!sheet.LayoutMeasured || string.IsNullOrWhiteSpace(sheet.MeasurementFingerprint) || string.IsNullOrWhiteSpace(sheet.FileSha256)) package.Errors.Add(sheet.Code + ": layout não medido/certificado no DWG atual.");
            if (sheet.ReservedArea == null || !sheet.ReservedArea.Valid) { package.Errors.Add(sheet.Code + ": informe área reservada válida para BOM; não haverá posicionamento presumido."); return; }
            var area = sheet.ReservedArea;
            // Exactly the dimensions used by the inherited Desenhista.Tabela renderer.
            double height = 7 + 9 + result.Rows.Count * 4.5 + 5.5;
            result.TableBounds = new PaperBox { X0 = area.X0, X1 = area.X1, Y1 = area.Y1, Y0 = area.Y1 - height, Source = "BOM " + sheet.Code, Layer = DrawingLayer };
            if (result.TableBounds.Y0 < area.Y0) package.Errors.Add(sheet.Code + ": a BOM ultrapassa a área reservada; redistribuir detalhes ou adicionar folha de lista.");
            if (area.X1 - area.X0 < 218) package.Errors.Add(sheet.Code + ": a tabela padrão precisa de pelo menos 218 mm de largura.");
            foreach (var occupied in sheet.Occupied ?? new())
            {
                if (occupied.Layer == DrawingLayer) continue; // Only this adapter's previous table may be replaced.
                if (!occupied.Valid) { package.Errors.Add(sheet.Code + ": limites inválidos na medição de " + occupied.Source); continue; }
                if (result.TableBounds.Intersects(occupied, request.CollisionGapMm)) package.Errors.Add(sheet.Code + ": BOM sobrepõe " + occupied.Source + "; não desenhar antes de reorganizar.");
            }
        }
        /// <summary>"1, 9, 11, 14, 15, 18 a 20": marcas em ordem (números antes de textos), sequências de 3 ou mais numa faixa (montar_tabelas.py: faixas).</summary>
        static bool AsciiDigits(string s) => s.Length > 0 && s.All(c => c >= '0' && c <= '9');
        public static string MarkRanges(IEnumerable<string> marks)
        {
            var ms = (marks ?? Enumerable.Empty<string>()).Select(m => (m ?? "").Trim()).Where(m => m != "").Distinct(StringComparer.Ordinal)
                .OrderBy(m => AsciiDigits(m) ? 0 : 1).ThenBy(m => AsciiDigits(m) && m.Length < 18 ? long.Parse(m, Inv) : 0L).ThenBy(m => m, StringComparer.Ordinal).ToList();
            var parts = new List<string>();
            for (int i = 0; i < ms.Count;)
            {
                int j = i;
                bool Num(string s) => AsciiDigits(s) && s.Length < 18;
                while (j + 1 < ms.Count && Num(ms[j]) && Num(ms[j + 1]) && long.Parse(ms[j + 1], Inv) == long.Parse(ms[j], Inv) + 1) j++;
                parts.Add(j - i >= 2 ? ms[i] + " a " + ms[j] : string.Join(", ", ms.Skip(i).Take(j - i + 1)));
                i = j + 1;
            }
            return string.Join(", ", parts);
        }
        /// <summary>Título padrão do carimbo por tipo de prancha (o mesmo do montar_tabelas.py da plataforma).</summary>
        static string StampTitle(string kind) => kind == "conjuntos" ? "DESENHOS DE CONJUNTO (FABRICAÇÃO)" : kind == "chapas" || kind == "vigas" || kind == "pecas" ? "DESENHOS DE PEÇAS (FABRICAÇÃO)" : "";
        static object LegacySheet(MaterialSheet source, MaterialSheetResult result, MaterialsRequest request = null)
        {
            // atributos do carimbo: os do pedido + o título da prancha; valor vazio não é enviado (não apaga o que o AS já preencheu)
            var stamp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in request?.StampAttributes ?? new()) if (!string.IsNullOrWhiteSpace(kv.Value)) stamp[kv.Key] = kv.Value;
            if (!stamp.ContainsKey("TITULO") && StampTitle(source.Kind) != "") stamp["TITULO"] = StampTitle(source.Kind);
            // N° PEÇA do carimbo: as marcas (ITEM) desta prancha em faixas, como a plataforma (montar_tabelas.py: faixas)
            if (!stamp.ContainsKey("NUM_PECA")) { string marks = MarkRanges(result.Rows.Select(r => r.Item)); if (marks != "") stamp["NUM_PECA"] = marks; }
            var revisionCells = (request?.RevisionCells ?? new()).Where(c => !string.IsNullOrWhiteSpace(c.Text)).ToList();
            var layers = (request?.EraseLayers ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            double factor = (source.ReservedArea.X1 - source.ReservedArea.X0) / 216.0;   // soma das colunas da plataforma (colunas_lista) = largura da área reservada
            object Col(string name, double width, string align = "c") => new { nome = name, larg = width * factor, al = align };
            // 30/10/2026: colunas, título e rodapé IGUAIS aos da plataforma (padrao_PAGold.json: colunas_lista; montar_tabelas.py: LISTA DE MATERIAIS / PESO TOTAL (kg))
            var columns = new[] { Col("POS.", 13), Col("QTD.", 10), Col("UNID.", 13), Col("DESCRIÇÃO", 52, "e"), Col("DIMEN. 1|(mm)", 18), Col("DIMEN. 2|(mm)", 18), Col("MATERIAL", 27), Col("NOTAS", 18), Col("PESO unit.|kg/m (kg/m²)", 22), Col("PESO|TOTAL (kg)", 25) };
            var lines = result.Rows.Select(row => new { cel = ExpectedCells(row).Select(EscapeMtext).ToArray() }).ToArray();
            bool complete = result.Rows.All(x => x.TotalMassKg.HasValue);
            var sheet = new Dictionary<string, object>
            {
                ["arquivo"] = source.File, ["x0"] = result.TableBounds.X0, ["ytopo"] = result.TableBounds.Y1,
                ["tabelas"] = new[] { new { titulo = ListTitle, colunas = columns, linhas = lines, rodape = new[] { complete ? ListFooter : "MASSA PENDENTE", complete ? Fmt(result.Rows.Sum(x => x.TotalMassKg.Value), 1) : "" } } }
            };
            if (layers.Count > 0) sheet["apagar_camadas"] = layers;
            if (stamp.Count > 0) sheet["atributos"] = stamp;
            if (revisionCells.Count > 0)
                sheet["revisao"] = new { linhas = new[] { new { y = revisionCells[0].Y, celulas = revisionCells.Select(c => new { txt = c.Text, xa = c.Xa, xb = c.Xb, al = c.Align }).ToArray() } } };
            return sheet;
        }
        /// <summary>Título do quadro de marcas do arranjo geral (DM).</summary>
        public const string MarksBoardTitle = "QUADRO DE MARCAS";
        /// <summary>
        /// 30/10/2026 (tanque): QUADRO DE MARCAS do arranjo geral (DM-nn): uma tabela com todas as marcas do modelo (as mesmas linhas e colunas da lista das
        /// pranchas de peças, para o número bater), na coluna da direita reservada pelo arranjo (x0 = 610, topo = 579 mm de papel, 216 mm de largura).
        /// Devolve o item do spec do desenhador (arquivo + tabela); sem linhas, null.
        /// </summary>
        public static object MarksBoardSheet(string file, IEnumerable<MaterialRow> rows, double x0 = 610.0, double ytopo = 579.0, double width = 216.0, IEnumerable<FastenerLine> fasteners = null)
        {
            var list = (rows ?? Enumerable.Empty<MaterialRow>()).OrderBy(r => MarkSortKey(r.Item)).ToList();
            if (list.Count == 0) return null;
            double factor = width / 216.0;
            object Col(string name, double w, string align = "c") => new { nome = name, larg = w * factor, al = align };
            var columns = new[] { Col("POS.", 13), Col("QTD.", 10), Col("UNID.", 13), Col("DESCRIÇÃO", 52, "e"), Col("DIMEN. 1|(mm)", 18), Col("DIMEN. 2|(mm)", 18), Col("MATERIAL", 27), Col("NOTAS", 18), Col("PESO unit.|kg/m (kg/m²)", 22), Col("PESO|TOTAL (kg)", 25) };
            var lines = list.Select(row => new { cel = ExpectedCells(row).Select(EscapeMtext).ToArray() }).ToArray();
            bool complete = list.All(x => x.TotalMassKg.HasValue);
            var tables = new List<object> { new { titulo = MarksBoardTitle, colunas = columns, linhas = lines, rodape = new[] { complete ? ListFooter : "MASSA PENDENTE", complete ? Fmt(list.Sum(x => x.TotalMassKg.Value), 1) : "" } } };
            if (fasteners != null) tables.Add(FastenersTable(fasteners, factor));
            return new Dictionary<string, object> { ["arquivo"] = file, ["x0"] = x0, ["ytopo"] = ytopo, ["tabelas"] = tables.ToArray() };
        }
        /// <summary>Título do quadro de fixações (parafusos) do arranjo geral.</summary>
        public const string FastenersBoardTitle = "QUADRO DE FIXAÇÕES";
        /// <summary>Um conjunto de parafusos do modelo (ScrewBoltPattern), como lido do AS.</summary>
        public sealed class FastenerLine
        {
            public double Diameter { get; set; }
            public double Length { get; set; }
            public string Standard { get; set; } = "";
            public string Grade { get; set; } = "";
            public string Assembly { get; set; } = "";
            public bool OnSite { get; set; }
            public int Count { get; set; }
            public double WeightKg { get; set; }
        }
        /// <summary>Agrupa conjuntos iguais (norma, classe, diâmetro, comprimento, local) somando quantidade e massa; ordem: diâmetro, comprimento, norma.</summary>
        public static List<FastenerLine> GroupFasteners(IEnumerable<FastenerLine> lines) =>
            (lines ?? Enumerable.Empty<FastenerLine>()).Where(l => l.Count > 0)
                .GroupBy(l => (Std: (l.Standard ?? "").Trim().ToUpperInvariant(), Gr: (l.Grade ?? "").Trim().ToUpperInvariant(), D: Math.Round(l.Diameter, 1), Len: Math.Round(l.Length, 1), l.OnSite))
                .Select(g => new FastenerLine { Standard = g.First().Standard?.Trim() ?? "", Grade = g.First().Grade?.Trim() ?? "", Diameter = g.Key.D, Length = g.Key.Len, OnSite = g.Key.OnSite, Assembly = g.First().Assembly ?? "", Count = g.Sum(x => x.Count), WeightKg = g.Sum(x => x.WeightKg) })
                .OrderBy(l => l.Diameter).ThenBy(l => l.Length).ThenBy(l => l.Standard, StringComparer.Ordinal).ThenBy(l => l.OnSite).ToList();
        static string FastenerDescription(FastenerLine l) => "PARAFUSO Ø" + Fmt(l.Diameter, l.Diameter % 1 == 0 ? 0 : 1) + " x " + Fmt(l.Length, l.Length % 1 == 0 ? 0 : 1) + " mm";
        /// <summary>Tabela QUADRO DE FIXAÇÕES: POS., QTD., DESCRIÇÃO, NORMA / CLASSE, LOCAL, PESO TOTAL. Sem parafusos: uma linha dizendo que não há (a tabela continua na folha).</summary>
        static object FastenersTable(IEnumerable<FastenerLine> raw, double factor)
        {
            object Col(string name, double w, string align = "c") => new { nome = name, larg = w * factor, al = align };
            var columns = new[] { Col("POS.", 14), Col("QTD.", 14), Col("DESCRIÇÃO", 86, "e"), Col("NORMA / CLASSE", 44), Col("LOCAL", 26), Col("PESO|TOTAL (kg)", 32) };
            var groups = GroupFasteners(raw);
            var lines = groups.Count == 0
                ? new[] { new { cel = new[] { "-", "0", "NENHUM PARAFUSO NO MODELO", "-", "-", "-" } } }
                : groups.Select((l, i) => new { cel = new[] { "F" + (i + 1), l.Count.ToString(Inv), EscapeMtext(FastenerDescription(l)), EscapeMtext((l.Standard + " " + l.Grade).Trim() == "" ? "-" : (l.Standard + " " + l.Grade).Trim()), l.OnSite ? "CAMPO" : "OFICINA", Fmt(l.WeightKg, 2) } }).ToArray();
            return new { titulo = FastenersBoardTitle, gap_antes = 6.0, colunas = columns, linhas = lines, rodape = new[] { "TOTAL DE PARAFUSOS", groups.Sum(g => g.Count).ToString(Inv) } };
        }
        /// <summary>Ordem das marcas: numéricas pelo valor, depois as demais pelo texto.</summary>
        static (int, long, string) MarkSortKey(string item) => long.TryParse(item, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long n) ? (0, n, "") : (1, 0, item ?? "");
        public static string Csv(MaterialPackage package, bool bySheet = false)
        {
            if (package == null) throw new ArgumentNullException(nameof(package));
            var sb = new StringBuilder("Prancha;ITEM;Quantidade;Nome nativo;Perfil nativo;Tipo;Material;Comprimento mm;Largura mm;Espessura mm;Massa unitaria kg;Massa total kg;Handles;Status\r\n");
            void Add(string code, MaterialRow row)
            {
                string Q(string value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
                sb.AppendLine(string.Join(";", new[] { code, row.Item, row.Quantity.ToString(Inv), row.NativeName, row.NativeProfile, row.Kind, row.Material, N(row.LengthMm), N(row.WidthMm), N(row.ThicknessMm), N(row.UnitMassKg), N(row.TotalMassKg), string.Join(",", row.Handles),row.Conflict?"CONFLITO DE ITEM":row.MassSource=="planificacao"?"MASSA PELA PLANIFICACAO":row.UnitMassKg.HasValue?"CONFERIR REVISAO":"MASSA PENDENTE" }.Select(Q)));
            }
            if (bySheet) foreach (var sheet in package.Sheets) foreach (var row in sheet.Rows) Add(sheet.Code, row);
            else foreach (var row in package.GlobalRows) Add("", row);
            return sb.ToString();
        }
        public static void WriteArtifacts(MaterialPackage package, string folder)
        {
            Directory.CreateDirectory(folder);
            var utf8 = new UTF8Encoding(true);
            File.WriteAllText(Path.Combine(folder, "materiais.json"), JsonSerializer.Serialize(package, new JsonSerializerOptions { WriteIndented = true }), utf8);
            File.WriteAllText(Path.Combine(folder, "materiais-modelo.csv"), Csv(package), utf8);
            File.WriteAllText(Path.Combine(folder, "materiais-por-prancha.csv"), Csv(package, true), utf8);
            // A blocked package deliberately yields no table request. The host must refuse CanDraw=false.
            File.WriteAllText(Path.Combine(folder, "materiais-tabelas.json"), package.CanDraw ? package.LegacyTableSpecJson : "[]", utf8);
        }
        public static void WriteOutputs(MaterialPackage package, string directory) => WriteArtifacts(package, directory);
        static string EscapeMtext(string text) => (text ?? "").Replace("\\", "\\\\").Replace("{", "\\{").Replace("}", "\\}");
        static string ProfileText(MaterialRow row) => !string.IsNullOrWhiteSpace(row.NativeProfile) ? row.NativeProfile : row.Kind == "chapa" ? N(row.ThicknessMm) + " x " + N(row.WidthMm) : "";
        // ---- lista no padrão da plataforma (30/10/2026; montar_tabelas.py: descrever(), linhas da LISTA DE MATERIAIS) ----
        public const string ListTitle = "LISTA DE MATERIAIS";
        public const string ListFooter = "PESO TOTAL (kg)";
        public const int ListColumns = 10;
        /// <summary>Material como a plataforma escreve (padrao_PAGold.json: materiais); sem entrada, o nome do AS. Stainless_316 foi acrescentado (o carimbo diz "Aço inox 316").</summary>
        public static readonly Dictionary<string, string> MaterialNames = new(StringComparer.OrdinalIgnoreCase)
        { ["A36"] = "ASTM A36", ["A572-GR 50"] = "ASTM A572 GR50", ["A572-GR50"] = "ASTM A572 GR50", ["A500-GR B"] = "ASTM A500 GR B", ["ASTMA36"] = "ASTM A36", ["ASTMA53"] = "ASTM A53", ["A53"] = "ASTM A53", ["Stainless_316"] = "AÇO INOX 316" };
        static string Fmt(double value, int decimals) => value.ToString("0." + new string('0', decimals), Inv);
        static string Rounded(double? value) => value.HasValue && value.Value > 0 ? Math.Round(value.Value).ToString("0", Inv) : "-";
        /// <summary>Descrição em português (padrão BR, vírgula decimal): chapa = "CH. 4,8mm"; tubo/cantoneira do AS traduzidos (Comum/PerfilBr); perfil = nome do perfil em maiúsculas (BC -> BARRA CHATA, L -> CANTONEIRA, U/W/I -> PERFIL).</summary>
        static string ListDescription(MaterialRow row)
        {
            if (row.Kind == "chapa") return row.ThicknessMm.HasValue && row.ThicknessMm.Value > 0 ? "CH. " + row.ThicknessMm.Value.ToString("0.###", Inv).Replace('.', ',') + "mm" : (row.NativeName ?? "");
            string desc = !string.IsNullOrWhiteSpace(row.NativeProfile) ? row.NativeProfile.Trim() : (row.NativeName ?? "").Trim();
            string br = PAGold.Comum.PerfilBr.Perfil(desc);   // tubo/cantoneira em polegadas -> português BR (Plugins/Comum/PerfilBr.cs; cantoneira métrica NÃO casa)
            if (br != null) return br;
            if (desc.StartsWith("BC ", StringComparison.Ordinal)) desc = "BARRA CHATA " + desc.Substring(3);
            else if (desc.StartsWith("L ", StringComparison.Ordinal)) desc = "CANTONEIRA " + desc;
            else if (desc.StartsWith("U ", StringComparison.Ordinal) || desc.StartsWith("W ", StringComparison.Ordinal) || desc.StartsWith("I ", StringComparison.Ordinal)) desc = "PERFIL " + desc;
            return desc.ToUpperInvariant().Replace(" X ", " x ");
        }
        /// <summary>Peso unitário da coluna: chapa = kg/m² teórico (7,85 x espessura, a regra da plataforma); perfil = kg/m (massa nativa / comprimento).</summary>
        static string ListUnitWeight(MaterialRow row)
        {
            if (!row.UnitMassKg.HasValue) return "";
            if (row.Kind == "chapa") return row.ThicknessMm.HasValue && row.ThicknessMm.Value > 0 ? Fmt(7.85 * row.ThicknessMm.Value, 2) : "";
            return row.LengthMm.HasValue && row.LengthMm.Value > 0 ? Fmt(row.UnitMassKg.Value / (row.LengthMm.Value / 1000.0), 2) : Fmt(row.UnitMassKg.Value, 2);
        }
        static string[] ExpectedCells(MaterialRow row)
        {
            bool plate = row.Kind == "chapa" && row.LengthMm.HasValue && row.WidthMm.HasValue;
            string material = string.IsNullOrWhiteSpace(row.Material) ? "" : MaterialNames.TryGetValue(row.Material, out var name) ? name : row.Material;
            return new[] { row.Item, row.Quantity.ToString(Inv), "PEÇA", ListDescription(row),
                plate ? Rounded(Math.Max(row.LengthMm.Value, row.WidthMm.Value)) : Rounded(row.LengthMm), plate ? Rounded(Math.Min(row.LengthMm.Value, row.WidthMm.Value)) : "-",
                material, row.Curved ? "CURVADO" : "-", ListUnitWeight(row), row.TotalMassKg.HasValue ? Fmt(row.TotalMassKg.Value, 1) : "" };
        }
        static string DecodeCell(string value)
        {
            string text = value ?? "";
            // The inherited renderer may surround a value with one width-format group.
            if (text.StartsWith("{\\W", StringComparison.Ordinal) && text.EndsWith("}", StringComparison.Ordinal))
            {
                int semi = text.IndexOf(';');
                if (semi > 3 && double.TryParse(text.Substring(3, semi - 3), NumberStyles.Float, Inv, out _)) text = text.Substring(semi + 1, text.Length - semi - 2);
            }
            return text.Replace("\\{", "{").Replace("\\}", "}").Replace("\\\\", "\\");
        }
        public static MaterialsReadbackResult VerifyReadback(MaterialPackage package, IEnumerable<MaterialTableReadback> readback, string currentModelSha256)
        {
            var result = new MaterialsReadbackResult();
            var actual = (readback ?? Array.Empty<MaterialTableReadback>()).ToList();
            if (package == null || !package.CanDraw || !VerifyProof(package)) { result.Errors.Add("Pacote de materiais inválido ou bloqueado antes da conferência."); return result; }
            if (!string.Equals(package.ModelSha256, currentModelSha256, StringComparison.OrdinalIgnoreCase)) result.Errors.Add("O modelo mudou depois do inventário de materiais.");
            if (actual.Count != package.Sheets.Count) result.Errors.Add("Quantidade de folhas no readback diverge do pacote.");
            foreach (var sheet in package.Sheets)
            {
                var candidates = actual.Where(x => CanonicalFile(x.File) == CanonicalFile(sheet.File)).ToList();
                if (candidates.Count != 1) { result.Errors.Add(sheet.Code + ": readback deve conter uma folha única."); continue; }
                var table = candidates[0];
                if (table.ManagedTableCount != 1 || table.Layer != DrawingLayer || string.IsNullOrWhiteSpace(table.FileSha256)) result.Errors.Add(sheet.Code + ": tabela gerenciada/camada/hash de saída inválidos.");
                if (table.Bounds == null || !table.Bounds.Valid || sheet.TableBounds == null || new[] { Math.Abs(table.Bounds.X0 - sheet.TableBounds.X0), Math.Abs(table.Bounds.Y0 - sheet.TableBounds.Y0), Math.Abs(table.Bounds.X1 - sheet.TableBounds.X1), Math.Abs(table.Bounds.Y1 - sheet.TableBounds.Y1) }.Any(x => x > 0.5)) result.Errors.Add(sheet.Code + ": posição/tamanho real da tabela divergem do plano.");
                if (table.Cells.Count != sheet.Rows.Count + 3 || table.Cells.Any(x => x == null || x.Count != ListColumns)) { result.Errors.Add(sheet.Code + ": estrutura real de linhas/colunas diverge da lista."); continue; }
                if (DecodeCell(table.Cells[0][0]) != ListTitle) result.Errors.Add(sheet.Code + ": título real da lista diverge.");
                for (int i = 0; i < sheet.Rows.Count; i++)
                {
                    string[] expected = ExpectedCells(sheet.Rows[i]);
                    for (int col = 0; col < ListColumns; col++) if (DecodeCell(table.Cells[i + 2][col]) != expected[col]) result.Errors.Add(sheet.Code + ": célula divergente; ITEM " + sheet.Rows[i].Item + ", coluna " + col + ".");
                }
                bool massComplete = sheet.Rows.All(x => x.TotalMassKg.HasValue);
                var foot = table.Cells[table.Cells.Count - 1];
                if (DecodeCell(foot[0]) != (massComplete ? ListFooter : "MASSA PENDENTE") || DecodeCell(foot[ListColumns - 1]) != (massComplete ? Fmt(sheet.Rows.Sum(x => x.TotalMassKg.Value), 1) : "")) result.Errors.Add(sheet.Code + ": totalizador real diverge.");
            }
            result.ReadbackHash = Hash(JsonSerializer.Serialize(actual.OrderBy(x => CanonicalFile(x.File), StringComparer.Ordinal).ToArray()));
            return result;
        }
        // Pure sealing: no CAD/filesystem side effects. The caller supplies actual post-save table cells/bounds/hashes.
        public static MaterialsReadbackResult SealVerifiedReadback(MaterialPackage package, IEnumerable<MaterialTableReadback> readback, string currentModelSha256)
        {
            var actual = readback.ToList();
            var result = VerifyReadback(package, actual, currentModelSha256);
            if (!result.Verified) return result;
            foreach (var sheet in package.Sheets) sheet.FileSha256 = actual.Single(x => CanonicalFile(x.File) == CanonicalFile(sheet.File)).FileSha256;
            package.SheetSetHash = ComputeSheetSetHash(package.Sheets.Select(x => new MaterialSheet { File = x.File, Code = x.Code, Kind = x.Kind, FileSha256 = x.FileSha256 }));
            package.ReadbackVerified = true;
            package.ReadbackProofHash = result.ReadbackHash;
            package.ProofHash = ComputeProofHash(package);
            return result;
        }
        static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value ?? "")));
        static string CanonicalFile(string value) => (value ?? "").Replace('/', '\\').ToUpperInvariant();
        public static string ComputeSheetSetHash(IEnumerable<MaterialSheet> sheets)
            => Hash(JsonSerializer.Serialize(sheets.OrderBy(x => CanonicalFile(x.File), StringComparer.Ordinal).ThenBy(x => x.Code, StringComparer.Ordinal).Select(x => new { File = CanonicalFile(x.File), x.Code, x.Kind, Sha256 = (x.FileSha256 ?? "").ToUpperInvariant() }).ToArray()));
        public static string ComputeProofHash(MaterialPackage package)
            => Hash((package.GlobalOnly ? "GLOBAL_ONLY|" : "") + JsonSerializer.Serialize(new { package.Engine, package.Profile, package.ModelPath, package.ModelFingerprint, ModelSha256 = package.ModelSha256?.ToUpperInvariant(), package.NativeInventoryHash, package.ConnectionInventoryHash, package.SheetSetHash, package.QuantityBasis, package.NativeAssociativeBom, package.RequiresRegenerationAfterModelChange, package.Sheets, package.GlobalRows, package.Coverage, package.DedicatedListPlans, package.Errors, package.Warnings, package.EmissionPending, package.LegacyTableSpecJson, package.ReadbackVerified, package.ReadbackProofHash, package.CanDraw, package.ReadyForEmission }));
        public static bool VerifyProof(MaterialPackage package) => package != null && !string.IsNullOrWhiteSpace(package.ProofHash) && string.Equals(package.ProofHash, ComputeProofHash(package), StringComparison.Ordinal);
        public static bool VerifyForEmission(MaterialPackage package, string profile, string modelSha256, string currentSheetSetHash)
            => package != null && package.ReadyForEmission && !string.IsNullOrWhiteSpace(package.ReadbackProofHash) && VerifyProof(package) && package.Profile == profile && string.Equals(package.ModelSha256, modelSha256, StringComparison.OrdinalIgnoreCase) && package.SheetSetHash == currentSheetSetHash;
    }
}
