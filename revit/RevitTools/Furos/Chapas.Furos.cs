using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using PAGold.Comum;

namespace PAGold.RevitTools
{
    static partial class Chapas
    {

        // ---------- furos de tubos (22/10/2026): segmento do eixo do tubo + Ø, em mm nos eixos locais da chapa ----------
        public sealed class Furo { public XYZ P0, P1; public double Diam; public double Comp; public XYZ U; }   // Comp > 0 = oblongo (série), U = direção local
        /// <summary>Só os furos individuais de PAG_Furos (tubos): é o que o botão "Furo na chapa" lê e regrava.</summary>
        public static List<Furo> FurosIndividuais(FamilyInstance fi)
        {
            var r = new List<Furo>();
            foreach (var v in Exportacao.LeFuros(Txt(fi, "PAG_Furos", "")))
                r.Add(new Furo { P0 = new XYZ(v[0], v[1], v[2]), P1 = new XYZ(v[3], v[4], v[5]), Diam = v[6] });
            return r;
        }
        /// <summary>26/10/2026: furos individuais + séries de PAG_FurosSerie expandidas pela definição (RM_FurosSerie.cs). É a lista
        /// ÚNICA da geometria do Revit e da exportação para o AS. Série inválida/fora da chapa = FormatException (nunca some em silêncio).</summary>
        public static List<Furo> Furos(FamilyInstance fi)
        {
            var r = FurosIndividuais(fi);
            string txt = fi.LookupParameter("PAG_FurosSerie")?.AsString();
            if (string.IsNullOrWhiteSpace(txt)) return r;
            var lista = FurosSerie.Le(txt); var erros = new List<string>();
            var g = GeoSerie(fi, out string motivo);
            if (g == null) throw new FormatException("PAG_FurosSerie: " + motivo + ".");
            var fs = FurosSerie.Expande(lista, g, erros);
            if (erros.Count > 0) throw new FormatException("PAG_FurosSerie: " + string.Join("; ", erros) + ".");
            XYZ P(double[] v) => v == null ? null : new XYZ(v[0], v[1], v[2]);
            foreach (var f in fs) r.Add(new Furo { P0 = P(f.P0), P1 = P(f.P1), Diam = f.D, Comp = f.C, U = P(f.U) });
            return r;
        }
        /// <summary>Geometria da chapa para a série (mm, eixos locais) - mesmos parâmetros e fibra média da Geometria().</summary>
        public static FurosSerie.Geo GeoSerie(FamilyInstance fi, out string motivo)
        {
            motivo = null; string tipo = Tipo(fi), rf = Txt(fi, "PAG_Ref", "externo").ToLowerInvariant(); double e = Mm(fi, "PAG_Espessura");
            if (!(e > 0)) { motivo = "PAG_Espessura sem valor"; return null; }
            if (tipo == "anel")
            {
                double d = Mm(fi, "PAG_Diametro"), alt = Mm(fi, "PAG_Altura"), ang = Graus(fi, "PAG_Abertura");
                if (!(d > 0 && alt > 0 && ang > 0)) { motivo = "Diâmetro/Altura/Abertura inválidos"; return null; }
                return new FurosSerie.Geo { Tipo = "anel", E = e, R = LinhaMedia.Medio(d, e, rf) / 2, Alt = alt, Abertura = Math.Min(360, ang), Ang0 = Ang0(fi) };
            }
            if (tipo == "perfil")
            {
                double comp = Mm(fi, "PAG_Comprimento"); List<double> v = null;
                try { v = Txt(fi, "PAG_Perfil", "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(s => double.Parse(s, CI)).ToList(); } catch { }
                if (!(comp > 0) || v == null || v.Count % 2 == 0) { motivo = "PAG_Comprimento / PAG_Perfil inválidos"; return null; }
                return new FurosSerie.Geo { Tipo = "perfil", E = e, Comp = comp, Pts = LinhaMedia.PontosPerfil(v, e, rf) };
            }
            motivo = "a forma '" + tipo + "' ainda não tem furos em série (suportadas: virola PAG_Chapa_Virola e perfil/chapa plana PAG_Chapa_Perfil)";
            return null;
        }
        /// <summary>Furo em coordenadas do modelo (pés): ponto local mm -> modelo.</summary>
        static XYZ Global(FamilyInstance fi, XYZ local) { Eixos(fi, out XYZ o, out XYZ ex, out XYZ ey, out XYZ ez); return o + (ex * local.X + ey * local.Y + ez * local.Z) / PE; }
        static XYZ Local(FamilyInstance fi, XYZ g) { Eixos(fi, out XYZ o, out XYZ ex, out XYZ ey, out XYZ ez); XYZ v = (g - o) * PE; return new XYZ(v.DotProduct(ex), v.DotProduct(ey), v.DotProduct(ez)); }
        public static string TextoFuros(FamilyInstance fi, IEnumerable<(XYZ p0, XYZ p1, double diam)> tubos)
            => string.Join(";", tubos.Select(t => TextoFuro(Local(fi, t.p0), Local(fi, t.p1), t.diam)));
        static string TextoFuro(XYZ a, XYZ b, double diam) => string.Join(",", new[] { a.X, a.Y, a.Z, b.X, b.Y, b.Z, diam }.Select(v => Math.Round(v, 1).ToString("0.#", CI)));
        /// <summary>Furos já gravados + os tubos novos (23/10/2026: vários furos por chapa, um clique por tubo). O mesmo tubo de novo
        /// (eixo colinear a menos de 5 mm) substitui o furo antigo em vez de duplicar. Devolve o texto e quantos furos ficaram.</summary>
        public static string SomaFuros(FamilyInstance fi, IEnumerable<(XYZ p0, XYZ p1, double diam)> tubos, out int total, out int novos)
        {
            var lista = FurosIndividuais(fi).Select(f => (a: f.P0, b: f.P1, d: f.Diam)).ToList(); novos = 0;   // 26/10: séries ficam em PAG_FurosSerie, não são copiadas aqui
            foreach (var t in tubos)
            {
                XYZ a = Local(fi, t.p0), b = Local(fi, t.p1);
                bool Mesmo((XYZ a, XYZ b, double d) f)
                {
                    XYZ u = f.b - f.a; double L = u.GetLength(); if (L < 1e-6) return false; u = u / L;
                    double Dist(XYZ q) { XYZ w = q - f.a; return (w - u * w.DotProduct(u)).GetLength(); }
                    return Dist(a) < 5 && Dist(b) < 5;
                }
                int k = lista.FindIndex(Mesmo);
                if (k >= 0) lista[k] = (a, b, t.diam); else { lista.Add((a, b, t.diam)); novos++; }
            }
            total = lista.Count;
            return string.Join(";", lista.Select(f => TextoFuro(f.a, f.b, f.d)));
        }
        /// <summary>Cilindro do furo (um pouco mais comprido que o segmento) para subtrair da forma lisa.</summary>
        static Solid CilindroFuro(FamilyInstance fi, Furo f)
        {
            XYZ a = Global(fi, f.P0), b = Global(fi, f.P1), d = (b - a).Normalize(); double ext = 50 / PE;
            a -= d * ext; var pl = Plane.CreateByNormalAndOrigin(d, a); double r = f.Diam / 2 / PE;
            var l = Laco(new Curve[] { Arc.Create(pl, r, 0, Math.PI), Arc.Create(pl, r, Math.PI, 2 * Math.PI) });
            if (f.Comp > f.Diam + 1e-6 && f.U != null)
            {
                // 26/10/2026: oblongo da série - seção oblonga (2 semicírculos + 2 retas) no plano perpendicular ao eixo
                Eixos(fi, out XYZ _, out XYZ ex, out XYZ ey, out XYZ ez);
                XYZ u = ex * f.U.X + ey * f.U.Y + ez * f.U.Z; u = (u - d * u.DotProduct(d)).Normalize(); XYZ w = d.CrossProduct(u);
                double h = (f.Comp - f.Diam) / 2 / PE; XYZ c1 = a + u * h, c2 = a - u * h;
                Plane p1 = Plane.CreateByOriginAndBasis(c1, u, w), p2 = Plane.CreateByOriginAndBasis(c2, u, w);
                l = Laco(new Curve[] { Arc.Create(p1, r, -Math.PI / 2, Math.PI / 2), Line.CreateBound(c1 + w * r, c2 + w * r), Arc.Create(p2, r, Math.PI / 2, 3 * Math.PI / 2), Line.CreateBound(c2 - w * r, c1 - w * r) });
            }
            return GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { Orienta(l, d, true) }, d, (b - a).GetLength() + ext, new SolidOptions(ElementId.InvalidElementId, ElementId.InvalidElementId));
        }
    }

    /// <summary>Furo na chapa: selecione a(s) chapa(s) e os tubos (tubo MEP ou família de bocal/tubo). O furo = eixo do tubo (só o trecho
    /// do tubo, para não furar a parede oposta) com Ø externo + folga. Acrescenta aos PAG_Furos das chapas selecionadas.</summary>
    [Transaction(TransactionMode.Manual)]
    public class CmdChapasFuro : IExternalCommand
    {
        public const double FOLGA = 2;   // mm no diâmetro
        const string T = "Furo na chapa";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els)
            => Ui.Executa(T, "Selecione a chapa (PAG_Chapa_*) e os tubos/bocais que entram nela e clique de novo em 'Furo na chapa'.", () => Corpo(c));
        static Result Corpo(ExternalCommandData c)
        {
            var uidoc = c.Application.ActiveUIDocument; var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) { Ui.Aviso(T, "Abra um projeto."); return Result.Cancelled; }
            var sel = uidoc.Selection.GetElementIds().Select(doc.GetElement).ToList();
            var chapas = sel.Select(e => Chapas.ChapaDaSelecao(doc, e)).Where(fi => fi != null).GroupBy(fi => fi.UniqueId).Select(g => g.First()).ToList();
            var tubos = new List<(XYZ p0, XYZ p1, double diam)>(); var log = new List<string>(); PagSemAvisos av;
            var outros = sel.Where(e => Chapas.ChapaDaSelecao(doc, e) == null).ToList();
            foreach (var e in outros)
            {
                var t = Tubo(e);
                if (t.HasValue) { tubos.Add(t.Value); log.Add(e.Name + " (id " + e.Id + "): Ø " + Math.Round(t.Value.diam - FOLGA, 1) + " + folga " + FOLGA + " mm"); }
                else log.Add(e.Name + " (id " + e.Id + "): não reconheci um tubo (sem eixo/cilindro) - ignorado");
            }
            if (chapas.Count == 0) { Ui.Aviso(T, "Selecione a chapa (PAG_Chapa_*) e os tubos/bocais que entram nela, depois clique de novo.\nCada clique ACRESCENTA furos (pode fazer um tubo por vez). Só a chapa selecionada = apagar os furos dela."); return Result.Cancelled; }
            if (outros.Count > 0 && tubos.Count == 0) { Ui.Aviso(T, "Os outros objetos selecionados não foram reconhecidos como tubos ou bocais. Confira a seleção. Nenhum furo foi apagado."); return Result.Cancelled; }
            bool apagar = tubos.Count == 0;
            if (apagar && TaskDialog.Show(Mensagens.Titulo(T), "Nenhum tubo selecionado.\nApagar TODOS os furos de tubo (PAG_Furos) de " + chapas.Count + " chapa(s) selecionada(s)?\nAs séries do botão 'Furos em série' (PAG_FurosSerie) NÃO são apagadas aqui.", TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No) != TaskDialogResult.Yes) return Result.Cancelled;
            using (var tr = new Transaction(doc, "PAG - furo na chapa"))
            {
                tr.Start();
                av = Nucleo.SemAvisos(tr);
                foreach (var fi in chapas)
                {
                    var p = fi.LookupParameter("PAG_Furos");
                    if (p == null) { log.Add(fi.Symbol.FamilyName + " " + fi.Id + ": família antiga sem PAG_Furos - recarregue as famílias (botão Família de chapas) e troque o tipo"); continue; }
                    if (apagar) { p.Set(""); log.Add("chapa " + fi.Id + ": furos apagados"); continue; }
                    p.Set(Chapas.SomaFuros(fi, tubos, out int total, out int novos)); log.Add("chapa " + fi.Id + ": +" + novos + " furo(s) novo(s), " + total + " no total");
                }
                tr.Commit();
            }
            var avisos = DiagnosticoRevit.Consumir(doc, chapas.Select(fi => fi.Id.Value));
            log.AddRange(avisos.Select(a => a.Texto));
            Ui.Relatorio(T, avisos.Count == 0 ? "Furos atualizados. Confira o resultado nas chapas." : "Há " + avisos.Count + " problema(s) ao aplicar os furos. Confira as peças indicadas.", log, av.Avisos);
            return Result.Succeeded;
        }
        /// <summary>Eixo (trecho) e Ø externo + folga: tubo MEP pela linha de centro; família pelo cilindro mais comprido da geometria.</summary>
        static (XYZ p0, XYZ p1, double diam)? Tubo(Element e)
        {
            if (e is Autodesk.Revit.DB.Plumbing.Pipe pipe && pipe.Location is LocationCurve lc && lc.Curve is Line ln)
            {
                double de = pipe.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() ?? pipe.Diameter;
                return (ln.GetEndPoint(0), ln.GetEndPoint(1), de * 304.8 + FOLGA);
            }
            var ge = e.get_Geometry(new Options { ComputeReferences = false, DetailLevel = ViewDetailLevel.Fine }); if (ge == null) return null;
            (XYZ p0, XYZ p1, double diam)? melhor = null; double comp = 0;
            void Ver(GeometryElement g)
            {
                foreach (var o in g)
                {
                    if (o is GeometryInstance gi) Ver(gi.GetInstanceGeometry());
                    else if (o is Solid s && s.Volume > 1e-9)
                        foreach (Face f in s.Faces)
                            if (f is CylindricalFace cf)
                            {
                                XYZ ax = cf.Axis.Normalize(), org = cf.Origin; double r = cf.get_Radius(0).GetLength();
                                var ts = new List<double>(); foreach (EdgeArray ea in f.EdgeLoops) foreach (Edge ed in ea) foreach (var q in ed.Tessellate()) ts.Add((q - org).DotProduct(ax));
                                if (ts.Count == 0) continue; double t0 = ts.Min(), t1 = ts.Max();
                                if (t1 - t0 > comp) { comp = t1 - t0; melhor = (org + ax * t0, org + ax * t1, 2 * r * 304.8 + FOLGA); }
                            }
                }
            }
            Ver(ge); return melhor;
        }
    }
}
