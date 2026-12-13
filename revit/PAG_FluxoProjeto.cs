using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;

namespace PAGold.RevitTools.Detalhamento
{
    // Escopo persistido no próprio RVT. Atualiza a preparação; não aprova cálculo/fabricação.
    public static class ProjectFlow
    {
        const double Mm = 304.8;
        static readonly Guid SchemaId = new Guid("AD73C210-9A73-4D0A-8943-9F2C6574AA76");
        static readonly JsonSerializerOptions Json = new JsonSerializerOptions { WriteIndented = true };
        static string Get(Element e, string name)
        {
            var p = e?.LookupParameter(name);
            return p == null ? null : p.StorageType == StorageType.String ? p.AsString()?.Trim() : p.AsValueString()?.Trim();
        }
        static Schema Schema()
        {
            var schema = Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(SchemaId);
            if (schema != null) return schema;
            var b = new SchemaBuilder(SchemaId); b.SetSchemaName("PAG_Fluxo_Projeto_V1");
            b.SetReadAccessLevel(AccessLevel.Public); b.SetWriteAccessLevel(AccessLevel.Public);
            b.AddSimpleField("ReportJson", typeof(string)); return b.Finish();
        }
        static FlowReport Read(Element e)
        {
            var s = Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(SchemaId);
            if (s == null) return null; var entity = e.GetEntity(s);
            return entity.IsValid() ? JsonSerializer.Deserialize<FlowReport>(entity.Get<string>(s.GetField("ReportJson"))) : null;
        }
        static void Store(Element e, FlowReport report)
        {
            var s = Schema(); var entity = new Entity(s);
            entity.Set(s.GetField("ReportJson"), JsonSerializer.Serialize(report)); e.SetEntity(entity);
        }
        static IEnumerable<XYZ> Corners(BoundingBoxXYZ b)
        {
            for (int x = 0; x < 2; x++) for (int y = 0; y < 2; y++) for (int z = 0; z < 2; z++)
                yield return b.Transform.OfPoint(new XYZ(x == 0 ? b.Min.X : b.Max.X, y == 0 ? b.Min.Y : b.Max.Y, z == 0 ? b.Min.Z : b.Max.Z));
        }
        static bool Model(Element e) => e != null && !(e is ElementType) && !e.ViewSpecific && !(e is RevitLinkInstance)
            && e.Category != null && e.Category.CategoryType == CategoryType.Model && e.get_BoundingBox(null) != null;
        static List<Element> Expand(Document doc, IEnumerable<Element> roots)
        {
            var result = new Dictionary<string, Element>(); var visited = new HashSet<string>();
            void Walk(Element e)
            {
                if (e == null || !visited.Add(e.UniqueId)) return;
                if (e is RevitLinkInstance) throw new InvalidOperationException("Selecione elementos do documento ativo; vínculos não entram neste lote.");
                if (e is AssemblyInstance assembly) { foreach (var id in assembly.GetMemberIds()) Walk(doc.GetElement(id)); return; }
                if (e is Group group) { foreach (var id in group.GetMemberIds()) Walk(doc.GetElement(id)); return; }
                if (!Model(e)) throw new InvalidOperationException("Elemento " + e.Id.Value + " não é um componente de modelo suportado neste escopo.");
                result.Add(e.UniqueId, e);
                // Componentes compartilhados são instâncias independentes e devem estar no inventário.
                if (e is FamilyInstance fi) foreach (var id in fi.GetSubComponentIds()) Walk(doc.GetElement(id));
            }
            foreach (var root in roots) Walk(root);
            if (result.Count > 500) throw new InvalidOperationException("Escopo com mais de 500 elementos. Divida por equipamento.");
            return result.Values.OrderBy(e => e.UniqueId, StringComparer.Ordinal).ToList();
        }
        static List<Element> Resolve(Document doc, ProjectScope scope)
        {
            if (scope.DocumentUniqueId != doc.ProjectInformation.UniqueId) throw new InvalidOperationException("O escopo pertence a outro documento.");
            if (!string.IsNullOrEmpty(scope.TagValue))
            {
                var tagged = new FilteredElementCollector(doc).WhereElementIsNotElementType()
                    .Where(e => e.Category?.CategoryType == CategoryType.Model && !e.ViewSpecific && Get(e, scope.TagParameter) == scope.TagValue).ToList();
                if (tagged.Count == 0) throw new InvalidOperationException("O TAG salvo não foi encontrado; selecione o equipamento novamente.");
                return Expand(doc, tagged);
            }
            var roots = scope.RootUniqueIds.Select(doc.GetElement).ToList();
            if (roots.Any(e => e == null)) throw new InvalidOperationException("Um componente do escopo salvo foi excluído. Selecione novamente o equipamento; não será omitido silenciosamente.");
            return Expand(doc, roots);
        }
        static ProjectScope SelectScope(Document doc, long[] ids, FlowReport last)
        {
            if (ids == null || ids.Length == 0)
                return last?.Scope ?? throw new InvalidOperationException("Na primeira execução, selecione o equipamento, grupo ou conjunto no Revit. A seleção ficará salva para as próximas atualizações.");
            var roots = ids.Distinct().Select(id => doc.GetElement(new ElementId(id))).ToList();
            if (roots.Any(e => e == null)) throw new InvalidOperationException("A seleção contém um elemento inexistente.");
            var scope = new ProjectScope { DocumentUniqueId = doc.ProjectInformation.UniqueId,
                Equipment = "Equipamento", RootUniqueIds = roots.Select(e => e.UniqueId).ToList() };
            foreach (string p in new[] { "PAG_Equipamento", "TAG" })
            {
                var tags = roots.Select(e => Get(e, p)).Distinct(StringComparer.Ordinal).ToList();
                if (tags.Count == 1 && !string.IsNullOrWhiteSpace(tags[0]))
                { scope.TagParameter = p; scope.TagValue = tags[0]; scope.Equipment = tags[0]; break; }
            }
            return scope;
        }
        public static long[] PlateScope(Document doc, long[] selectedIds = null)
        {
            var scope = SelectScope(doc, selectedIds, Read(doc.ProjectInformation));
            var sources = Resolve(doc, scope).Where(e => e.Category.Id.Value == (long)BuiltInCategory.OST_StructConnectionPlates).ToList();
            if (sources.Count == 0) throw new InvalidOperationException("O equipamento não contém chapas nativas. Selecione as chapas ou atualize o escopo; a rotina não buscará o projeto inteiro.");
            return sources.Select(e => e.Id.Value).ToArray();
        }
        static string Coordinate(XYZ p) => string.Join(",", new[] { p.X, p.Y, p.Z }.Select(v => (v * Mm).ToString("0.0000", CultureInfo.InvariantCulture)));
        static string GeometryDigest(Element e)
        {
            var tokens = new List<string>();
            void Walk(GeometryElement ge, Transform t)
            {
                if (ge == null) return;
                foreach (GeometryObject obj in ge)
                {
                    if (obj is GeometryInstance instance) Walk(instance.GetSymbolGeometry(), t.Multiply(instance.Transform));
                    else if (obj is Solid solid && solid.Volume > 1e-10)
                    {
                        tokens.Add("V:" + solid.Volume.ToString("R", CultureInfo.InvariantCulture));
                        foreach (Edge edge in solid.Edges)
                        {
                            var c = edge.AsCurve(); var pts = c.Tessellate().Select(p => Coordinate(t.OfPoint(p))).ToList();
                            string f = string.Join(";", pts), r = string.Join(";", pts.AsEnumerable().Reverse());
                            tokens.Add(c.GetType().Name + ":" + (string.CompareOrdinal(f, r) < 0 ? f : r));
                        }
                    }
                    else if (obj is Mesh mesh) tokens.Add("M:" + string.Join(";", mesh.Vertices.Select(p => Coordinate(t.OfPoint(p)))));
                }
            }
            Walk(e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = false }), Transform.Identity);
            if (tokens.Count == 0) throw new InvalidOperationException("Elemento " + e.Id.Value + ": sem sólido/malha legível. O lote não será emitido incompleto.");
            return FlowPolicy.Hash(string.Join("|", tokens.OrderBy(x => x, StringComparer.Ordinal)));
        }
        static FlowElement Inventory(Document doc, Element e, AnalyticalToPhysicalAssociationManager associations)
        {
            var points = Corners(e.get_BoundingBox(null)).ToList();
            var materialIds = new HashSet<ElementId>(e.GetMaterialIds(false));
            var p = e.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM);
            if (p?.StorageType == StorageType.ElementId && p.AsElementId() != ElementId.InvalidElementId) materialIds.Add(p.AsElementId());
            long category = e.Category.Id.Value;
            bool structural = new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns,
                BuiltInCategory.OST_StructuralFoundation }.Any(c => category == (long)c)
                || category == (long)BuiltInCategory.OST_Walls && e.get_Parameter(BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT)?.AsInteger() == 1
                || category == (long)BuiltInCategory.OST_Floors && e.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)?.AsInteger() == 1;
            var analytical = associations.GetAssociatedElementIds(e.Id).Select(doc.GetElement)
                .Where(a => a is AnalyticalMember || a is AnalyticalPanel).Select(a => a.UniqueId).OrderBy(x => x, StringComparer.Ordinal).ToList();
            return new FlowElement { ElementId = e.Id.Value, UniqueId = e.UniqueId, Category = e.Category.Name,
                Type = doc.GetElement(e.GetTypeId())?.Name ?? e.Name,
                Item = Get(e, "MARCA PLACAS CONEX.") ?? e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString(),
                Materials = string.Join(" | ", materialIds.Select(doc.GetElement).OfType<Material>().Select(m => m.Name).OrderBy(x => x, StringComparer.Ordinal)),
                ThicknessDescription = Get(e, "Espessura") ?? Get(e, "Thickness") ?? Get(e, "Tipo de chapa"),
                BoundsInternalMm = new[] { points.Min(x => x.X), points.Min(x => x.Y), points.Min(x => x.Z), points.Max(x => x.X), points.Max(x => x.Y), points.Max(x => x.Z) }.Select(v => Math.Round(v * Mm, 4)).ToArray(),
                GeometryDigest = GeometryDigest(e), Structural = structural, Plate = category == (long)BuiltInCategory.OST_StructConnectionPlates,
                AnalyticalUniqueIds = analytical };
        }
        static string Clean(string value)
        {
            foreach (char c in new[] { '\\', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~', '/' }) value = value.Replace(c, '-');
            return value.Length > 60 ? value.Substring(0, 60) : value;
        }
        static ElementId TextType(Document doc)
        {
            var existing = new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>().ToList();
            var type = existing.FirstOrDefault(t => t.Name == "PAG Fluxo - 2.5mm");
            if (type != null) return type.Id;
            var first = existing.FirstOrDefault() ?? throw new InvalidOperationException("O projeto precisa de um tipo de texto.");
            type = (TextNoteType)first.Duplicate("PAG Fluxo - 2.5mm");
            type.get_Parameter(BuiltInParameter.TEXT_SIZE).Set(2.5 / Mm); return type.Id;
        }
        static void Note(Document doc, View view, XYZ position, string text, ElementId type, double widthMm)
        { TextNote.Create(doc, view.Id, position, widthMm / Mm, text, new TextNoteOptions(type)); }
        sealed class FaceRef { public Reference Ref; public XYZ Point, Normal; }
        static void Faces(GeometryElement geometry, Transform t, List<FaceRef> result)
        {
            if (geometry == null) return;
            foreach (GeometryObject obj in geometry)
            {
                if (obj is GeometryInstance gi) Faces(gi.GetSymbolGeometry(), t.Multiply(gi.Transform), result);
                else if (obj is Solid solid && solid.Volume > 1e-10)
                    foreach (Face f in solid.Faces)
                        if (f is PlanarFace face && face.Reference != null)
                            result.Add(new FaceRef { Ref = face.Reference, Point = t.OfPoint(face.Origin), Normal = t.OfVector(face.FaceNormal).Normalize() });
            }
        }
        static void Dimensions(Document doc, View view, List<Element> sources, List<XYZ> points, FlowReport report)
        {
            var faces = new List<FaceRef>();
            foreach (var e in sources) Faces(e.get_Geometry(new Options { View = view, ComputeReferences = true }), Transform.Identity, faces);
            XYZ origin = view.Origin, right = view.RightDirection, up = view.UpDirection;
            double left = points.Min(p => (p - origin).DotProduct(right)), bottom = points.Min(p => (p - origin).DotProduct(up));
            foreach (bool horizontal in new[] { true, false })
            {
                XYZ axis = horizontal ? right : up;
                var compatible = faces.Where(f => Math.Abs(f.Normal.DotProduct(axis)) > .99999).OrderBy(f => f.Point.DotProduct(axis)).ToList();
                string label = view.Name + (horizontal ? " / horizontal" : " / vertical");
                if (compatible.Count < 2) { report.Review.Add(label + ": sem faces planas para cota geral associativa."); continue; }
                var a = compatible.First(); var b = compatible.Last(); double expected = Math.Abs((b.Point - a.Point).DotProduct(axis));
                double envelope = points.Max(p => p.DotProduct(axis)) - points.Min(p => p.DotProduct(axis));
                if (expected < .1 / Mm || Math.Abs(expected - envelope) > .5 / Mm)
                { report.Review.Add(label + ": referências não representam o envelope; cota não criada."); continue; }
                using (var sub = new SubTransaction(doc))
                {
                    sub.Start();
                    try
                    {
                        var refs = new ReferenceArray(); refs.Append(a.Ref); refs.Append(b.Ref);
                        double gap = 8 * view.Scale / Mm;
                        XYZ start = origin + right * (left - (horizontal ? 0 : gap)) + up * (bottom - (horizontal ? gap : 0));
                        var dim = doc.Create.NewDimension(view, Line.CreateBound(start, start + axis * Math.Max(expected, 1 / Mm)), refs);
                        doc.Regenerate();
                        if (!dim.Value.HasValue || Math.Abs(dim.Value.Value - expected) > .15 / Mm) throw new InvalidOperationException("medida divergente");
                        if (sub.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("cota revertida");
                    }
                    catch (Exception error)
                    {
                        if (sub.GetStatus() == TransactionStatus.Started) sub.RollBack();
                        report.Review.Add(label + ": cota pendente (" + error.Message + ").");
                    }
                }
            }
        }
        static void Drawings(Document doc, List<Element> sources, FlowReport report)
        {
            var sectionType = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                .FirstOrDefault(t => t.ViewFamily == ViewFamily.Section) ?? throw new InvalidOperationException("O template precisa de um tipo de corte.");
            var blocks = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().OfType<FamilyInstance>().ToList();
            var blockType = blocks.GroupBy(b => b.GetTypeId()).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault()
                ?? throw new InvalidOperationException("Insira o carimbo padrão em uma folha antes de gerar o arranjo.");
            var sheet = ViewSheet.Create(doc, blockType);
            string token = report.Scope.Key.Substring(0, 6) + "-" + report.Fingerprint.Substring(0, 8);
            sheet.SheetNumber = "PAG-AG-" + token; sheet.Name = "ARRANJO BASICO - " + Clean(report.Scope.Equipment) + " - CONFERIR";
            report.SheetId = sheet.Id.Value; report.SheetNumber = sheet.SheetNumber;
            doc.Regenerate();
            var block = new FilteredElementCollector(doc, sheet.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().First();
            var box = block.get_BoundingBox(sheet);
            double width = (box.Max.X - box.Min.X) * Mm, height = (box.Max.Y - box.Min.Y) * Mm;
            double cellW = (width - 55) / 2, cellH = (height - 135) / 2;
            if (cellW < 180 || cellH < 140) throw new InvalidOperationException("O carimbo mais usado é pequeno para quatro vistas. Use o carimbo A1 do projeto.");
            var textType = TextType(doc);
            Note(doc, sheet, new XYZ(box.Min.X + 25 / Mm, box.Min.Y + 82 / Mm, 0),
                "RASCUNHO DE ARRANJO / UNIDADE mm. Conferir representação, cortes e cotas. Não liberado para fabricação.", textType, width - 50);
            Note(doc, sheet, new XYZ(box.Min.X + 25 / Mm, box.Min.Y + 65 / Mm, 0),
                sources.Count + " elementos no escopo. Lista de referência e pendências no pacote JSON/CSV. Cálculo: Robot, quando aplicável. Fabricação: Advance Steel.", textType, width - 50);
            var points = sources.SelectMany(e => Corners(e.get_BoundingBox(null))).ToList();
            var center = new XYZ((points.Min(p => p.X) + points.Max(p => p.X)) / 2, (points.Min(p => p.Y) + points.Max(p => p.Y)) / 2,
                (points.Min(p => p.Z) + points.Max(p => p.Z)) / 2);
            var specs = new[] { (Name: "FRENTE", Normal: -XYZ.BasisY, Up: XYZ.BasisZ, Cut: false),
                (Name: "LATERAL", Normal: XYZ.BasisX, Up: XYZ.BasisZ, Cut: false),
                (Name: "TOPO", Normal: -XYZ.BasisZ, Up: XYZ.BasisY, Cut: false),
                (Name: "CORTE CENTRAL", Normal: -XYZ.BasisY, Up: XYZ.BasisZ, Cut: true) };
            for (int i = 0; i < specs.Length; i++)
            {
                var spec = specs[i]; XYZ right = spec.Up.CrossProduct(spec.Normal).Normalize();
                double w = points.Max(p => p.DotProduct(right)) - points.Min(p => p.DotProduct(right));
                double h = points.Max(p => p.DotProduct(spec.Up)) - points.Min(p => p.DotProduct(spec.Up));
                double need = Math.Max(w * Mm / (cellW - 65), h * Mm / (cellH - 65));
                int scale = new[] { 2, 5, 10, 20, 25, 50, 75, 100, 150, 200 }.FirstOrDefault(s => s >= need);
                if (scale == 0) throw new InvalidOperationException("O arranjo não cabe em uma folha com escala até 1:200. Divida o equipamento em pacotes.");
                double min = spec.Cut ? 0 : points.Min(p => (p - center).DotProduct(spec.Normal)) - 10 / Mm;
                double max = points.Max(p => (p - center).DotProduct(spec.Normal));
                var t = Transform.Identity; t.BasisX = right; t.BasisY = spec.Up; t.BasisZ = spec.Normal; t.Origin = center + spec.Normal * min;
                var local = points.Select(t.Inverse.OfPoint).ToList(); double margin = 13 * scale / Mm;
                var view = ViewSection.CreateSection(doc, sectionType.Id, new BoundingBoxXYZ { Transform = t,
                    Min = new XYZ(local.Min(p => p.X) - margin, local.Min(p => p.Y) - margin, 0),
                    Max = new XYZ(local.Max(p => p.X) + margin, local.Max(p => p.Y) + margin, Math.Max(20 / Mm, max - min + 10 / Mm)) });
                view.ViewTemplateId = ElementId.InvalidElementId; view.Name = "PAG FLUXO " + token + " - " + spec.Name;
                view.Scale = scale; view.DetailLevel = ViewDetailLevel.Fine; view.DisplayStyle = DisplayStyle.HLR;
                view.CropBoxVisible = false;
                foreach (var category in new[] { BuiltInCategory.OST_Levels, BuiltInCategory.OST_Grids, BuiltInCategory.OST_Sections, BuiltInCategory.OST_Viewers, BuiltInCategory.OST_Elev })
                { var id = new ElementId(category); if (view.CanCategoryBeHidden(id)) view.SetCategoryHidden(id, true); }
                view.IsolateElementsTemporary(sources.Select(e => e.Id).ToList()); view.ConvertTemporaryHideIsolateToPermanent(); doc.Regenerate();
                // O corte central não recebe cota global de componentes ocultos pela seção.
                if (!spec.Cut) Dimensions(doc, view, sources, points, report);
                double x = box.Min.X * Mm + 25 + (i % 2 + .5) * cellW;
                double y = box.Max.Y * Mm - 15 - (i / 2 + .5) * cellH;
                var vp = Viewport.Create(doc, sheet.Id, view.Id, new XYZ(x / Mm, y / Mm, 0)); doc.Regenerate();
                var outline = vp.GetBoxOutline();
                if ((outline.MaximumPoint.X - outline.MinimumPoint.X) * Mm > cellW - 5 || (outline.MaximumPoint.Y - outline.MinimumPoint.Y) * Mm > cellH - 18)
                    throw new InvalidOperationException("Vista " + spec.Name + " excedeu a célula da prancha; lote revertido.");
                vp.LabelOffset = new XYZ(0, -5 / Mm, 0); vp.LabelLineLength = Math.Min(100, cellW - 15) / Mm;
                report.ViewIds.Add(view.Id.Value);
            }
            report.Review.Add("Quatro vistas nativas criadas. TOPO é uma projeção horizontal por corte, não uma planta com faixa de vista configurada.");
            report.Review.Add("Corte central automático: confirmar se atravessa as interfaces relevantes. Chapas nativas precisam de inspeção visual de representação.");
        }
        static string RootFolder(Document doc)
        {
            if (doc == null || doc.IsFamilyDocument || doc.IsReadOnly || doc.IsModifiable) throw new InvalidOperationException("Abra um projeto editável, fora de uma transação.");
            if (string.IsNullOrEmpty(doc.PathName) || doc.IsModelInCloud || !Path.IsPathRooted(doc.PathName)) throw new InvalidOperationException("Esta versão do piloto requer um RVT salvo em pasta local.");
            return Path.Combine(Path.GetDirectoryName(doc.PathName), "APOIO DETALHAMENTO", "FLUXO_AUTOMATICO");
        }
        public static FlowReport Update(Document doc, long[] rootElementIds = null, bool generatePlateDetails = false)
        {
            string root = RootFolder(doc);
            var last = Read(doc.ProjectInformation);
            var scope = SelectScope(doc, rootElementIds, last); var sources = Resolve(doc, scope);
            var associations = AnalyticalToPhysicalAssociationManager.GetAnalyticalToPhysicalAssociationManager(doc);
            var report = new FlowReport { Document = doc.Title, SourcePath = doc.PathName, Scope = scope,
                Elements = sources.Select(e => Inventory(doc, e, associations)).ToList() };
            report.Fingerprint = FlowPolicy.Fingerprint(scope, report.Elements);
            var previous = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .Select(s => new { Sheet = s, Report = Read(s) }).Where(x => x.Report?.Scope.Key == scope.Key).ToList();
            var match = previous.FirstOrDefault(x => x.Report.Fingerprint == report.Fingerprint
                && x.Report.ViewIds.Count == 4 && x.Report.ViewIds.All(id => doc.GetElement(new ElementId(id)) is View));
            var prior = previous.OrderByDescending(x => x.Report.CreatedUtc, StringComparer.Ordinal).FirstOrDefault()?.Report;
            report.Changes = FlowPolicy.Compare(prior?.Elements ?? new List<FlowElement>(), report.Elements);
            report.Review = FlowPolicy.Review(report.Elements);
            if (match != null)
            { report.SheetId = match.Sheet.Id.Value; report.SheetNumber = match.Sheet.SheetNumber; report.ViewIds = match.Report.ViewIds;
                report.Review.AddRange(match.Report.Review); report.Reused = true; }
            if (prior != null && prior.Fingerprint != report.Fingerprint)
                report.Review.Add("A revisão anterior permanece no RVT, incluindo ajustes manuais. A nova prancha é um rascunho; reconciliar anotações antes de emitir.");
            Directory.CreateDirectory(root);
            report.Folder = Path.Combine(root, scope.Key, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(report.Folder);
            // Confirma escrita antes de abrir transações e mantém o resultado separado por execução.
            File.WriteAllText(Path.Combine(report.Folder, "estado.json"), "{\"status\":\"PREPARANDO\"}", Encoding.UTF8);
            using (var group = new TransactionGroup(doc, "PAG - atualizar projeto híbrido"))
            {
                group.Start();
                try
                {
                    var failures = new RollBackFailures();
                    using (var tx = new Transaction(doc, "PAG - arranjo e pacote de preparação"))
                    {
                        tx.Start(); tx.SetFailureHandlingOptions(tx.GetFailureHandlingOptions().SetFailuresPreprocessor(failures).SetClearAfterRollback(true));
                        if (!report.Reused) Drawings(doc, sources, report);
                        report.ModelState = "RASCUNHO_NO_DOCUMENTO - SALVAR_RVT_PARA_PERSISTIR";
                        Store(doc.ProjectInformation, report); Store(doc.GetElement(new ElementId(report.SheetId)), report);
                        if (tx.Commit() != TransactionStatus.Committed) throw new InvalidOperationException(string.Join("; ", failures.Messages));
                    }
                    if (generatePlateDetails)
                    {
                        var ids = report.Elements.Where(e => e.Plate).Select(e => e.ElementId).ToArray();
                        if (ids.Length == 0) throw new InvalidOperationException("Não há chapas nativas no escopo. Nenhuma busca global será executada.");
                        var details = AutoDetails.Generate(doc, ids);
                        if (details.Packages.Count == 0) throw new InvalidOperationException("Detalhes de chapas não gerados: " + string.Join("; ", details.Messages));
                        report.PlateDetailsReportFile = details.File;
                        report.Review.AddRange(details.Messages);
                    }
                    File.WriteAllText(Path.Combine(report.Folder, "manifesto.json"), JsonSerializer.Serialize(report, Json), Encoding.UTF8);
                    File.WriteAllText(Path.Combine(report.Folder, "lista-referencia.csv"), FlowPolicy.Csv(report.Elements), Encoding.UTF8);
                    File.WriteAllText(Path.Combine(report.Folder, "robot-preparacao.json"), JsonSerializer.Serialize(new {
                        status = "PREPARACAO_SEM_EXPORTACAO_SMXX", report.Scope, report.Fingerprint,
                        elements = report.Elements.Where(e => e.Structural),
                        checks = new[] { "Idealização, nós e conectividade", "Vínculos e liberações", "Seções e materiais", "Cargas e combinações", "Malha, estabilidade e resultados", "Revisão de cálculo e retorno aprovado" }
                    }, Json), Encoding.UTF8);
                    File.WriteAllText(Path.Combine(report.Folder, "advance-steel-preparacao.json"), JsonSerializer.Serialize(new {
                        status = "PREPARACAO_SEM_EXPORTACAO_SMLX", report.Scope, report.Fingerprint,
                        elements = report.Elements, preserveItemAsText = true, nativeConversionValidated = false
                    }, Json), Encoding.UTF8);
                    if (group.Assimilate() != TransactionStatus.Committed) throw new InvalidOperationException("O grupo de transações não foi confirmado.");
                }
                catch
                {
                    if (group.GetStatus() == TransactionStatus.Started) group.RollBack();
                    // Não deixar o pacote de uma transação revertida com aparência de resultado válido.
                    foreach (string name in new[] { "manifesto.json", "lista-referencia.csv", "robot-preparacao.json", "advance-steel-preparacao.json" })
                    { string path = Path.Combine(report.Folder, name); if (File.Exists(path)) File.Delete(path); }
                    File.WriteAllText(Path.Combine(report.Folder, "estado.json"), "{\"status\":\"FALHOU_REVERTIDO\"}", Encoding.UTF8); throw;
                }
            }
            File.WriteAllText(Path.Combine(report.Folder, "estado.json"), "{\"status\":\"RASCUNHO_GERADO_SALVAR_RVT\"}", Encoding.UTF8);
            report.Review = report.Review.Distinct().ToList(); return report;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class UpdateProjectCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData command, ref string message, ElementSet elements)
        {
            try
            {
                var ui = command.Application.ActiveUIDocument; if (ui == null) return Result.Cancelled;
                var ids = ui.Selection.GetElementIds().Select(id => id.Value).ToArray();
                var result = ProjectFlow.Update(ui.Document, ids);
                ui.ActiveView = (View)ui.Document.GetElement(new ElementId(result.SheetId));
                new TaskDialog("RVT RM 1.1 - Atualizar projeto") {
                    MainInstruction = result.Reused ? "Arranjo reaproveitado; pacote atualizado" : "Arranjo básico preparado para conferência",
                    MainContent = result.Elements.Count + " elementos. " + result.Changes.Count + " diferenças em relação ao pacote anterior.\n"
                        + "Folha " + result.SheetNumber + ". Salve o RVT para persistir a seleção e o resultado.\n"
                        + "Robot e Advance Steel: dados de preparação gerados; transferência nativa ainda pendente.",
                    ExpandedContent = string.Join("\n", result.Review) + "\n\nPacote: " + result.Folder,
                    CommonButtons = TaskDialogCommonButtons.Close }.Show(); return Result.Succeeded;
            }
            catch (Exception error) { /* 29/10/2026 (ensaio, item 2): sem message - o Revit repetia a mensagem */ TaskDialog.Show("RVT RM 1.1 - Atualizar projeto", error.Message); return Result.Cancelled; }
        }
    }
}
