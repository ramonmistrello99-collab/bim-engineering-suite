// Contratos e comparação do fluxo. Sem dependência do Revit; testável fora do host.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PAGold.RevitTools.Detalhamento
{
    public sealed class ProjectScope
    {
        public string DocumentUniqueId { get; set; }
        public string Equipment { get; set; }
        public string TagParameter { get; set; }
        public string TagValue { get; set; }
        public List<string> RootUniqueIds { get; set; } = new List<string>();
        public string Key => !string.IsNullOrWhiteSpace(TagValue)
            ? FlowPolicy.Hash(TagParameter + "=" + TagValue).Substring(0, 12)
            : FlowPolicy.Hash(string.Join("|", RootUniqueIds.OrderBy(x => x, StringComparer.Ordinal))).Substring(0, 12);
    }

    public sealed class FlowElement
    {
        public long ElementId { get; set; }
        public string UniqueId { get; set; }
        public string Category { get; set; }
        public string Type { get; set; }
        public string Item { get; set; }
        public string Materials { get; set; }
        public string ThicknessDescription { get; set; }
        public double[] BoundsInternalMm { get; set; }
        public string GeometryDigest { get; set; }
        public bool Structural { get; set; }
        public bool Plate { get; set; }
        public List<string> AnalyticalUniqueIds { get; set; } = new List<string>();
    }

    public sealed class FlowChange
    {
        public string Kind { get; set; }
        public string UniqueId { get; set; }
        public string ItemBefore { get; set; }
        public string ItemAfter { get; set; }
    }

    public sealed class FlowReport
    {
        public string Engine { get; set; } = FlowPolicy.Engine;
        public string CreatedUtc { get; set; } = DateTime.UtcNow.ToString("O");
        public string Document { get; set; }
        public string SourcePath { get; set; }
        public ProjectScope Scope { get; set; }
        public string Fingerprint { get; set; }
        public string Purpose { get; set; } = "DETALHAMENTO BASICO - RASCUNHO PARA CONFERENCIA";
        public string ModelState { get; set; } = "NAO ALTERADO";
        public string Folder { get; set; }
        public string SheetNumber { get; set; }
        public long SheetId { get; set; }
        public List<long> ViewIds { get; set; } = new List<long>();
        public List<FlowElement> Elements { get; set; } = new List<FlowElement>();
        public List<FlowChange> Changes { get; set; } = new List<FlowChange>();
        public List<string> Review { get; set; } = new List<string>();
        public bool Reused { get; set; }
        public bool RobotExported { get; set; }
        public bool CalculationApproved { get; set; }
        public bool SmlxExported { get; set; }
        public bool AdvanceSteelImported { get; set; }
        public string PlateDetailsReportFile { get; set; }
    }

    public static class FlowPolicy
    {
        public const string Engine = "PAG-FLUXO-1.0-REVIT-ROBOT-AS";
        public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value ?? "")));
        static string State(FlowElement e) => JsonSerializer.Serialize(new {
            e.UniqueId, e.Category, e.Type, e.Item, e.Materials, e.ThicknessDescription,
            e.BoundsInternalMm, e.GeometryDigest, e.Structural, e.Plate,
            AnalyticalUniqueIds = e.AnalyticalUniqueIds.OrderBy(x => x, StringComparer.Ordinal).ToArray()
        });
        public static void Validate(IEnumerable<FlowElement> elements)
        {
            var list = elements.ToList();
            if (list.Count == 0) throw new InvalidOperationException("O escopo não contém elementos de modelo com geometria.");
            if (list.Count > 500) throw new InvalidOperationException("Divida o lote em equipamentos de até 500 elementos.");
            if (list.Any(e => string.IsNullOrWhiteSpace(e.UniqueId) || string.IsNullOrEmpty(e.GeometryDigest)))
                throw new InvalidOperationException("Identidade ou leitura geométrica ausente; o pacote não pode omitir a peça.");
            if (list.GroupBy(e => e.UniqueId, StringComparer.Ordinal).Any(g => g.Count() != 1))
                throw new InvalidOperationException("Instância repetida no pacote.");
        }
        public static string Fingerprint(ProjectScope scope, IEnumerable<FlowElement> elements)
        {
            Validate(elements);
            return Hash(Engine + "|" + scope.DocumentUniqueId + "|" + scope.Key + "|" + scope.Equipment + "|"
                + string.Join("|", elements.OrderBy(e => e.UniqueId, StringComparer.Ordinal).Select(State)));
        }
        public static List<FlowChange> Compare(IEnumerable<FlowElement> before, IEnumerable<FlowElement> after)
        {
            var a = before.ToDictionary(e => e.UniqueId, StringComparer.Ordinal);
            var b = after.ToDictionary(e => e.UniqueId, StringComparer.Ordinal);
            var result = new List<FlowChange>();
            foreach (string id in a.Keys.Union(b.Keys).OrderBy(x => x, StringComparer.Ordinal))
            {
                a.TryGetValue(id, out var old); b.TryGetValue(id, out var current);
                string kind = old == null ? "INCLUIDO" : current == null ? "REMOVIDO" : State(old) != State(current) ? "ALTERADO" : null;
                if (kind != null) result.Add(new FlowChange { Kind = kind, UniqueId = id, ItemBefore = old?.Item, ItemAfter = current?.Item });
            }
            return result;
        }
        public static List<string> Review(IEnumerable<FlowElement> elements)
        {
            var all = elements.ToList(); var result = new List<string>();
            int unnamed = all.Count(e => e.Plate && string.IsNullOrWhiteSpace(e.Item));
            if (unnamed > 0) result.Add(unnamed + " chapas sem ITEM: incluídas no inventário, pendentes de identificação.");
            int missing = all.Count(e => string.IsNullOrWhiteSpace(e.Materials));
            if (missing > 0) result.Add(missing + " elementos sem material identificado.");
            int noAnalytical = all.Count(e => e.Structural && e.AnalyticalUniqueIds.Count == 0);
            if (noAnalytical > 0) result.Add(noAnalytical + " elementos estruturais sem associação analítica: preparar antes de enviar ao Robot.");
            foreach (var g in all.Where(e => e.Plate && !string.IsNullOrWhiteSpace(e.Item)).GroupBy(e => e.Item, StringComparer.Ordinal))
            {
                if (g.Select(e => e.Materials).Distinct(StringComparer.Ordinal).Count() > 1
                    || g.Select(e => e.ThicknessDescription).Distinct(StringComparer.Ordinal).Count() > 1)
                    result.Add("ITEM " + g.Key + ": materiais ou descrições de espessura diferentes. Marca preservada; conferir antes de fabricar.");
            }
            result.Add("Marcas repetidas exigem comparação geométrica no modelo de fabricação; o inventário não certifica igualdade de peças.");
            result.Add("Robot: revisar idealização, conectividade, vínculos, cargas e combinações. Nenhum cálculo é executado ou aprovado por este comando.");
            result.Add("Advance Steel: conferir transferência nativa e preservar ITEM. JSON/CSV são preparação; não substituem SMLX/SMXX nem peças nativas.");
            return result;
        }
        public static string Csv(IEnumerable<FlowElement> elements)
        {
            string Q(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
            var text = new StringBuilder("Elemento;UniqueId;ITEM_texto;Categoria;Tipo;Materiais;Espessura_descricao;Analiticos\r\n");
            foreach (var e in elements)
                text.AppendLine(string.Join(";", e.ElementId.ToString(CultureInfo.InvariantCulture), Q(e.UniqueId), Q(e.Item), Q(e.Category),
                    Q(e.Type), Q(e.Materials), Q(e.ThicknessDescription), Q(string.Join("|", e.AnalyticalUniqueIds))));
            return text.ToString();
        }
    }
}
