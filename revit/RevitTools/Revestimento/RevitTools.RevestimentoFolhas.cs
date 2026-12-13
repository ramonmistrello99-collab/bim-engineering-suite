// R-REVESTIMENTO, folhas (11/12/2026, pedido do dono): "Folhas do revestimento" gera as folhas A1 do revestimento de várias chapas
// (montagens com título e escala, várias por folha; corte de todas as formas; chapas base, várias por folha). Origem, de uma face:
//   MONTAGEM - vista de frente da face (corte paralelo à chapa) com a marca nativa de cada placa e as notas;
//   CORTE    - cada forma (RV-395, RV-195, RV-Rnn) desenhada e cotada numa vista de desenho, com marca, quantidade e tabela de peso.
// As peças são recalculadas da face com os valores gravados (revestimento.txt) e conferidas, placa a placa, com as marcas do modelo
// (mesma ordem de criação do "Revestimento de desgaste"). Rodar de novo na mesma face refaz as duas folhas com o mesmo número.
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace PAGold.RevitTools
{
    [Transaction(TransactionMode.Manual)]
    public class CmdRevestimentoFolhas : IExternalCommand
    {
        const string T = "Folhas do revestimento";
        const string COMO = "Selecione chapas com revestimento (ou placas geradas pelo botão 'Revestimento de desgaste') e rode de novo.";
        const double PE = Nucleo.PE;
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els) => Ui.Executa(T, COMO, () => Corpo(c));

        static string Com(Element e) => e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "";
        static bool EhPlaca(Element e) => e.Category != null && e.Category.Id.Value == (long)BuiltInCategory.OST_StructConnectionPlates;
        // etiqueta gravada pelo "Revestimento de desgaste" em cada placa: PAGREV:<UniqueId da chapa base>:nx,ny,nz (uma por face revestida)
        static string Etq(Element e) { var s = Com(e); int i = s.IndexOf("PAGREV:"); return i < 0 ? null : s.Substring(i); }
        static string BaseDe(string etq) { var p = etq.Split(':'); return p.Length == 3 ? p[1] : null; }
        static List<Element> PlacasRev(Document doc) => new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructConnectionPlates).WhereElementIsNotElementType().Where(e => Etq(e) != null).ToList();
        class FiltroPlaca : ISelectionFilter
        {
            readonly HashSet<string> bases; public FiltroPlaca(HashSet<string> b) { bases = b; }
            public bool AllowElement(Element e) => EhPlaca(e) && (Etq(e) != null || bases.Contains(e.UniqueId));
            public bool AllowReference(Reference r, XYZ p) => false;
        }
        static XYZ Mm(double x, double y) => new XYZ(x / PE, y / PE, 0);

        static Result Corpo(ExternalCommandData c)
        {
            var uidoc = c.Application.ActiveUIDocument; var doc = uidoc.Document;
            // dono 11/12/2026: várias chapas de uma vez (seleção feita antes ou escolhida agora; chapa base ou placa do revestimento)
            var filtro = new FiltroPlaca(new HashSet<string>(PlacasRev(doc).Select(e => BaseDe(Etq(e))).Where(x => x != null)));
            var sel = uidoc.Selection.GetElementIds().Select(doc.GetElement).Where(e => e != null && filtro.AllowElement(e)).ToList();
            if (sel.Count == 0)
            {
                try { sel = uidoc.Selection.PickObjects(ObjectType.Element, filtro, "Selecione as chapas com revestimento (ou placas dele) e clique em Concluir. Esc cancela.").Select(r => doc.GetElement(r)).ToList(); }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                catch (Exception ex) { Ui.Aviso(T, Mensagens.FalhaEscolha("nas chapas com revestimento", COMO, ex.Message)); return Result.Cancelled; }
                if (sel.Count == 0) return Result.Cancelled;
            }
            // o Revit não apaga a vista ativa: saindo de uma folha/vista do revestimento que vai ser refeita, vai para outra vista
            var ativa = uidoc.ActiveView;
            if (ativa.Name.StartsWith("REVESTIMENTO") || (ativa is ViewSheet vs0 && vs0.Name.StartsWith("REVESTIMENTO DE DESGASTE")))
            {
                var outra = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Id != ativa.Id && !x.Name.StartsWith("REVESTIMENTO") && (x.ViewType == ViewType.ThreeD || x.ViewType == ViewType.FloorPlan));
                if (outra != null) uidoc.ActiveView = outra;
            }
            var car = CarimboUi.Pede(T); if (car == null) return Result.Cancelled;
            var r = Gera(doc, sel, car);
            if (r.Erro != null) { Ui.Aviso(T, r.Erro + " Nada foi alterado."); return Result.Cancelled; }
            uidoc.ActiveView = r.Folha;
            Ui.Relatorio(T, r.Resumo, r.Linhas, r.Avisos);
            return Result.Succeeded;
        }

        // carimbo escolhido pelo dono (11/12/2026); as posições abaixo são da família (mm, origem do carimbo)
        const string CarimboTub = "FOLHA A1 BIM Engineering Suite - TUBULAÇÕES";
        public sealed class Saida { public string Erro, Resumo; public ViewSheet Folha; public List<string> Linhas = new List<string>(); public IEnumerable<string> Avisos; }

        sealed class Face
        {
            public Element Base; public string Etq, MarcaBase = ""; public FacePlana Fp; public XYZ U, V;
            public List<P2> Plano; public List<PecaRev> Pecas; public List<Element> Placas; public List<string> Marcas; public int Furos; public double Kg;
            public XYZ Mundo(P2 p) => Fp.Org + U * (p.U / PE) + V * (p.V / PE);
        }

        /// <summary>Gera as folhas do revestimento das chapas dadas, sem janelas (também usado pelos ensaios por script).</summary>
        public static Saida Gera(Document doc, Element placa) => Gera(doc, new List<Element> { placa }, new Carimbo());
        public static Saida Gera(Document doc, Element placa, Carimbo car) => Gera(doc, new List<Element> { placa }, car);
        /// <summary>Várias chapas (ou placas do revestimento delas) numa leva: folhas de MONTAGEM com várias vistas (título e escala),
        /// CORTE DAS PLACAS de todas as formas do conjunto (quantas folhas precisar) e CHAPA BASE com várias chapas por folha.</summary>
        public static Saida Gera(Document doc, IList<Element> escolhidas, Carimbo car)
        {
            car = car ?? new Carimbo();
            var saida = new Saida();
            Saida Erro(string s) { saida.Erro = s; return saida; }
            if (!SteelApi.Carrega()) return Erro("O Revit Steel (Advance Steel Extension / Steel Connections) não está carregado neste Revit.");
            var todasPlacas = PlacasRev(doc);
            var etqs = new List<string>();
            foreach (var e in escolhidas)
            {
                var et = Etq(e);
                foreach (var x in et != null ? new List<string> { et } : todasPlacas.Select(Etq).Where(q => BaseDe(q) == e.UniqueId).Distinct().ToList()) if (!etqs.Contains(x)) etqs.Add(x);
            }
            if (etqs.Count == 0) return Erro("Nenhuma das chapas escolhidas tem revestimento gerado pelo botão 'Revestimento de desgaste'.");

            var cfg = RevestimentoUi.Ultima();
            string Tipo(string m) => m.StartsWith("RV-R") || m.StartsWith("RV-SP") ? "R" : m;
            var faces = new List<Face>(); List<EncontrosRev.Item> modelo = null;
            foreach (var etq in etqs)
            {
                var partes = etq.Split(':'); var nn = partes.Length == 3 ? partes[2].Split(',') : new string[0];
                var baseEl = partes.Length == 3 ? doc.GetElement(partes[1]) : null;
                if (baseEl == null || nn.Length != 3) return Erro("A chapa onde um dos revestimentos escolhidos foi gerado não está mais no modelo.");
                string qual = "da chapa id " + baseEl.Id.Value;
                var n = new XYZ(double.Parse(nn[0], Nucleo.CI), double.Parse(nn[1], Nucleo.CI), double.Parse(nn[2], Nucleo.CI)).Normalize();
                var fp = SteelApi.FaceDe(doc, baseEl, n * 1e5);   // ponto bem à frente do lado do revestimento
                if (fp == null || fp.N.DotProduct(n) < 0.99) return Erro("Não consegui ler a face " + qual + " no Revit Steel. Espere o Revit Steel terminar de calcular e rode de novo.");
                var it = EncontrosRev.De(fp, etq); XYZ u = it.U, v = it.V; var plano = it.Plano;
                // mesmo recorte do "Revestimento de desgaste" no encontro com as outras faces revestidas (dono 11/12/2026)
                var pecas = Revestimento.Distribui(Encontro.Efetivo(it.R, (modelo = modelo ?? EncontrosRev.DoModelo(doc, null)).Select(m => m.R), cfg), cfg, out int _);
                var proprias = Revestimento.Marcas(pecas, cfg);
                var placas = todasPlacas.Where(e => Etq(e) == etq).OrderBy(e => e.Id.Value).ToList();
                // a marca do modelo pode ter sido renumerada numa leva com outras chapas: confere o tipo (inteira de cada tamanho / recorte)
                int difere = placas.Count != pecas.Count ? -1 : Enumerable.Range(0, pecas.Count).Count(i => Tipo((placas[i].get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "").Trim()) != Tipo(proprias[i]));
                if (difere != 0)
                    return Erro("O revestimento " + qual + " no modelo (" + placas.Count + " placas) não bate com o cálculo pelos valores atuais da janela do revestimento (" + pecas.Count + " placas" + (difere > 0 ? ", " + difere + " marca(s) diferente(s)" : "") + "): os valores mudaram ou as placas foram editadas. Rode 'Revestimento de desgaste' de novo nessa face e depois as folhas.");
                faces.Add(new Face { Base = baseEl, Etq = etq, Fp = fp, U = u, V = v, Plano = plano, Pecas = pecas, Placas = placas, Furos = pecas.Sum(p => p.Furos.Count), Kg = pecas.Sum(p => p.Area) * cfg.Espessura * 7.85e-6 });
            }
            string MarcaDe(Element e) => (e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "").Trim();
            faces = faces.OrderBy(f => MarcaDe(f.Base).Length == 0 ? 1 : 0).ThenBy(f => MarcaDe(f.Base), StringComparer.Ordinal).ThenBy(f => f.Base.Id.Value).ThenBy(f => f.Etq, StringComparer.Ordinal).ToList();
            // marcas do conjunto: recortes iguais em chapas diferentes têm a mesma marca, e marcas diferentes nunca se repetem
            var todasPecas = faces.SelectMany(f => f.Pecas).ToList();
            var gm = Revestimento.Marcas(todasPecas, cfg);
            { int k0 = 0; foreach (var f in faces) { f.Marcas = gm.GetRange(k0, f.Pecas.Count); k0 += f.Pecas.Count; } }
            var formas = RevFolhas.Formas(todasPecas, gm, cfg);
            int furos = faces.Sum(f => f.Furos); double kg = formas.Sum(f => f.Kg * f.Qtd);
            string esp = Math.Abs(cfg.Espessura - 19.05) < 0.01 ? "19,05 mm (3/4\")" : cfg.Espessura.ToString("0.##") + " mm";
            string paraf = Math.Abs(cfg.Parafuso - 19.05) < 0.01 ? "3/4\"" : cfg.Parafuso.ToString("0.#") + " mm";

            var tb = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsElementType().Cast<FamilySymbol>()
                .OrderBy(s => s.FamilyName == CarimboTub ? 0 : 1).ThenBy(s => s.FamilyName.Contains("A1") ? 0 : 1).ThenBy(s => s.FamilyName.Contains("PADR") && s.FamilyName.Contains("P.A") ? 0 : 1).FirstOrDefault();   // dono 11/12: carimbo TUBULAÇÕES
            if (tb == null) return Erro("O projeto não tem nenhuma família de carimbo (folha). Carregue a FOLHA A1 PADRÃO BIM Engineering Suite e rode de novo.");

            var linhas = saida.Linhas;
            using (var t = new Transaction(doc, T))
            {
                t.Start(); var av = Nucleo.SemAvisos(t);
                if (!tb.IsActive) tb.Activate();
                // rodar de novo: as vistas levam os ids das chapas no fim do nome, "(id1,id2)"; apaga as destas chapas e as folhas delas,
                // reaproveitando os números. Folha que também tem chapa fora da seleção: recusa (refazer só parte dela a deixaria pela metade).
                var ids = new HashSet<long>(faces.Select(f => f.Base.Id.Value));
                HashSet<long> IdsDoNome(string nome)
                {
                    var r0 = new HashSet<long>(); int a = nome.LastIndexOf('('), b = nome.LastIndexOf(')');
                    if (a >= 0 && b > a) foreach (var p in nome.Substring(a + 1, b - a - 1).Split(',')) if (long.TryParse(p.Trim(), out long i)) r0.Add(i);
                    return r0;
                }
                var revViews = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && !(x is ViewSheet) && x.Name.StartsWith("REVESTIMENTO - ") && !x.Name.Contains("DONO")).ToList();
                var vps = new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().ToList();
                var velhas = revViews.Where(x => IdsDoNome(x.Name).Overlaps(ids)).ToList();
                var folhasVelhas = velhas.SelectMany(x => vps.Where(p => p.ViewId == x.Id)).Select(p => p.SheetId).Distinct().ToList();
                var juntas = vps.Where(p => folhasVelhas.Contains(p.SheetId)).Select(p => revViews.FirstOrDefault(x => x.Id == p.ViewId)).Where(x => x != null).ToList();
                var faltam = juntas.SelectMany(x => IdsDoNome(x.Name)).Where(i => !ids.Contains(i)).Distinct().ToList();
                if (faltam.Count > 0)
                {
                    t.RollBack();
                    return Erro("As folhas " + string.Join(", ", folhasVelhas.Select(i => ((ViewSheet)doc.GetElement(i)).SheetNumber)) + " também têm o revestimento de outras chapas (id " + string.Join(", ", faltam) + "): selecione-as junto para refazer essas folhas.");
                }
                velhas = velhas.Union(juntas).ToList();
                if (folhasVelhas.Contains(doc.ActiveView.Id) || velhas.Any(x => x.Id == doc.ActiveView.Id)) { t.RollBack(); return Erro("A folha ou vista do revestimento que vai ser refeita está aberta na tela: abra outra vista e rode de novo."); }
                var numsVelhos = folhasVelhas.Select(i => ((ViewSheet)doc.GetElement(i)).SheetNumber).OrderBy(s => s, StringComparer.Ordinal).ToList();
                var usados = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Select(s => s.SheetNumber));
                if (velhas.Count > 0) { doc.Delete(folhasVelhas.Concat(velhas.Select(x => x.Id)).ToList()); doc.Regenerate(); linhas.Add("Folhas e vistas anteriores destas chapas refeitas (" + numsVelhos.Count + " folha(s), números reaproveitados)."); }
                var livres = new Queue<string>(numsVelhos);
                string Num() { if (livres.Count > 0) return livres.Dequeue(); int k = usados.Select(s => int.TryParse(s, out int i) ? i : 0).DefaultIfEmpty(0).Max() + 1; var s1 = k.ToString("00"); usados.Add(s1); return s1; }

                // marca da chapa base (dono 11/12/2026: saber em que chapa vai cada montagem); vazia = primeira "CH-nn" livre, gravada nela
                var marcasModelo = new HashSet<string>(new FilteredElementCollector(doc).WhereElementIsNotElementType().Select(e => e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString()).Where(m => !string.IsNullOrEmpty(m)));
                foreach (var f in faces)
                {
                    var pM = f.Base.get_Parameter(BuiltInParameter.ALL_MODEL_MARK); f.MarcaBase = MarcaDe(f.Base);
                    if (f.MarcaBase.Length > 0) continue;
                    int k = 1; while (marcasModelo.Contains("CH-" + k.ToString("00"))) k++;
                    f.MarcaBase = "CH-" + k.ToString("00"); marcasModelo.Add(f.MarcaBase);
                    if (pM != null && !pM.IsReadOnly) { pM.Set(f.MarcaBase); linhas.Add("A chapa base (id " + f.Base.Id.Value + ") estava sem marca: recebeu " + f.MarcaBase + "."); }
                }
                int remarcadas = 0;
                foreach (var f in faces)
                    for (int i = 0; i < f.Placas.Count; i++)
                    { var pm = f.Placas[i].get_Parameter(BuiltInParameter.ALL_MODEL_MARK); if (pm != null && !pm.IsReadOnly && (pm.AsString() ?? "").Trim() != f.Marcas[i]) { pm.Set(f.Marcas[i]); remarcadas++; } }
                if (remarcadas > 0) linhas.Add(remarcadas + " placa(s) do revestimento remarcada(s) para valer no conjunto (recortes iguais em chapas diferentes = mesma marca).");

                var txt = new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>()
                    .OrderBy(x => x.Name.Contains("Romans 2.5") ? 0 : x.Name.Contains("2.5") ? 1 : 2).First().Id;
                var cota = new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().Where(d => d.StyleType == DimensionStyleType.Linear)
                    .OrderBy(d => d.Name.Contains("com centro") && d.Name.Contains("1.8") ? 0 : d.Name.Contains("PRETO") ? 1 : d.Name.Contains("2 mm") ? 2 : 3).FirstOrDefault();   // dono 11/12: "Linear com centro - 1.8mm"
                var estilos = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines).SubCategories.Cast<Category>().ToList();
                GraphicsStyle Estilo(params string[] nomes) => nomes.Select(nm => estilos.FirstOrDefault(k => k.Name.IndexOf(nm, StringComparison.OrdinalIgnoreCase) >= 0)).FirstOrDefault(k => k != null)?.GetGraphicsStyle(GraphicsStyleType.Projection);
                // <Linhas invisíveis> não vem nas subcategorias de Linhas: categoria própria (OST_InvisibleLines), senão pelo nome do estilo gráfico
                var stInv = Category.GetCategory(doc, BuiltInCategory.OST_InvisibleLines)?.GetGraphicsStyle(GraphicsStyleType.Projection)
                    ?? new FilteredElementCollector(doc).OfClass(typeof(GraphicsStyle)).Cast<GraphicsStyle>().FirstOrDefault(g => g.Name.IndexOf("invis", StringComparison.OrdinalIgnoreCase) >= 0); var stCentro = Estilo("centro", "Center"); var stLarga = Estilo("Linhas largas", "Wide Lines", "Linhas médias", "Medium Lines");

                var folhaPeca = new Dictionary<long, string>();
                ViewSheet Folha(string num, string nome, string peca)
                {
                    var s = ViewSheet.Create(doc, tb.Id); s.SheetNumber = num; s.Name = nome;
                    foreach (var bp in new[] { BuiltInParameter.SHEET_DRAWN_BY, BuiltInParameter.SHEET_CHECKED_BY, BuiltInParameter.SHEET_APPROVED_BY, BuiltInParameter.SHEET_DESIGNED_BY })
                    { var pr = s.get_Parameter(bp); if (pr != null && !pr.IsReadOnly) pr.Set("RAM"); }   // carimbo: RAM nos três (dono 27/11/2026)
                    s.get_Parameter(BuiltInParameter.SHEET_ISSUE_DATE)?.Set(DateTime.Today.ToString("dd/MM/yyyy"));
                    folhaPeca[s.Id.Value] = peca;
                    return s;
                }
                // textos do carimbo só nestas folhas (dono 11/12/2026): título, nº BIM Engineering Suite, revisão e nº peça por cima dos rótulos
                // que vêm das Informações do Projeto (fundo opaco), e a 1ª linha do quadro de revisões
                var tiposCarimbo = new Dictionary<double, ElementId>();
                ElementId TipoCarimbo(double mm)
                {
                    if (tiposCarimbo.TryGetValue(mm, out var id0)) return id0;
                    string nm = "PAG Carimbo " + mm.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "mm (opaco)";
                    var tt = new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>().FirstOrDefault(x => x.Name == nm)
                        ?? (TextNoteType)((TextNoteType)doc.GetElement(txt)).Duplicate(nm);
                    tt.get_Parameter(BuiltInParameter.TEXT_SIZE)?.Set(mm / PE); tt.get_Parameter(BuiltInParameter.TEXT_BACKGROUND)?.Set(0); tt.get_Parameter(BuiltInParameter.TEXT_WIDTH_SCALE)?.Set(0.85);
                    return tiposCarimbo[mm] = tt.Id;
                }
                void Carimbar(ViewSheet s)
                {
                    var tbi = new FilteredElementCollector(doc, s.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).FirstElement() as FamilyInstance;
                    if (tbi == null || tbi.Symbol.FamilyName != CarimboTub) return;
                    tbi.LookupParameter("Tamanho da folha")?.Set("A1");
                    var o = (tbi.Location as LocationPoint)?.Point ?? XYZ.Zero;
                    void Tx(double x, double y, string v, double largura, double mm, bool centro = true)
                    {
                        if (string.IsNullOrWhiteSpace(v)) return;
                        var op = new TextNoteOptions(TipoCarimbo(mm)) { HorizontalAlignment = centro ? HorizontalTextAlignment.Center : HorizontalTextAlignment.Left, VerticalAlignment = VerticalTextAlignment.Middle };
                        var n = TextNote.Create(doc, s.Id, o + Mm(x, y), v, op); n.Width = largura / PE;
                    }
                    Tx(505.9, 28.9, string.IsNullOrWhiteSpace(car.Titulo) ? "" : car.Titulo.PadRight(40, ' '), 120, 2.5, false);   // até o logo; o fundo opaco só vai até o fim do texto: espaços fixos cobrem o nome do projeto
                    Tx(547.9, -28.7, car.Pa, 26, 2);
                    Tx(598, -28.2, folhaPeca.TryGetValue(s.Id.Value, out var pc) ? pc : "", 60, 2);
                    Tx(669.2, -27.7, car.Rev, 10, 2);
                    double yr = -6.25;   // 1ª linha do quadro de revisões, logo acima do cabeçalho
                    Tx(322.2, yr, car.Rev, 8, 2); Tx(332.2, yr, car.Te, 6, 2); Tx(381.2, yr, car.Descricao, 80, 2);
                    foreach (var xr in new[] { 431.2, 443.2, 455.2, 467.2 }) Tx(xr, yr, "RAM", 10, 2);
                    Tx(494.2, yr, DateTime.Today.ToString("dd/MM/yy"), 16, 1.8);
                }
                (XYZ min, XYZ max) Caixa(ViewSheet s)
                {
                    doc.Regenerate();
                    var bb = new FilteredElementCollector(doc, s.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).FirstElement()?.get_BoundingBox(s);
                    return bb == null ? (Mm(0, 0), Mm(841, 594)) : (bb.Min, bb.Max);
                }
                void Texto(View vw, XYZ p, string s, double largMm) => TextNote.Create(doc, vw.Id, p, largMm / PE, s, txt);
                // folha de corte: uma vista no canto de cima à esquerda, sem o título da vista (dono 11/12/2026: tipo de janela "PAG Sem título")
                ElementId tipoSemTitulo = null;
                void NoCanto(Viewport vp, XYZ min, XYZ max)
                {
                    if (tipoSemTitulo == null)
                    {
                        var t0 = (ElementType)doc.GetElement(vp.GetTypeId());
                        var sem = new FilteredElementCollector(doc).OfClass(typeof(ElementType)).Cast<ElementType>().FirstOrDefault(x => x.FamilyName == t0.FamilyName && x.Name == "PAG Sem título") ?? t0.Duplicate("PAG Sem título");
                        sem.get_Parameter(BuiltInParameter.VIEWPORT_ATTR_SHOW_LABEL)?.Set(0); tipoSemTitulo = sem.Id;
                    }
                    vp.ChangeTypeId(tipoSemTitulo);
                    doc.Regenerate(); var o = vp.GetBoxOutline();
                    vp.SetBoxCenter(vp.GetBoxCenter() + new XYZ(min.X + 38 / PE - o.MinimumPoint.X, max.Y - 20 / PE - o.MaximumPoint.Y, 0));
                }
                XYZ Notas(XYZ min) => min + Mm(30, 74);
                string Faixa(List<string> l) => l.Count == 0 ? "" : l.Count == 1 ? l[0] : l.Count == 2 ? l[0] + " E " + l[1] : l[0] + " A " + l[l.Count - 1];
                string NasFolhas(List<string> l) => (l.Count > 1 ? "FOLHAS " : "FOLHA ") + Faixa(l);
                string Mm2(double x) => x.ToString("0.##").Replace(".", ",");

                // área das vistas (mm de papel, a partir do canto do carimbo): 38 à esquerda, 20 em cima e à direita, embaixo o quadro de notas
                var tmp = ViewSheet.Create(doc, tb.Id);
                var (aMin, aMax) = Caixa(tmp);
                double W = (aMax.X - aMin.X) * PE, H = (aMax.Y - aMin.Y) * PE, larg = W - 58, alt = H - 120;
                var vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>();

                // ---------- vistas de MONTAGEM: uma por face, com título e escala (dono 11/12/2026: várias na mesma folha) ----------
                var opMarca = new TextNoteOptions(txt) { HorizontalAlignment = HorizontalTextAlignment.Center, VerticalAlignment = VerticalTextAlignment.Middle };
                int minM = faces.Count == 1 ? 15 : 20;   // dono: montagem entre 1:15 e 1:30; com várias, 1:20 para caberem mais na folha
                var vistasM = new List<View>(); var escM = new List<int>();
                foreach (var f in faces)
                {
                    var mesmas = faces.Where(g => g.Base.Id == f.Base.Id).ToList(); string lado = mesmas.Count > 1 ? " F" + (mesmas.IndexOf(f) + 1) : "";
                    double umin = f.Plano.Min(p => p.U), umax = f.Plano.Max(p => p.U), vmin = f.Plano.Min(p => p.V), vmax = f.Plano.Max(p => p.V), mg = 150;
                    int esc = RevFolhas.Escala(umax - umin + 2 * mg, vmax - vmin + 2 * mg, larg, alt - 15, minM, 30);
                    // corte paralelo à face, olhando contra a normal (de quem está do lado do revestimento): direita = u, cima = v
                    var tr = Transform.Identity; tr.Origin = f.Fp.Org; tr.BasisX = -f.U; tr.BasisY = f.V; tr.BasisZ = -f.Fp.N;
                    var caixa = new BoundingBoxXYZ { Transform = tr, Min = new XYZ(-(umax + mg) / PE, (vmin - mg) / PE, -(cfg.Espessura + 80) / PE), Max = new XYZ(-(umin - mg) / PE, (vmax + mg) / PE, (f.Fp.EspMm + 30) / PE) };
                    var vm = ViewSection.CreateSection(doc, vft.First(x => x.ViewFamily == ViewFamily.Section).Id, caixa);
                    vm.ViewTemplateId = ElementId.InvalidElementId; vm.Name = "REVESTIMENTO - MONTAGEM " + f.MarcaBase + lado + " (" + f.Base.Id.Value + ")";
                    vm.Scale = esc; vm.DetailLevel = ViewDetailLevel.Fine; vm.CropBoxVisible = false;
                    vm.get_Parameter(BuiltInParameter.SECTION_COARSER_SCALE_PULLDOWN_METRIC)?.Set(1);
                    vm.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set("REVESTIMENTO - MONTAGEM NA CHAPA " + f.MarcaBase + lado);
                    var nuvem = new ElementId(BuiltInCategory.OST_PointClouds); if (vm.CanCategoryBeHidden(nuvem)) vm.SetCategoryHidden(nuvem, true);
                    doc.Regenerate();
                    // só a chapa e o revestimento desta face (dono 11/12/2026): oculta o resto do modelo nesta vista
                    var manter = new HashSet<long>(f.Placas.Select(e => e.Id.Value)) { f.Base.Id.Value };
                    foreach (var e in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructConnectionBolts).WhereElementIsNotElementType()) if (Com(e).EndsWith(f.Etq)) manter.Add(e.Id.Value);
                    var ocultar = new FilteredElementCollector(doc, vm.Id).WhereElementIsNotElementType()
                        .Where(e => !manter.Contains(e.Id.Value) && e.Category != null && e.Category.CategoryType == CategoryType.Model && e.CanBeHidden(vm)).Select(e => e.Id).ToList();
                    if (ocultar.Count > 0) vm.HideElements(ocultar);
                    // marca de cada placa: só o texto, centrado na placa (dono 11/12/2026: sem a bolinha)
                    for (int i = 0; i < f.Pecas.Count; i++)
                    {
                        var ct = f.Pecas[i].Contorno;
                        TextNote.Create(doc, vm.Id, f.Mundo(new P2(ct.Average(q => q.U), ct.Average(q => q.V))) + f.Fp.N * (cfg.Espessura / PE), f.Marcas[i], opMarca);
                    }
                    vistasM.Add(vm); escM.Add(esc);
                }

                // ---------- desenhos de detalhe (vistas de desenho) ----------
                View alvo = null;
                DetailCurve Linha(double x1, double y1, double x2, double y2, GraphicsStyle st)
                { var dc = doc.Create.NewDetailCurve(alvo, Line.CreateBound(Mm(x1, y1), Mm(x2, y2))); if (st != null) dc.LineStyle = st; return dc; }
                // âncoras de cota: traço invisível de 2 mm no próprio ponto cotado (linha comprida aparece tracejada na folha)
                Reference RefV(double x, double y) => Linha(x, y - 1, x, y + 1, stInv).GeometryCurve.Reference;
                Reference RefH(double y, double x) => Linha(x - 1, y, x + 1, y, stInv).GeometryCurve.Reference;
                void Circulo(double x, double y, double r)
                { foreach (var a0 in new[] { 0.0, Math.PI }) doc.Create.NewDetailCurve(alvo, Arc.Create(Mm(x, y), r / PE, a0, a0 + Math.PI, XYZ.BasisX, XYZ.BasisY)); }
                int nCotas = 0;
                Dimension Cota(XYZ a, XYZ b, List<Reference> refs)
                {
                    if (refs.Count < 2) return null; var ra = new ReferenceArray(); foreach (var r0 in refs) ra.Append(r0);
                    try { var d = cota != null ? doc.Create.NewDimension(alvo, Line.CreateBound(a, b), ra, cota) : doc.Create.NewDimension(alvo, Line.CreateBound(a, b), ra); nCotas++; return d; } catch { return null; }
                }
                List<double> Unicos(IEnumerable<double> vs, double max) { var r0 = new List<double>(); foreach (var x in vs.OrderBy(q => q)) if (x > 0.5 && x < max - 0.5 && !r0.Any(q => Math.Abs(q - x) < 0.5)) r0.Add(x); return r0; }
                string sufIds = " (" + string.Join(",", ids.OrderBy(i => i)) + ")";

                // ---------- CORTE DAS PLACAS: todas as formas do conjunto, grade fixa, quantas folhas precisar ----------
                // margens de cada célula (mm do desenho), padrão do dono (11/12/2026): contorno em 2 fileiras embaixo e à esquerda,
                // furos em corrente em cima e à direita, legenda embaixo; a tabela no canto de cima à direita da 1ª folha
                double wMax = formas.Max(f => f.W), hMax = formas.Max(f => f.H), esq = 110, baixo = 230, cima = 75, dir = 75;
                double cw = wMax + esq + dir, ch = hMax + baixo + cima;
                double wC = W - 60, hC = H - 20 - 95, tabW = 175, tabH = (formas.Count + 2) * 6 + 25;
                int escC = RevFolhas.Escalas.FirstOrDefault(e => wC * e >= cw && hC * e >= ch); if (escC == 0) escC = 100;
                int cols = Math.Max(1, (int)Math.Floor(wC * escC / cw)), rows = Math.Max(1, (int)Math.Floor(hC * escC / ch));
                cw = Math.Max(cw, 0.97 * wC * escC / cols);   // dono 11/12/2026: colunas e fileiras repartem a área toda
                bool Reservada(int g) => g < cols * rows && (g % cols + 1) * cw / escC > wC - tabW && (g / cols) * ch / escC < tabH;
                var celulas = Enumerable.Range(0, 100000).Where(g => !Reservada(g)).Take(formas.Count).ToList();
                int paginas = celulas.Max() / (cols * rows) + 1;
                ch = Math.Max(ch, 0.97 * hC * escC / (paginas > 1 ? rows : celulas.Max() / cols + 1));
                const double T1 = 30, T2 = 80, TF = 40;   // contorno: vértices perto, total por fora; furos: corrente a 40
                var vistasC = new List<View>(); var marcasPag = new List<List<string>>();
                for (int pg = 0; pg < paginas; pg++)
                {
                    var vd = ViewDrafting.Create(doc, vft.First(x => x.ViewFamily == ViewFamily.Drafting).Id); alvo = vd;
                    vd.ViewTemplateId = ElementId.InvalidElementId; vd.Name = "REVESTIMENTO - CORTE DAS PLACAS " + (pg + 1) + sufIds; vd.Scale = escC;
                    vd.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set("REVESTIMENTO - CORTE DAS PLACAS");
                    vistasC.Add(vd); marcasPag.Add(new List<string>());
                    for (int k = 0; k < formas.Count; k++)
                    {
                        if (celulas[k] / (cols * rows) != pg) continue;
                        var f = formas[k]; int cel = celulas[k] % (cols * rows); marcasPag[pg].Add(f.Marca);
                        double ox = (cel % cols) * cw + esq, oy = -(cel / cols) * ch - cima - hMax;   // canto inferior esquerdo; peças da fileira na mesma base: cotas de baixo e legendas alinhadas
                        var ct = f.Contorno; int m = ct.Count;
                        for (int i = 0; i < m; i++)
                        {
                            P2 a = ct[i], b = ct[(i + 1) % m];
                            if (Math.Sqrt((b.U - a.U) * (b.U - a.U) + (b.V - a.V) * (b.V - a.V)) > 1) Linha(ox + a.U, oy + a.V, ox + b.U, oy + b.V, stLarga);
                        }
                        double dFuro = cfg.Furo, dCab = cfg.Cabeca;   // furo e cabeça escareada da placa original (PRJ0001: Ø22 / Ø38)
                        foreach (var h in f.Furos)
                        {
                            Circulo(ox + h.U, oy + h.V, dFuro / 2); Circulo(ox + h.U, oy + h.V, dCab / 2);
                            Linha(ox + h.U, oy + h.V - 25, ox + h.U, oy + h.V + 25, stCentro); Linha(ox + h.U - 25, oy + h.V, ox + h.U + 25, oy + h.V, stCentro);
                        }
                        // furos: corrente de borda a borda em cima (X) e à direita (Y); contorno: vértices do recorte (fileira 1) e total (fileira 2)
                        // embaixo (X) e à esquerda (Y) — padrão das peças RV-R08/R09 editadas pelo dono (11/12/2026)
                        var fx = Unicos(f.Furos.Select(h => h.U), f.W); var fy = Unicos(f.Furos.Select(h => h.V), f.H);
                        P2 FuroX(double x) => f.Furos.First(h => Math.Abs(h.U - x) < 0.5); P2 FuroY(double y) => f.Furos.First(h => Math.Abs(h.V - y) < 0.5);
                        Cota(Mm(ox, oy + f.H + TF), Mm(ox + f.W, oy + f.H + TF), new[] { RefV(ox, oy + f.H) }.Concat(fx.Select(x => RefV(ox + x, oy + FuroX(x).V))).Concat(new[] { RefV(ox + f.W, oy + f.H) }).ToList());
                        Cota(Mm(ox + f.W + TF, oy), Mm(ox + f.W + TF, oy + f.H), new[] { RefH(oy, ox + f.W) }.Concat(fy.Select(y => RefH(oy + y, ox + FuroY(y).U))).Concat(new[] { RefH(oy + f.H, ox + f.W) }).ToList());
                        var cx = Unicos(ct.Select(q => q.U), f.W); var cy = Unicos(ct.Select(q => q.V), f.H);
                        P2 VertX(double x) => ct.First(q => Math.Abs(q.U - x) < 0.5); P2 VertY(double y) => ct.First(q => Math.Abs(q.V - y) < 0.5);
                        var x0 = RefV(ox, oy); var y0 = RefH(oy, ox);
                        if (cx.Count > 0) Cota(Mm(ox, oy - T1), Mm(ox + f.W, oy - T1), new[] { x0 }.Concat(cx.Select(x => RefV(ox + x, oy + VertX(x).V))).Concat(new[] { RefV(ox + f.W, oy) }).ToList());
                        if (cy.Count > 0) Cota(Mm(ox - T1, oy), Mm(ox - T1, oy + f.H), new[] { y0 }.Concat(cy.Select(y => RefH(oy + y, ox + VertY(y).U))).Concat(new[] { RefH(oy + f.H, ox) }).ToList());
                        Cota(Mm(ox, oy - T2), Mm(ox + f.W, oy - T2), new List<Reference> { x0, RefV(ox + f.W, oy) });
                        Cota(Mm(ox - T2, oy), Mm(ox - T2, oy + f.H), new List<Reference> { y0, RefH(oy + f.H, ox) });
                        TextNote.Create(doc, vd.Id, Mm(ox, oy - T2 - 55), (cw - 40) / escC / PE,   /* largura da nota = mm de papel */ f.Marca + " - " + f.Qtd + " PÇ\nCH " + esp + " - " + cfg.Material.ToUpperInvariant().Replace("AÇO ANTIDESGASTE ", "") + "\n" + f.Furos.Count + " FURO(S) ESC. P/ PARAF. " + paraf + " - " + f.Kg.ToString("0.0").Replace(".", ",") + " kg/pç", txt);
                    }
                }
                int cotasCorte = nCotas;

                // ---------- CHAPA BASE: recorte (contorno) e furação passante, uma vista por chapa (furos de todas as faces dela) ----------
                double dPass = cfg.Furo;   // furo passante na chapa base (Ø22, como o da placa)
                var basesOrd = faces.GroupBy(f => f.Base.Id.Value).Select(g => g.ToList()).ToList();
                var vistasB = new List<View>(); var infoB = new List<string>(); var escB = new List<int>();
                // uma escala para as chapas base: a que põe todas em menos folhas (folga ~55 x 75 mm de papel para cotas e título)
                int eB = RevFolhas.EscalaConjunto(basesOrd.Select(g => { var c0 = Revestimento.Limpo(g[0].Plano); return (c0.Max(q => q.U) - c0.Min(q => q.U), c0.Max(q => q.V) - c0.Min(q => q.V)); }).ToList(), 55, 75, larg, alt - 15, 15, 30);
                foreach (var gB in basesOrd)
                {
                    var f0 = gB[0];
                    var cb = Revestimento.Limpo(f0.Plano); double bu0 = cb.Min(q => q.U), bv0 = cb.Min(q => q.V);
                    cb = cb.Select(q => new P2(q.U - bu0, q.V - bv0)).ToList();
                    var hb = new List<P2>();
                    foreach (var f in gB)
                        foreach (var q in f.Pecas.SelectMany(p => p.Furos))
                        {
                            var w = f.Mundo(q) - f0.Fp.Org; var p2 = new P2(w.DotProduct(f0.U) * PE - bu0, w.DotProduct(f0.V) * PE - bv0);
                            if (!hb.Any(h => Math.Abs(h.U - p2.U) < 1 && Math.Abs(h.V - p2.V) < 1)) hb.Add(p2);
                        }
                    double bw = cb.Max(q => q.U), bh = cb.Max(q => q.V);
                    var vb = ViewDrafting.Create(doc, vft.First(x => x.ViewFamily == ViewFamily.Drafting).Id); alvo = vb;
                    vb.ViewTemplateId = ElementId.InvalidElementId; vb.Name = "REVESTIMENTO - CHAPA BASE " + f0.MarcaBase + " (" + f0.Base.Id.Value + ")"; vb.Scale = eB;
                    vb.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set("CHAPA " + f0.MarcaBase + " - ESP. " + Mm2(f0.Fp.EspMm) + " mm - FURAÇÃO E RECORTE");
                    for (int i = 0; i < cb.Count; i++) { P2 a = cb[i], b = cb[(i + 1) % cb.Count]; Linha(a.U, a.V, b.U, b.V, stLarga); }
                    foreach (var h in hb) { Circulo(h.U, h.V, dPass / 2); Linha(h.U, h.V - 20, h.U, h.V + 20, stCentro); Linha(h.U - 20, h.V, h.U + 20, h.V, stCentro); }
                    // mesma regra das peças (edição do dono 11/12/2026): contorno embaixo/à esquerda (vértices + total), furos em cima/à direita
                    double t1 = 10 * eB, t2 = 20 * eB, tf = 15 * eB, tf2 = 25 * eB;   // mm de papel × escala
                    var bx0 = RefV(0, 0); var by0 = RefH(0, 0);
                    var vx = Unicos(cb.Select(q => q.U), bw); var vy = Unicos(cb.Select(q => q.V), bh);
                    if (vx.Count > 0) Cota(Mm(0, -t1), Mm(bw, -t1), new[] { bx0 }.Concat(vx.Select(x => RefV(x, cb.First(q => Math.Abs(q.U - x) < 0.5).V))).Concat(new[] { RefV(bw, 0) }).ToList());
                    if (vy.Count > 0) Cota(Mm(-t1, 0), Mm(-t1, bh), new[] { by0 }.Concat(vy.Select(y => RefH(y, cb.First(q => Math.Abs(q.V - y) < 0.5).U))).Concat(new[] { RefH(bh, 0) }).ToList());
                    Cota(Mm(0, -t2), Mm(bw, -t2), new List<Reference> { bx0, RefV(bw, 0) });
                    Cota(Mm(-t2, 0), Mm(-t2, bh), new List<Reference> { by0, RefH(bh, 0) });
                    // furos: as duas fileiras de cima (desencontradas) de borda a borda pelo 1º e o último furo; à direita borda → 1ª → última fileira → borda
                    var fileiras = Unicos(hb.Select(q => q.V), bh);
                    var xsDe = fileiras.ToDictionary(y => y, y => Unicos(hb.Where(q => Math.Abs(q.V - y) < 0.5).Select(q => q.U), bw));
                    var topo = fileiras.Where(y => xsDe[y].Count > 0).OrderByDescending(y => y).Take(2).ToList();
                    for (int i = 0; i < topo.Count; i++)
                    {
                        var xs = xsDe[topo[i]]; double yy = bh + (i == 0 ? tf2 : tf);
                        Cota(Mm(0, yy), Mm(bw, yy), new[] { RefV(0, bh), RefV(xs[0], topo[i]) }.Concat(xs.Count > 1 ? new[] { RefV(xs[xs.Count - 1], topo[i]) } : new Reference[0]).Concat(new[] { RefV(bw, bh) }).ToList());
                    }
                    if (fileiras.Count > 0)
                    {
                        var ys = new List<double> { fileiras[0] }; if (fileiras.Count > 1) ys.Add(fileiras[fileiras.Count - 1]);
                        Cota(Mm(bw + tf, 0), Mm(bw + tf, bh), new[] { RefH(0, bw) }.Concat(ys.Select(y => RefH(y, hb.Where(q => Math.Abs(q.V - y) < 0.5).Max(q => q.U)))).Concat(new[] { RefH(bh, bw) }).ToList());
                        // passo típico: um vão de furos e um de fileiras no meio da chapa, com o Ø do furo
                        var meio = fileiras.OrderBy(y => Math.Abs(y - bh / 2)).First(); var xm = xsDe[meio];
                        if (xm.Count > 1)
                        {
                            int j = xm.Count / 2; double xa = xm[j - 1], xb = xm[j];
                            Cota(Mm(xa, meio + 5 * eB), Mm(xb, meio + 5 * eB), new List<Reference> { RefV(xa, meio), RefV(xb, meio) });
                            var acima = fileiras.Where(y => y > meio + 0.5 && hb.Any(q => Math.Abs(q.V - y) < 0.5 && Math.Abs(q.U - xb) < 0.5)).DefaultIfEmpty(-1).Min();
                            if (acima > 0) Cota(Mm(xb + 5 * eB, meio), Mm(xb + 5 * eB, acima), new List<Reference> { RefH(meio, xb), RefH(acima, xb) });
                            TextNote.Create(doc, vb.Id, Mm(xa, meio - 4 * eB), 40.0 / PE, "FURO Ø" + Math.Round(dPass).ToString("0") + " (TÍP.)", txt);
                        }
                    }
                    vistasB.Add(vb); escB.Add(eB);
                    infoB.Add(f0.MarcaBase + ": ESP. " + Mm2(f0.Fp.EspMm) + " mm, " + bw.ToString("0") + " x " + bh.ToString("0") + " mm (ENVOLVENTE), " + hb.Count + " FUROS");
                }

                // ---------- medir as vistas (com o título) e repartir nas folhas ----------
                (XYZ min, XYZ max) Contorno(Viewport vp)
                {
                    var b = vp.GetBoxOutline(); XYZ mn = b.MinimumPoint, mx = b.MaximumPoint;
                    try { var l = vp.GetLabelOutline(); if (l != null && !l.IsEmpty) { mn = new XYZ(Math.Min(mn.X, l.MinimumPoint.X), Math.Min(mn.Y, l.MinimumPoint.Y), 0); mx = new XYZ(Math.Max(mx.X, l.MaximumPoint.X), Math.Max(mx.Y, l.MaximumPoint.Y), 0); } } catch { }
                    return (mn, mx);
                }
                List<(double W, double H)> Medidas(List<View> vs)
                {
                    var vp = vs.Select(x => Viewport.Create(doc, tmp.Id, x.Id, aMin + Mm(W / 2, H / 2))).ToList(); doc.Regenerate();
                    var r0 = vp.Select(p => { var o = Contorno(p); return ((o.max.X - o.min.X) * PE, (o.max.Y - o.min.Y) * PE); }).ToList();
                    doc.Delete(vp.Select(p => p.Id).ToList()); return r0;
                }
                var pkM = RevFolhas.Empacota(Medidas(vistasM), larg, alt, 30, 25);
                var pkB = RevFolhas.Empacota(Medidas(vistasB), larg, alt, 30, 25);
                doc.Delete(tmp.Id);
                int nFM = pkM.Max(p => p.Folha) + 1, nFB = pkB.Max(p => p.Folha) + 1;
                var numsM = Enumerable.Range(0, nFM).Select(_ => Num()).ToList();
                var numsC = Enumerable.Range(0, paginas).Select(_ => Num()).ToList();
                var numsB = Enumerable.Range(0, nFB).Select(_ => Num()).ToList();
                void Coloca(ViewSheet s, List<(View v, double x, double y)> itens)
                {
                    var vp = itens.Select(i => Viewport.Create(doc, s.Id, i.v.Id, aMin + Mm(W / 2, H / 2))).ToList(); doc.Regenerate();
                    for (int i = 0; i < vp.Count; i++)
                    { var o = Contorno(vp[i]); vp[i].SetBoxCenter(vp[i].GetBoxCenter() + new XYZ(aMin.X + (38 + itens[i].x) / PE - o.min.X, aMax.Y - (20 + itens[i].y) / PE - o.max.Y, 0)); }
                }
                var todas = new List<ViewSheet>();

                // folhas de MONTAGEM
                var folhaDaBase = new Dictionary<long, string>();
                for (int i = 0; i < basesOrd.Count; i++) folhaDaBase[basesOrd[i][0].Base.Id.Value] = numsB[pkB[i].Folha];
                for (int k = 0; k < nFM; k++)
                {
                    var idx = Enumerable.Range(0, faces.Count).Where(i => pkM[i].Folha == k).ToList();
                    var s = Folha(numsM[k], "REVESTIMENTO DE DESGASTE - MONTAGEM", Faixa(idx.Select(i => faces[i].MarcaBase).Distinct().ToList()) + " + REVESTIMENTO");
                    Coloca(s, idx.Select(i => (vistasM[i], pkM[i].X, pkM[i].Y)).ToList());
                    Texto(s, Notas(aMin), "NOTAS:\n" +
                        "1. PLACAS DE DESGASTE EM " + cfg.Material.ToUpperInvariant() + ", ESPESSURA " + esp + ", " + cfg.Grande.ToString("0") + "x" + cfg.Grande.ToString("0") + " E " + cfg.Pequena.ToString("0") + "x" + cfg.Grande.ToString("0") + " mm, FOLGA DE " + cfg.Folga.ToString("0.#") + " mm, FILEIRAS DESENCONTRADAS.\n" +
                        "2. FIXAÇÃO: PARAFUSOS " + paraf + " DE CABEÇA ESCAREADA " + cfg.Norma + " " + cfg.Classe + " COM PORCA E ARRUELA; CABEÇA RENTE À FACE DA PLACA.\n" +
                        "3. PLACAS RV-Rnn: RECORTES CONFORME " + NasFolhas(numsC) + " (RECORTES IGUAIS TÊM A MESMA MARCA).\n" +
                        "4. VISTAS DE QUEM OLHA A FACE REVESTIDA (DE DENTRO).\n" +
                        "5. " + string.Join("; ", idx.Select(i => faces[i].MarcaBase + ": " + faces[i].Pecas.Count + " PLACAS, " + faces[i].Furos + " PARAF., " + faces[i].Kg.ToString("0") + " kg (FURAÇÃO NA FOLHA " + folhaDaBase[faces[i].Base.Id.Value] + ")")) + ".", 230);
                    todas.Add(s);
                }
                linhas.Add(NasFolhas(numsM) + " (montagem): " + faces.Count + " vista(s), " + string.Join(", ", escM.Distinct().Select(e => "1:" + e)) + ".");

                // folhas de CORTE
                for (int pg = 0; pg < paginas; pg++)
                {
                    var s = Folha(numsC[pg], "REVESTIMENTO DE DESGASTE - CORTE DAS PLACAS", Faixa(marcasPag[pg].Distinct().ToList()));
                    NoCanto(Viewport.Create(doc, s.Id, vistasC[pg].Id, aMin + Mm(W / 2, H / 2)), aMin, aMax);
                    todas.Add(s);
                    if (pg > 0) continue;
                    // tabela (textos na própria folha, mm de papel)
                    var t0 = new XYZ(aMax.X - 220 / PE, aMax.Y - 20 / PE, 0);
                    double[] xc = { 0, 30, 45, 95, 125 }; string[] cab = { "MARCA", "QTD", "DIMENSÕES (mm)", "kg/PÇ", "kg TOTAL" };
                    var tab = new List<string[]> { cab };
                    tab.AddRange(formas.Select(f => new[] { f.Marca, f.Qtd.ToString(), f.W.ToString("0") + " x " + f.H.ToString("0") + " x " + cfg.Espessura.ToString("0.##").Replace(".", ","), f.Kg.ToString("0.0").Replace(".", ","), (f.Kg * f.Qtd).ToString("0.0").Replace(".", ",") }));
                    tab.Add(new[] { "TOTAL", todasPecas.Count.ToString(), "", "", kg.ToString("0.0").Replace(".", ",") });
                    for (int r = 0; r < tab.Count; r++)
                        for (int k = 0; k < xc.Length; k++)
                            if (tab[r][k].Length > 0) Texto(s, t0 + Mm(xc[k] + 1, -1 - r * 6), tab[r][k], (k + 1 < xc.Length ? xc[k + 1] : 160) - xc[k] - 2);
                    for (int r = 0; r <= tab.Count; r++) doc.Create.NewDetailCurve(s, Line.CreateBound(t0 + Mm(0, -r * 6 + 1), t0 + Mm(160, -r * 6 + 1)));
                    Texto(s, t0 + Mm(0, -tab.Count * 6 - 6), "DIMENSÕES = RETÂNGULO ENVOLVENTE DA PEÇA. PEÇAS DESENHADAS COMO VISTAS NA MONTAGEM (" + NasFolhas(numsM) + "), FACE ESCAREADA PARA CIMA; NÃO ESPELHAR. QUANTIDADES DE TODAS AS CHAPAS: " + Faixa(basesOrd.Select(g => g[0].MarcaBase).ToList()) + ".", 160);
                }
                linhas.Add(NasFolhas(numsC) + " (corte): " + formas.Count + " formas desenhadas 1:" + escC + " com " + cotasCorte + " cotas, marca, quantidade e tabela de peso.");

                // folhas da CHAPA BASE
                for (int k = 0; k < nFB; k++)
                {
                    var idx = Enumerable.Range(0, basesOrd.Count).Where(i => pkB[i].Folha == k).ToList();
                    var s = Folha(numsB[k], "REVESTIMENTO DE DESGASTE - CHAPA " + Faixa(idx.Select(i => basesOrd[i][0].MarcaBase).ToList()) + " - FURAÇÃO E RECORTE", Faixa(idx.Select(i => basesOrd[i][0].MarcaBase).ToList()));
                    Coloca(s, idx.Select(i => (vistasB[i], pkB[i].X, pkB[i].Y)).ToList());
                    Texto(s, Notas(aMin), "NOTAS:\n1. FUROS PASSANTES Ø" + Math.Round(dPass).ToString("0") + " P/ PARAF. " + paraf + " (FIXAÇÃO DO REVESTIMENTO - " + NasFolhas(numsM) + ").\n2. VISTAS DO LADO DO REVESTIMENTO; COTAS A PARTIR DO CANTO INFERIOR ESQUERDO DA ENVOLVENTE.\n3. " + string.Join("; ", idx.Select(i => infoB[i])) + ".", 230);
                    todas.Add(s);
                }
                linhas.Add(NasFolhas(numsB) + " (chapa base): " + basesOrd.Count + " chapa(s), " + string.Join(", ", escB.Distinct().Select(e => "1:" + e)) + ", " + (nCotas - cotasCorte) + " cotas.");
                foreach (var sh in todas) Carimbar(sh);
                t.Commit();
                saida.Folha = todas[0]; saida.Avisos = new List<string>(av.Avisos);
                saida.Resumo = todas.Count + " folhas A1 do revestimento de " + basesOrd.Count + " chapa(s): " + todasPecas.Count + " placas em " + formas.Count + " formas, " + furos + " parafusos, " + kg.ToString("0") + " kg.";
            }
            return saida;
        }
    }

    /// <summary>Campos do carimbo pedidos ao rodar (dono 11/12/2026: só nas folhas do revestimento, sem mexer nas Informações do Projeto).</summary>
    public sealed class Carimbo { public string Titulo = "", Pa = "", Rev = "00", Te = "A", Descricao = "EMISSÃO INICIAL"; }

    static class CarimboUi
    {
        static string Arquivo => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RVT RM", "revestimento_carimbo.txt");
        static readonly string[][] Campos = { new[] { "Titulo", "Título do projeto (carimbo)" }, new[] { "Pa", "Nº BIM Engineering Suite (ex.: PRJ0001)" }, new[] { "Rev", "Revisão" }, new[] { "Te", "Tipo de emissão (A a H)" }, new[] { "Descricao", "Descrição da revisão" } };
        /// <summary>Janela com os últimos valores. null = cancelado.</summary>
        public static Carimbo Pede(string comando)
        {
            var c = new Carimbo();
            try { foreach (var l in System.IO.File.ReadAllLines(Arquivo)) { int i = l.IndexOf('='); var f = i > 0 ? typeof(Carimbo).GetField(l.Substring(0, i)) : null; if (f != null) f.SetValue(c, l.Substring(i + 1)); } } catch { }
            using (var f = new System.Windows.Forms.Form { Text = Mensagens.TituloJanela(comando), FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen, AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi })
            {
                var caixas = new Dictionary<string, System.Windows.Forms.TextBox>(); int y = 12;
                foreach (var k in Campos)
                {
                    f.Controls.Add(new System.Windows.Forms.Label { Text = k[1], Left = 12, Top = y + 3, Width = 230 });
                    var tb = new System.Windows.Forms.TextBox { Text = (string)typeof(Carimbo).GetField(k[0]).GetValue(c), Left = 248, Top = y, Width = 260 }; f.Controls.Add(tb); caixas[k[0]] = tb; y += 28;
                }
                var ok = new System.Windows.Forms.Button { Text = "Gerar folhas", Left = 318, Top = y + 6, Width = 90, DialogResult = System.Windows.Forms.DialogResult.OK };
                var no = new System.Windows.Forms.Button { Text = "Cancelar", Left = 418, Top = y + 6, Width = 90, DialogResult = System.Windows.Forms.DialogResult.Cancel };
                f.Controls.Add(ok); f.Controls.Add(no); f.AcceptButton = ok; f.CancelButton = no; f.ClientSize = new System.Drawing.Size(522, y + 44);
                if (f.ShowDialog() != System.Windows.Forms.DialogResult.OK) return null;
                foreach (var k in Campos) typeof(Carimbo).GetField(k[0]).SetValue(c, caixas[k[0]].Text.Trim().ToUpperInvariant());
                try { System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Arquivo)); System.IO.File.WriteAllLines(Arquivo, Campos.Select(k => k[0] + "=" + typeof(Carimbo).GetField(k[0]).GetValue(c))); } catch { }
                return c;
            }
        }
    }
}
