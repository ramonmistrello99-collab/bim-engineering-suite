// BIM Engineering Suite / Revit 2025: rotinas de detalhamento na aba existente.
// A mesma API pública é usada pelos botões e pelo MCP, sem diálogos na execução em lote.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Wpf = System.Windows;
using Media = System.Windows.Media;
using Imaging = System.Windows.Media.Imaging;

namespace PAGold.RevitTools.Detalhamento
{
    public class App : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication application)
        {
            try { application.CreateRibbonTab(Ribbon.Tab); } catch (Autodesk.Revit.Exceptions.ArgumentException) { }
            var panel = application.GetRibbonPanels(Ribbon.Tab).FirstOrDefault(p => p.Name == Ribbon.Panel)
                ?? application.CreateRibbonPanel(Ribbon.Tab, Ribbon.Panel);
            Ribbon.Add(panel, typeof(App).Assembly.Location);
            return Result.Succeeded;
        }
        public Result OnShutdown(UIControlledApplication application) { return Result.Succeeded; }
    }

    public static class Ribbon
    {
        public const string Tab = "RVT RM 1.1", Panel = "Detalhamento";
        public static string Attach(UIApplication application, string assemblyPath)
        {
            var panel = application.GetRibbonPanels(Tab).FirstOrDefault(p => p.Name == Panel)
                ?? application.CreateRibbonPanel(Tab, Panel);
            Add(panel, assemblyPath);
            return string.Join(", ", panel.GetItems().Select(item => item.ItemText.Replace("\n", " ")));
        }
        public static void Add(RibbonPanel panel, string assemblyPath)
        {
            AddButton(panel, assemblyPath, "PAG_DT_Fluxo", "Atualizar\nprojeto", typeof(UpdateProjectCommand), "Selecione o equipamento uma vez. Prepara arranjo, corte, cotas gerais e pacote de dados para Robot e Advance Steel. Rascunho para conferência.");
            AddButton(panel, assemblyPath, "PAG_DT_GerarAuto", "Detalhar\nchapas", typeof(GenerateDetailsCommand), "Opcional: detalha apenas as chapas da seleção ou do equipamento salvo. Gera vistas, cotas e até três pranchas; não busca o projeto inteiro.");
            AddButton(panel, assemblyPath, "PAG_DT_Auditar", "Conferir\nfolha", typeof(AuditCommand), "Lista as vistas, escalas e detalhes sem cotas na folha ativa. Apenas consulta.");
            AddButton(panel, assemblyPath, "PAG_DT_Titulos", "Alinhar\ntítulos", typeof(TitlesCommand), "Selecione duas ou mais vistas na folha: alinha as bases dos títulos e a margem esquerda de cada título. Desfazer disponível.");
            AddButton(panel, assemblyPath, "PAG_DT_Enquadrar", "Enquadrar\nseleção", typeof(CropCommand), "Na vista de detalhe, selecione as peças. Ajusta o recorte com margem de 5 mm no papel, sem alterar as peças.");
            AddButton(panel, assemblyPath, "PAG_DT_Cotar", "Cotar\nseleção", typeof(DimensionsCommand), "Cria cotas gerais horizontal/vertical a partir de faces planas referenciáveis das peças selecionadas. Preserva cotas existentes e informa as direções sem referência válida.");
            AddButton(panel, assemblyPath, "PAG_DT_Ajuda", "Como\nusar", typeof(HelpCommand), "Modelar no Revit → Atualizar projeto → cálculo no Robot quando aplicável → fabricação no Advance Steel.");
        }
        static void AddButton(RibbonPanel panel, string path, string name, string label, Type command, string tooltip)
        {
            var button = panel.GetItems().OfType<PushButton>().FirstOrDefault(item => item.Name == name);
            if (button == null)
            {
                var data = new PushButtonData(name, label, path, command.FullName) { ToolTip = tooltip };
                data.AvailabilityClassName = typeof(ProjectAvailable).FullName;
                button = (PushButton)panel.AddItem(data);
            }
            button.AssemblyName = path;
            button.ClassName = command.FullName;
            button.ToolTip = tooltip;
            button.LongDescription = Description(name);
            button.Image = Icon(name, 16);
            button.LargeImage = Icon(name, 32);
        }
        static string Description(string name)
        {
            switch (name)
            {
                case "PAG_DT_Fluxo": return "PRÉVIA PARA PILOTO EM CÓPIA. Selecione equipamento, grupo ou conjunto na primeira execução; a seleção fica salva no RVT. PAG_Equipamento ou TAG comum permite encontrar novos componentes com o mesmo valor. Cria quatro vistas nativas, cotas gerais quando há referências válidas, uma folha de arranjo e JSON/CSV de preparação. Revisões anteriores e ajustes manuais permanecem. Não exporta SMXX/SMLX nem executa cálculo. Salve e confira o RVT antes de usar os dados.";
                case "PAG_DT_GerarAuto": return "Preencha MARCA PLACAS CONEX. nas chapas, por exemplo 01, 02, 03. Um clique gera vistas principal/lateral sem isométricas, isolamento, escala, cotas associativas aceitas, identificação dos furos, tabela de coordenadas e até 3 pranchas compactas com o carimbo do projeto. Peças repetidas idênticas compartilham o detalhe e a quantidade. Geometrias diferentes com o mesmo ITEM são separadas em variantes para conferência. Reexecute após modificar o modelo.";
                case "PAG_DT_Auditar": return "ONDE: na prancha.\nSELEÇÃO: nenhuma.\nLista nome, escala e quantidade de cotas de cada vista; marca as vistas 2D sem cotas. A conferência não altera o projeto.";
                case "PAG_DT_Titulos": return "ONDE: na prancha, com as vistas desativadas.\nSELEÇÃO: duas ou mais janelas de vista (viewports) da mesma linha, usando Ctrl.\nAlinha os títulos pela base mais baixa e posiciona cada título na margem esquerda da própria vista. Use Ctrl+Z para desfazer.";
                case "PAG_DT_Enquadrar": return "ONDE: dentro de uma planta, corte ou elevação.\nSELEÇÃO: a própria chapa no modelo; use Tab se selecionar o conjunto.\nAjusta o recorte com 5 mm de margem no papel, conforme a escala atual. Não oculta outras peças dentro do recorte. Se necessário, isole a chapa com os óculos do Revit.";
                case "PAG_DT_Cotar": return "ONDE: dentro de uma planta, corte ou elevação.\nSELEÇÃO: a própria chapa, de frente para a vista.\nCria largura e altura por referências de faces planas, afastadas 7 mm no papel. Preserve a escala escolhida antes de executar. Confira as cotas existentes: furos, raios e planificações precisam de detalhamento específico.";
                default: return "FLUXO AUTOMÁTICO: 1. Nomeie as chapas pelo ITEM. 2. Clique em Gerar detalhes. 3. Confira as folhas PAG e as observações. Os outros botões são ajustes opcionais. A IA pode executar e revisar a mesma rotina pelo MCP; o botão não transmite o modelo a serviços externos.";
            }
        }
        public static System.Windows.Media.ImageSource Icon(string name, int pixels) => PAGold.RM.Icones.PorBotao(name, pixels);   // RM_Icones.cs (24/10/2026)
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class HelpCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData command, ref string message, ElementSet elements)
        {
            new TaskDialog("RVT RM 1.1 — Como detalhar")
            {
                MainInstruction = "Modelar → Atualizar projeto → Calcular quando necessário → Fabricar",
                MainContent = "1. Modele no Revit. Identifique o equipamento e os ITEM existentes.\n\n"
                    + "2. Selecione o equipamento e clique em Atualizar projeto. Nas próximas vezes, sem seleção, o comando reutiliza o último escopo salvo. Grupos/conjuntos são expandidos novamente; TAG comum inclui novos componentes identificados.\n\n"
                    + "3. Confira o arranjo e o pacote. Use Detalhar chapas somente quando quiser esses detalhes também no Revit.\n\n"
                    + "4. Faça a análise estrutural no Robot quando aplicável; depois prepare a fabricação no Advance Steel.\n\n"
                    + "Esta prévia prepara dados; os vínculos nativos SMXX/SMLX ainda exigem validação. Salve o RVT para persistir os resultados.",
                ExpandedContent = "Chapas repetidas com a mesma geometria e ITEM compartilham o detalhe e sua quantidade. Se houver geometrias diferentes no mesmo ITEM, a rotina gera variantes e informa a divergência.\n\n"
                    + "As folhas manuais existentes são preservadas. Os comandos Enquadrar seleção, Cotar seleção e Alinhar títulos continuam disponíveis para ajustes opcionais.\n\n"
                    + "A rotina informa referências de cotas não aceitas e peças curvas cujo desenvolvimento ainda exige regra específica. Soldas, tolerâncias e critérios de fabricação não informados no modelo não são inventados.\n\n"
                    + "A IA pode acionar e revisar a geração pelo MCP. O botão funciona localmente, sem enviar o projeto a serviços externos.",
                CommonButtons = TaskDialogCommonButtons.Close
            }.Show();
            return Result.Succeeded;
        }
    }

    public class ProjectAvailable : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication application, CategorySet categories)
        { return application.ActiveUIDocument != null && !application.ActiveUIDocument.Document.IsFamilyDocument; }
    }

    public class Report
    {
        public int Created { get; set; }
        public int Changed { get; set; }
        public List<long> ElementIds { get; set; } = new List<long>();
        public List<string> Lines { get; set; } = new List<string>();
        public string ToText() { return string.Join("\n", Lines); }
    }

    // As rotinas novas não usam o supressor de avisos dos comandos de guarda-corpo.
    // Qualquer novo aviso/erro faz esta transação voltar integralmente.
    sealed class RollBackFailures : IFailuresPreprocessor
    {
        public readonly List<string> Messages = new List<string>();
        public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
        {
            foreach (var failure in accessor.GetFailureMessages())
                if (failure.GetSeverity() >= FailureSeverity.Warning) Messages.Add(failure.GetDescriptionText());
            return Messages.Count == 0 ? FailureProcessingResult.Continue : FailureProcessingResult.ProceedWithRollBack;
        }
    }

    public static class Operations
    {
        const double Mm = 304.8;
        static string F(double value) { return value.ToString("0.##", CultureInfo.GetCultureInfo("pt-BR")); }
        static void Project(Document document)
        {
            if (document == null || document.IsFamilyDocument) throw new InvalidOperationException("Abra um projeto do Revit.");
        }
        static void Transaction(Document document, string name, Action action)
        {
            var failures = new RollBackFailures();
            using (var transaction = new Transaction(document, name))
            {
                transaction.Start();
                transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions()
                    .SetFailuresPreprocessor(failures).SetClearAfterRollback(true));
                action();
                if (transaction.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException("A operação foi revertida. " + string.Join("; ", failures.Messages));
            }
        }
        static View Drawing(Document document, long viewId)
        {
            Project(document);
            var view = document.GetElement(new ElementId(viewId)) as View;
            if (view == null || view.IsTemplate || view is ViewSheet || view is View3D || view is ViewSchedule)
                throw new InvalidOperationException("Ative uma planta, corte, elevação ou vista de detalhe.");
            return view;
        }
        static List<Element> Selection(Document document, long[] ids)
        {
            if (ids == null || ids.Length == 0) throw new InvalidOperationException("Selecione as peças na vista antes de executar.");
            if (ids.Length > 25) throw new InvalidOperationException("Selecione no máximo 25 peças por lote.");
            var elements = ids.Distinct().Select(id => document.GetElement(new ElementId(id)))
                .Where(element => element != null && !(element is View) && !(element is ElementType)).ToList();
            if (elements.Count == 0) throw new InvalidOperationException("A seleção não contém peças válidas.");
            return elements;
        }

        public static Report Audit(Document document, long viewId)
        {
            Project(document);
            var active = document.GetElement(new ElementId(viewId)) as View;
            if (active == null) throw new InvalidOperationException("Vista não encontrada.");
            var views = active is ViewSheet sheet
                ? sheet.GetAllPlacedViews().Select(id => document.GetElement(id)).OfType<View>().OrderBy(v => v.Name).ToList()
                : new List<View> { active };
            var report = new Report();
            report.Lines.Add(document.Title + " / " + (active is ViewSheet s ? "Folha " + s.SheetNumber : active.Name));
            foreach (var view in views.Where(v => !(v is ViewSchedule) && v.ViewType != ViewType.Legend))
            {
                int count = new FilteredElementCollector(document, view.Id).OfClass(typeof(Dimension)).GetElementCount();
                string note = count == 0 && !(view is View3D) ? " — SEM COTAS" : "";
                report.Lines.Add(view.Name + " | 1:" + view.Scale + " | " + count + " cotas" + note);
                if (count == 0 && !(view is View3D)) report.ElementIds.Add(view.Id.Value);
            }
            report.Lines.Add("Conferência de presença de cotas; não valida a completude do detalhamento de fabricação.");
            return report;
        }

        public static Report AlignTitles(Document document, long[] viewportIds)
        {
            Project(document);
            var viewports = (viewportIds ?? new long[0]).Distinct()
                .Select(id => document.GetElement(new ElementId(id))).OfType<Viewport>().ToList();
            if (viewports.Count < 2) throw new InvalidOperationException("Selecione duas ou mais vistas na mesma folha.");
            if (viewports.Select(v => v.SheetId.Value).Distinct().Count() != 1)
                throw new InvalidOperationException("As vistas precisam pertencer à mesma folha.");
            var labels = viewports.Select(v => new { Viewport = v, Label = v.GetLabelOutline(), Box = v.GetBoxOutline() })
                .Where(item => item.Label.MinimumPoint.X < item.Label.MaximumPoint.X
                    && Math.Abs(item.Label.MinimumPoint.X) < 10000).ToList();
            if (labels.Count < 2) throw new InvalidOperationException("As vistas selecionadas não têm títulos visíveis suficientes.");
            double baseline = labels.Min(item => item.Label.MinimumPoint.Y);
            var report = new Report();
            Transaction(document, "PAG - alinhar títulos das vistas selecionadas", () => {
                foreach (var item in labels)
                {
                    XYZ delta = new XYZ(item.Box.MinimumPoint.X - item.Label.MinimumPoint.X,
                        baseline - item.Label.MinimumPoint.Y, 0);
                    if (delta.GetLength() < 0.000001) continue;
                    item.Viewport.LabelOffset += delta;
                    report.ElementIds.Add(item.Viewport.Id.Value);
                    report.Changed++;
                }
            });
            report.Lines.Add(report.Changed + " títulos alinhados. Posições e escalas das vistas preservadas.");
            return report;
        }

        static List<XYZ> Corners(BoundingBoxXYZ box)
        {
            var result = new List<XYZ>();
            for (int x = 0; x < 2; x++) for (int y = 0; y < 2; y++) for (int z = 0; z < 2; z++)
                result.Add(box.Transform.OfPoint(new XYZ(x == 0 ? box.Min.X : box.Max.X,
                    y == 0 ? box.Min.Y : box.Max.Y, z == 0 ? box.Min.Z : box.Max.Z)));
            return result;
        }
        public static Report Crop(Document document, long viewId, long[] elementIds)
        {
            var view = Drawing(document, viewId);
            if (view.ViewType == ViewType.DraftingView || view.ViewType == ViewType.Legend)
                throw new InvalidOperationException("O enquadramento é para vistas do modelo.");
            var elements = Selection(document, elementIds);
            var crop = view.CropBox;
            if (crop == null) throw new InvalidOperationException("Esta vista não oferece recorte.");
            var inverse = crop.Transform.Inverse;
            var points = elements.Select(element => element.get_BoundingBox(view)).Where(box => box != null)
                .SelectMany(Corners).Select(point => inverse.OfPoint(point)).ToList();
            if (points.Count == 0) throw new InvalidOperationException("Não foi possível obter os limites das peças selecionadas.");
            double margin = 5.0 * view.Scale / Mm;
            Transaction(document, "PAG - enquadrar peças selecionadas", () => {
                crop.Min = new XYZ(points.Min(p => p.X) - margin, points.Min(p => p.Y) - margin,
                    Math.Min(crop.Min.Z, points.Min(p => p.Z) - margin));
                crop.Max = new XYZ(points.Max(p => p.X) + margin, points.Max(p => p.Y) + margin,
                    Math.Max(crop.Max.Z, points.Max(p => p.Z) + margin));
                view.CropBox = crop;
                view.CropBoxActive = true;
                view.CropBoxVisible = false;
            });
            return new Report { Changed = 1, ElementIds = new List<long> { viewId },
                Lines = new List<string> { view.Name + ": recorte ajustado com margem de 5 mm no papel." } };
        }

        sealed class FaceReference
        {
            public Reference Reference;
            public XYZ Point, Normal;
        }
        static void Faces(GeometryElement geometry, Transform transform, List<FaceReference> result)
        {
            if (geometry == null) return;
            foreach (GeometryObject item in geometry)
            {
                if (item is Solid solid && solid.Volume > 0.000000001)
                    foreach (Face face in solid.Faces)
                        if (face is PlanarFace planar && planar.Reference != null)
                            result.Add(new FaceReference { Reference = planar.Reference,
                                Point = transform.OfPoint(planar.Origin), Normal = transform.OfVector(planar.FaceNormal).Normalize() });
                if (item is GeometryInstance instance)
                    Faces(instance.GetSymbolGeometry(), transform.Multiply(instance.Transform), result);
            }
        }
        static List<FaceReference> Faces(Element element, View view)
        {
            var result = new List<FaceReference>();
            Faces(element.get_Geometry(new Options { View = view, ComputeReferences = true, IncludeNonVisibleObjects = false }),
                Transform.Identity, result);
            return result;
        }
        static List<FaceReference> Pair(List<FaceReference> faces, XYZ axis)
        {
            var candidates = faces.Where(face => Math.Abs(face.Normal.DotProduct(axis)) > 0.9999)
                .OrderBy(face => face.Point.DotProduct(axis)).ToList();
            if (candidates.Count < 2) return new List<FaceReference>();
            var first = candidates.First(); var last = candidates.Last();
            if (Math.Abs((last.Point - first.Point).DotProduct(axis)) < 0.1 / Mm) return new List<FaceReference>();
            return new List<FaceReference> { first, last };
        }
        public static Report PreviewDimensions(Document document, long viewId, long[] elementIds)
        {
            var view = Drawing(document, viewId);
            var report = new Report();
            foreach (var element in Selection(document, elementIds))
            {
                var faces = Faces(element, view);
                foreach (var direction in new[] { new { Name = "horizontal", Axis = view.RightDirection }, new { Name = "vertical", Axis = view.UpDirection } })
                {
                    var pair = Pair(faces, direction.Axis);
                    report.Lines.Add("Peça " + element.Id.Value + ", " + direction.Name + ": " + (pair.Count == 2
                        ? F(Math.Abs((pair[1].Point - pair[0].Point).DotProduct(direction.Axis)) * Mm) + " mm (faces referenciáveis)"
                        : "sem par de faces planas compatíveis"));
                }
            }
            return report;
        }
        public static Report Dimension(Document document, long viewId, long[] elementIds)
        {
            var view = Drawing(document, viewId);
            var elements = Selection(document, elementIds);
            var dimensionType = new FilteredElementCollector(document).OfClass(typeof(DimensionType)).Cast<DimensionType>()
                .Where(type => type.StyleType == DimensionStyleType.Linear)
                .OrderByDescending(type => type.Name == "Linear com centro - 2mm")
                .ThenBy(type => type.Name).FirstOrDefault();
            if (dimensionType == null) throw new InvalidOperationException("O projeto precisa de um estilo de cota linear.");
            var existing = new FilteredElementCollector(document, view.Id).OfClass(typeof(Dimension)).Cast<Dimension>().ToList();
            var report = new Report();
            // Guardar o referencial antes de criar anotações; não reutilizar objetos de geometria após Regenerate.
            XYZ origin = new XYZ(view.Origin.X, view.Origin.Y, view.Origin.Z);
            XYZ right = new XYZ(view.RightDirection.X, view.RightDirection.Y, view.RightDirection.Z);
            XYZ up = new XYZ(view.UpDirection.X, view.UpDirection.Y, view.UpDirection.Z);
            Transaction(document, "PAG - cotas gerais das peças selecionadas", () => {
                foreach (var element in elements)
                {
                    var box = element.get_BoundingBox(view);
                    if (box == null) { report.Lines.Add("Peça " + element.Id.Value + ": sem limites na vista."); continue; }
                    var points = Corners(box);
                    double minX = points.Min(p => (p - origin).DotProduct(right));
                    double maxX = points.Max(p => (p - origin).DotProduct(right));
                    double minY = points.Min(p => (p - origin).DotProduct(up));
                    double maxY = points.Max(p => (p - origin).DotProduct(up));
                    double gap = 7.0 * view.Scale / Mm;
                    for (int axisIndex = 0; axisIndex < 2; axisIndex++)
                    {
                        var axis = axisIndex == 0 ? right : up;
                        var pair = Pair(Faces(element, view), axis);
                        string direction = axisIndex == 0 ? "horizontal" : "vertical";
                        if (pair.Count != 2) { report.Lines.Add("Peça " + element.Id.Value + ", " + direction + ": sem referências compatíveis."); continue; }
                        bool present = existing.Any(dimension => dimension.Value.HasValue && dimension.Value > 0 && dimension.Curve is Line line &&
                            Math.Abs(line.Direction.DotProduct(axis)) > 0.9999 &&
                            dimension.References.Cast<Reference>().Any(reference => reference.ElementId == element.Id));
                        if (present) { report.Lines.Add("Peça " + element.Id.Value + ", " + direction + ": cota existente preservada."); continue; }
                        XYZ start = origin + right * (minX - gap) + up * (minY - gap);
                        XYZ end = axisIndex == 0
                            ? start + right * (maxX - minX + 2 * gap)
                            : start + up * (maxY - minY + 2 * gap);
                        var references = new ReferenceArray(); references.Append(pair[0].Reference); references.Append(pair[1].Reference);
                        var created = document.Create.NewDimension(view, Line.CreateBound(start, end), references, dimensionType);
                        if (created == null) throw new InvalidOperationException("O Revit não criou a cota da peça " + element.Id.Value + ".");
                        double expected = Math.Abs((pair[1].Point - pair[0].Point).DotProduct(axis));
                        document.Regenerate();
                        if (!created.Value.HasValue || created.Value <= 0 || Math.Abs(created.Value.Value - expected) > 0.1 / Mm)
                            throw new InvalidOperationException("O Revit não manteve referências válidas na cota " + direction + ". Operação revertida.");
                        report.Created++; report.ElementIds.Add(created.Id.Value); existing.Add(created);
                        report.Lines.Add("Peça " + element.Id.Value + ", " + direction + ": cota associativa criada.");
                    }
                }
            });
            report.Lines.Insert(0, report.Created + " cotas gerais criadas em " + view.Name + ". Estilo: " + dimensionType.Name + ".");
            report.Lines.Add("Furos, raios, soldas e planificações exigem detalhamento específico.");
            return report;
        }
    }

    static class CommandUi
    {
        public static Result Run(ExternalCommandData command, ref string message, Func<UIDocument, Report> operation)
        {
            try
            {
                var uiDocument = command.Application.ActiveUIDocument;
                if (uiDocument == null) return Result.Cancelled;
                var report = operation(uiDocument);
                new TaskDialog("BIM Engineering Suite — Detalhamento") { MainInstruction = "Resultado", MainContent = report.ToText() }.Show();
                return Result.Succeeded;
            }
            catch (Exception error) { /* 29/10/2026 (ensaio, item 2): sem message - o Revit repetia a mensagem ("Solucionar primeiro erro") */ TaskDialog.Show("BIM Engineering Suite — Detalhamento", error.Message); return Result.Cancelled; }
        }
        public static long[] Ids(UIDocument document) { return document.Selection.GetElementIds().Select(id => id.Value).ToArray(); }
    }
    [Transaction(TransactionMode.Manual)]
    public class AuditCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData c, ref string message, ElementSet elements)
        { return CommandUi.Run(c, ref message, ui => Operations.Audit(ui.Document, ui.ActiveView.Id.Value)); }
    }
    [Transaction(TransactionMode.Manual)]
    public class TitlesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData c, ref string message, ElementSet elements)
        { return CommandUi.Run(c, ref message, ui => Operations.AlignTitles(ui.Document, CommandUi.Ids(ui))); }
    }
    [Transaction(TransactionMode.Manual)]
    public class CropCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData c, ref string message, ElementSet elements)
        { return CommandUi.Run(c, ref message, ui => Operations.Crop(ui.Document, ui.ActiveView.Id.Value, CommandUi.Ids(ui))); }
    }
    [Transaction(TransactionMode.Manual)]
    public class DimensionsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData c, ref string message, ElementSet elements)
        { return CommandUi.Run(c, ref message, ui => Operations.Dimension(ui.Document, ui.ActiveView.Id.Value, CommandUi.Ids(ui))); }
    }
}
