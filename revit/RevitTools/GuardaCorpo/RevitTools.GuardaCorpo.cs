using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using PAGold.Comum;

namespace PAGold.RevitTools
{
    static partial class Nucleo
    {
        // lado de fora do painel: FacingOrientation (acompanha a seta dupla/espelhar); o eixo Y da instância NÃO muda ao virar (bug 15/10/2026: painel virado saiu invertido no AS)
        public static XYZ Fora(FamilyInstance fi) => fi.FacingOrientation;
        public static bool EhPainel(Element e) => e is FamilyInstance fi && fi.Symbol.Family.Name == FAMILIA;
        public static List<FamilyInstance> Paineis(Document d) => new FilteredElementCollector(d).OfClass(typeof(FamilyInstance)).Where(EhPainel).Cast<FamilyInstance>().ToList();
        public static List<FamilyInstance> Longarinas(Document d) =>
            new FilteredElementCollector(d).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().OfType<FamilyInstance>()
                .Where(x => { var l = (x.Location as LocationCurve)?.Curve as Line; return l != null && Math.Abs(l.Direction.Z) > 0.3; }).ToList();

        // ===================== AJUSTE PELA VIGA (painel de plataforma) =====================
        public static string Ajusta(Document doc, FamilyInstance fi)
        {
            var lc = (fi.Location as LocationCurve).Curve;
            XYZ a = lc.GetEndPoint(0), b = lc.GetEndPoint(1);
            XYZ U = new XYZ(b.X - a.X, b.Y - a.Y, 0).Normalize();
            XYZ Out = Fora(fi); Out = new XYZ(Out.X, Out.Y, 0).Normalize();
            double z0 = a.Z + (fi.get_Parameter(BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM)?.AsDouble() ?? 0.0);   // linha fica no nível; altura real soma o deslocamento
            double Lu(XYZ p) => (p - a).DotProduct(U) * PE;
            double Ln(XYZ p) => (p - a).DotProduct(Out) * PE;
            double Lz(XYZ p) => (p.Z - z0) * PE;
            double L = a.DistanceTo(b) * PE;
            string marca = fi.LookupParameter("PAG_Painel_Marca")?.AsString();
            if (string.IsNullOrEmpty(marca)) marca = "id " + fi.Id;
            FamilyInstance melhor = null; double melhorNota = double.MaxValue; List<Solid> melhorSol = null;
            foreach (FamilyInstance bm in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().OfType<FamilyInstance>())
            {
                var bl = (bm.Location as LocationCurve)?.Curve as Line;
                if (bl == null || Math.Abs(bl.Direction.Z) > 0.01 || Math.Abs(bl.Direction.DotProduct(U)) < 0.999) continue;
                double dist = Math.Abs((bl.GetEndPoint(0) - a).DotProduct(Out)) * PE, dz = (bl.GetEndPoint(0).Z - z0) * PE;
                if (dist > 800 || Math.Abs(dz) > 1500) continue;
                var sol = Solidos(bm);
                if (sol.Count == 0) continue;
                var pts = sol.SelectMany(s => s.Edges.Cast<Edge>().SelectMany(ed => ed.Tessellate())).ToList();
                double nOut = pts.Max(Ln), zTop = pts.Max(Lz), u0 = pts.Min(Lu), u1 = pts.Max(Lu);
                double apoio = Math.Min(u1, L) - Math.Max(u0, 0);
                if (Math.Abs(nOut) > 60 || zTop > 1 || zTop < -100 || apoio < 0.5 * L) continue;
                double nota = Math.Abs(nOut) + Math.Abs(zTop);
                if (nota < melhorNota) { melhorNota = nota; melhor = bm; melhorSol = sol; }
            }
            if (melhor == null) return marca + ": NÃO achei a viga de borda (paralela, face externa a até 60 mm da linha, topo até 100 mm abaixo do piso). Ajuste manual em PAG_Viga_FaceAlma.";
            var todos = melhorSol.SelectMany(s => s.Edges.Cast<Edge>().SelectMany(ed => ed.Tessellate())).ToList();
            double nO = todos.Max(Ln), nMin = todos.Min(Ln), top = todos.Max(Lz), bot = todos.Min(Lz), alt = top - bot;
            double nAlma = double.NaN, nAlmaIn = double.NaN, zSob = double.NaN, raio = 0;
            foreach (Solid s in melhorSol)
                foreach (Face f in s.Faces)
                {
                    if (f is PlanarFace pf)
                    {
                        double dn = pf.FaceNormal.DotProduct(Out);
                        var fp = PontosFace(f);
                        double h = fp.Max(Lz) - fp.Min(Lz);
                        if (Math.Abs(dn) > 0.999 && h > 0.4 * alt && dn > 0) { double n = Ln(pf.Origin); if (double.IsNaN(nAlma) || n > nAlma) nAlma = n; }
                        if (pf.FaceNormal.Z < -0.999) { double z = Lz(pf.Origin); if (z < top - 0.5 && z > top - alt / 2 && (double.IsNaN(zSob) || z > zSob)) zSob = z; }
                    }
                    else if (f is CylindricalFace cf)
                    {
                        var fp = PontosFace(f);
                        if (fp.Max(Lz) > top - alt / 2) raio = Math.Max(raio, cf.get_Radius(0).GetLength() * PE);
                    }
                }
            if (double.IsNaN(nAlma)) return marca + ": achei a viga " + melhor.Symbol.Name + ", mas não consegui ler a alma. Ajuste manual.";
            foreach (Solid s in melhorSol)
                foreach (Face f in s.Faces)
                    if (f is PlanarFace pf && pf.FaceNormal.DotProduct(Out) < -0.999)
                    {
                        var fp = PontosFace(f);
                        double n = Ln(pf.Origin);
                        if (fp.Max(Lz) - fp.Min(Lz) > 0.4 * alt && n < nAlma && (double.IsNaN(nAlmaIn) || n > nAlmaIn)) nAlmaIn = n;
                    }
            double faceAlma = nO - nAlma;
            string tipo = faceAlma < 1 ? "U com alma para fora" : (!double.IsNaN(nAlmaIn) && nMin < nAlmaIn - 1 ? "I/W" : "U com abas para fora");
            double tf = double.IsNaN(zSob) ? 0 : top - zSob;
            double topoCh = tipo == "I/W" ? Math.Max(20.0, Math.Ceiling(tf + raio + 2.0)) : 20.0;
            double piso = -top;
            string av = "";
            if (Math.Abs(nO) > 2) av += " | ATENÇÃO: linha do painel a " + F(nO) + " mm da face externa da viga";
            if (piso < 0 || piso > 50) av += " | ATENÇÃO: piso " + F(piso) + " fora de 0..50 (não aplicado)";
            fi.LookupParameter("PAG_Viga_FaceAlma")?.Set(Math.Round(faceAlma, 1) / PE);
            fi.LookupParameter("PAG_CH01_Topo")?.Set(topoCh / PE);
            if (piso >= 0 && piso <= 50) fi.LookupParameter("PAG_Piso_Espessura")?.Set(Math.Round(piso, 2) / PE);
            fi.LookupParameter("PAG_Viga_Perfil")?.Set(melhor.Symbol.Name);
            return marca + ": " + melhor.Symbol.Name + " (" + tipo + ") | face→alma " + F(faceAlma) + " | topo CH01 " + F(topoCh) + " | piso " + F(piso) + av;
        }

        // ===================== CORRIMÃO DE ESCADA (PRJ0001) =====================
        // 28/10/2026 (fase 3): valores em Plugins/Comum (PAGold.Comum.CorrimaoEscada e PadraoGuardaCorpo), os mesmos do AS
        // (Escada/Padrao); estações dos balaústres e largura da CH01 também (CorrimaoEscada.Balaustres, PadraoGuardaCorpo.LarguraCh01)
        const double H_TUBO = CorrimaoEscada.H_TUBO, H_INTERM = CorrimaoEscada.H_INTERM, H_RODAPE = CorrimaoEscada.H_RODAPE, INT_PERP = CorrimaoEscada.INT_PERP,
            INT_ALEM = CorrimaoEscada.INT_ALEM, TDESL = CorrimaoEscada.TDESL, CH01_TOPO = CorrimaoEscada.CH01_TOPO, BOCEL = CorrimaoEscada.BOCEL;
        const double POSTE_PE = CorrimaoEscada.POSTE_PE, POSTE_TOPO = CorrimaoEscada.POSTE_TOPO, PERNA_TOPO = CorrimaoEscada.PERNA_TOPO,
            R_TOPO = CorrimaoEscada.R_TOPO /* raio longo B16.9 1.1/4" (22/10/2026; era 90) */, R_B1 = CorrimaoEscada.R_B1, R_B2 = CorrimaoEscada.R_B2,
            ALCA = CorrimaoEscada.ALCA, INT_ANTES = CorrimaoEscada.INT_ANTES, INT_DEPOIS = CorrimaoEscada.INT_DEPOIS, SUP_COMP = CorrimaoEscada.SUP_COMP;
        const double LA = PadraoGuardaCorpo.LA, BCT = PadraoGuardaCorpo.BCT, BCH = PadraoGuardaCorpo.BCH, RODH = PadraoGuardaCorpo.RODH, RT = PadraoGuardaCorpo.RT,
            CHL = PadraoGuardaCorpo.CHL, CHH = PadraoGuardaCorpo.CHH, CHT = PadraoGuardaCorpo.CHT, GRV = PadraoGuardaCorpo.GRV, CHR = PadraoGuardaCorpo.CHR,
            CHFB = PadraoGuardaCorpo.CHFB, CHFT = PadraoGuardaCorpo.CHFT, CHFP = PadraoGuardaCorpo.CHFP, VAO = PadraoGuardaCorpo.VAO;

        static CurveLoop Laco(params XYZ[] v) { var cl = new CurveLoop(); for (int i = 0; i < v.Length; i++) cl.Append(Line.CreateBound(v[i], v[(i + 1) % v.Length])); return cl; }
        static CurveLoop Circ(XYZ c, XYZ normal, double rMm)
        {
            var pl = Plane.CreateByNormalAndOrigin(normal, c);
            var cl = new CurveLoop();
            cl.Append(Arc.Create(pl, rMm / PE, 0, Math.PI));
            cl.Append(Arc.Create(pl, rMm / PE, Math.PI, 2 * Math.PI));
            return cl;
        }
        static CurveLoop Filete(List<XYZ> pts, double[] raios)
        {
            var cl = new CurveLoop();
            XYZ cur = pts[0];
            for (int i = 1; i < pts.Count; i++)
            {
                if (i < pts.Count - 1 && raios[i] > 0)
                {
                    XYZ din = (pts[i] - pts[i - 1]).Normalize(), dout = (pts[i + 1] - pts[i]).Normalize();
                    double phi = din.AngleTo(dout), r = raios[i] / PE, t = r * Math.Tan(phi / 2);
                    XYZ a = pts[i] - din * t, b = pts[i] + dout * t;
                    if (cur.DistanceTo(a) > 1e-6) cl.Append(Line.CreateBound(cur, a));
                    XYZ c = pts[i] + (dout - din).Normalize() * (r / Math.Cos(phi / 2));
                    cl.Append(Arc.Create(a, b, c + (pts[i] - c).Normalize() * r));
                    cur = b;
                }
                else { if (cur.DistanceTo(pts[i]) > 1e-6) cl.Append(Line.CreateBound(cur, pts[i])); cur = pts[i]; }
            }
            return cl;
        }
        static Solid Tubo(CurveLoop path, double rMm)
        {
            Curve c0 = path.First();
            XYZ p0 = c0.GetEndPoint(0), t0 = c0.ComputeDerivatives(c0.GetEndParameter(0), false).BasisX.Normalize();
            return GeometryCreationUtilities.CreateSweptGeometry(path, 0, c0.GetEndParameter(0), new List<CurveLoop> { Circ(p0, t0, rMm) }, SO);
        }
        static Solid Ext(IList<CurveLoop> l, XYZ dir, double depth) => GeometryCreationUtilities.CreateExtrusionGeometry(l, dir, depth, SO);
        // Material do corrimão da escada: amarelo de segurança (Munsell 5Y 8/12 ~ RGB 255,204,0), criado no projeto se não existir.
        const string MAT_CE = "PAG Amarelo Segurança";
        static SolidOptions SO;
        static void PreparaMaterial(Document d)
        {
            var m = new FilteredElementCollector(d).OfClass(typeof(Material)).Cast<Material>().FirstOrDefault(x => x.Name == MAT_CE);
            ElementId id = m != null ? m.Id : Material.Create(d, MAT_CE);
            m = (Material)d.GetElement(id);
            m.Color = new Color(255, 204, 0);
            SO = new SolidOptions(id, ElementId.InvalidElementId);
        }
        static Solid Corta(Solid s, XYZ normalMantida, XYZ ponto) => BooleanOperationsUtils.CutWithHalfSpace(s, Plane.CreateByNormalAndOrigin(normalMantida, ponto));

        // direção "para fora" da longarina: oposta à outra longarina paralela da escada (até 3 m); null se não houver par
        public static XYZ Fora(FamilyInstance lg, List<FamilyInstance> todas)
        {
            var ll = (lg.Location as LocationCurve).Curve as Line;
            XYZ e0 = ll.GetEndPoint(0), e1 = ll.GetEndPoint(1);
            XYZ N = new XYZ(e1.X - e0.X, e1.Y - e0.Y, 0).Normalize().CrossProduct(XYZ.BasisZ).Normalize();
            double dPar = double.MaxValue; bool achou = false;
            foreach (var o in todas)
            {
                if (o.Id == lg.Id) continue;
                var ol = (o.Location as LocationCurve)?.Curve as Line;
                if (ol == null || Math.Abs(ol.Direction.DotProduct(ll.Direction)) < 0.999) continue;
                double dn = (((ol.GetEndPoint(0) + ol.GetEndPoint(1)) / 2) - ((e0 + e1) / 2)).DotProduct(N) * PE;
                if (Math.Abs(dn) < 3000 && Math.Abs(dn) > 100 && Math.Abs(dn) < Math.Abs(dPar)) { dPar = dn; achou = true; }
            }
            if (!achou) return null;
            return dPar > 0 ? -N : N;
        }

        // criar = false: só calcula; pernas recebe o pé da perna do topo do tubo (no piso, eixo do tubo) - usado no recuo dos painéis
        public static string GeraEscada(Document d, FamilyInstance lg, List<FamilyInstance> todas, int modo, bool criar = true, List<XYZ> pernas = null)
        {
            var ll = (lg.Location as LocationCurve)?.Curve as Line;
            if (ll == null) return lg.Id + ": não é viga reta.";
            XYZ e0 = ll.GetEndPoint(0), e1 = ll.GetEndPoint(1);
            XYZ lo = e0.Z <= e1.Z ? e0 : e1, hi = e0.Z <= e1.Z ? e1 : e0;
            XYZ Dh = new XYZ(hi.X - lo.X, hi.Y - lo.Y, 0); double Lh = Dh.GetLength() * PE; Dh = Dh.Normalize();
            double th = Math.Atan2((hi.Z - lo.Z) * PE, Lh), ct = Math.Cos(th), sn = Math.Sin(th), tn = Math.Tan(th);
            if (th < 20 * Math.PI / 180 || th > 60 * Math.PI / 180) return lg.Id + ": inclinação " + F(th * 180 / Math.PI) + "° não parece longarina.";
            XYZ N = Fora(lg, todas);
            if (N == null) return lg.Id + ": não achei a outra longarina da escada (paralela, até 3 m) para saber o lado de fora.";
            XYZ upP = (Dh * -sn + XYZ.BasisZ * ct).Normalize(), Dt = (Dh * ct + XYZ.BasisZ * sn).Normalize();
            var sol = Solidos(lg);
            if (sol.Count == 0) return lg.Id + ": sem geometria.";
            var pts = sol.SelectMany(s => s.Edges.Cast<Edge>().SelectMany(ed => ed.Tessellate())).ToList();
            double S(XYZ p) => (p - lo).DotProduct(Dh) * PE;
            double Nn(XYZ p) => (p - lo).DotProduct(N) * PE;
            double Hh(XYZ p) => (p - lo).DotProduct(upP) * PE;
            double nout = pts.Max(Nn), alt = pts.Max(Hh) - pts.Min(Hh);
            double nAlma = double.NaN;
            foreach (Solid s in sol)
                foreach (Face f in s.Faces)
                    if (f is PlanarFace pf && pf.FaceNormal.DotProduct(N) > 0.999)
                    {
                        var fp = PontosFace(f);
                        if (fp.Max(Hh) - fp.Min(Hh) < 0.4 * alt) continue;
                        double n = Nn(pf.Origin);
                        if (double.IsNaN(nAlma) || n > nAlma) nAlma = n;
                    }
            if (double.IsNaN(nAlma)) return lg.Id + ": não consegui ler a alma.";
            double dTip = nout - nAlma;
            XYZ ptTopo = pts.OrderByDescending(Hh).First();
            double zTop(double s) => ptTopo.Z * PE + (s - S(ptTopo)) * tn;
            double zRef(double s) => zTop(s) - (modo == 1 ? BOCEL : 0);
            XYZ O = new XYZ(lo.X, lo.Y, 0) + N * (nout / PE);
            XYZ Q(double s, double n, double z) => O + Dh * (s / PE) + N * (n / PE) + XYZ.BasisZ * (z / PE);
            double chl = PadraoGuardaCorpo.LarguraCh01(dTip);       // largura da CH01: a regra comum com o AS (Comum)
            double nh = chl - dTip - LA, ntubo = nh + TDESL, nbar = nh - BCT / 2, nint = nh - LA - INT_ALEM, rTz = RT / ct;
            var cs = CorrimaoEscada.Balaustres(Lh, ct);                // estações dos balaústres: a regra comum com o AS (Comum)
            double sBp = cs[0] + LA / 2, sLeg = cs[cs.Count - 1] + PERNA_TOPO, zPiso = zTop(Lh), sC1 = sBp - ALCA * ct;
            XYZ R(double s, double dz) => Q(s, ntubo, zRef(s) + dz);
            pernas?.Add(Q(sLeg, ntubo, zPiso));
            if (!criar) return "calculado";
            PreparaMaterial(d);
            var solidos = new List<GeometryObject>();
            solidos.Add(Tubo(Filete(new List<XYZ> { R(sBp - LA, H_INTERM), R(sC1, H_INTERM), R(sC1, H_TUBO), R(sLeg, H_TUBO), Q(sLeg, ntubo, zPiso) }, new[] { 0.0, R_B2, R_B1, R_TOPO, 0.0 }), RT));
            double sIni = sBp - LA, sFim = sLeg - Math.Sqrt(RT * RT - (ntubo - nbar) * (ntubo - nbar));
            Solid Barra(double hc, double h)
            {
                double ext = h / 2 * sn + 5, a = sIni - ext, b = sFim + ext;
                XYZ p0 = Q(a, nbar, zRef(a) + hc);
                XYZ u = upP * (h / 2 / PE), w = N * (BCT / 2 / PE);
                Solid sb = Ext(new List<CurveLoop> { Laco(p0 - u - w, p0 + u - w, p0 + u + w, p0 - u + w) }, Dt, (b - a) / ct / PE);
                sb = Corta(sb, Dh, Q(sIni, 0, 0));
                return Corta(sb, -Dh, Q(sFim, 0, 0));
            }
            solidos.Add(Barra(H_INTERM, BCH));
            double zRodC = H_RODAPE + RODH / 2 / ct;
            solidos.Add(Barra(zRodC, RODH));
            double hInt = H_TUBO - INT_PERP / ct;
            solidos.Add(Tubo(Filete(new List<XYZ> { Q(cs[0] - INT_ANTES, nint, zRef(cs[0] - INT_ANTES) + hInt), Q(cs[cs.Count - 1] + INT_DEPOIS, nint, zRef(cs[cs.Count - 1] + INT_DEPOIS) + hInt) }, new[] { 0.0, 0.0 }), RT));
            foreach (double cc in cs)
            {
                double sh = cc + LA / 2, zch = zTop(sh + CHT / 2) - CH01_TOPO, ztp = zRef(sh) + H_TUBO - rTz, zb = zch - CHH, zt = ztp + 80;
                var pl = Laco(Q(sh, nh, zb), Q(sh - LA, nh, zb), Q(sh - LA, nh + BCT, zb), Q(sh - BCT, nh + BCT, zb), Q(sh - BCT, nh + LA, zb), Q(sh, nh + LA, zb));
                solidos.Add(Corta(Ext(new List<CurveLoop> { pl }, XYZ.BasisZ, (zt - zb) / PE), -upP, Q(sh, nh, ztp)));
                double n0 = -dTip, n1 = chl - dTip, za = zch - CHH, zbx = zch;
                var cl = new CurveLoop();
                cl.Append(Line.CreateBound(Q(sh, n0, zbx), Q(sh, n1, zbx)));
                cl.Append(Line.CreateBound(Q(sh, n1, zbx), Q(sh, n1, za + CHR)));
                cl.Append(Arc.Create(Q(sh, n1, za + CHR), Q(sh, n1 - CHR, za), Q(sh, n1 - CHR + CHR * Math.Cos(Math.PI / 4), za + CHR - CHR * Math.Sin(Math.PI / 4))));
                cl.Append(Line.CreateBound(Q(sh, n1 - CHR, za), Q(sh, n0, za)));
                cl.Append(Line.CreateBound(Q(sh, n0, za), Q(sh, n0, zbx)));
                solidos.Add(Ext(new List<CurveLoop> { cl }, Dh, CHT / PE));
                foreach (double zp in new[] { zch - CHFT, zch - CHFT - CHFP })
                {
                    double np = chl - dTip - CHFB;
                    solidos.Add(Ext(new List<CurveLoop> { Circ(Q(sh - 35.1 + 6.35 + 3, np, zp), Dh, 7.9375) }, Dh, 44.45 / PE));
                    solidos.Add(Ext(new List<CurveLoop> { Circ(Q(sh + CHT + 3, np, zp), Dh, 13.5) }, Dh, 9.9 / PE));
                    solidos.Add(Ext(new List<CurveLoop> { Circ(Q(sh - BCT - 3 - 15.9, np, zp), Dh, 13.5) }, Dh, 15.9 / PE));
                }
                double nL0 = nh - LA, nL1 = nL0 + BCT, dn = nint < nL0 ? nL0 - nint : nint > nL1 ? nint - nL1 : 0.0;
                double hc = Math.Sqrt(Math.Max(0.0, RT * RT - dn * dn));
                XYZ heel = Q(cc, nL0, zRef(cc) + hInt - (hc + LA) / ct) - Dt * (SUP_COMP / 2 / PE);
                XYZ aN = N * (LA / PE), tN = N * (BCT / PE), aU = upP * (LA / PE), tU = upP * (BCT / PE);
                solidos.Add(Ext(new List<CurveLoop> { Laco(heel, heel + aN, heel + aN + tU, heel + tN + tU, heel + tN + aU, heel + aU) }, Dt, SUP_COMP / PE));
            }
            string tag = "PAGCE:" + lg.UniqueId;
            var velhos = new FilteredElementCollector(d).OfClass(typeof(DirectShape)).Cast<DirectShape>().Where(x => x.ApplicationDataId == tag).Select(x => x.Id).ToList();
            if (velhos.Count > 0) d.Delete(velhos);
            var cat = new ElementId(BuiltInCategory.OST_StairsRailing);
            if (!DirectShape.IsValidCategoryId(cat, d)) cat = new ElementId(BuiltInCategory.OST_GenericModel);
            var ds = DirectShape.CreateElement(d, cat);
            ds.ApplicationId = "PAG_CE_GerarEscada";
            ds.ApplicationDataId = tag;
            ds.SetShape(solidos);
            try { ds.SetName("PAG Corrimão de escada PRJ0001"); } catch { }
            string resumo = "longarina " + lg.Symbol.Name + " | " + F(th * 180 / Math.PI) + "° | alturas do " + (modo == 1 ? "bocel" : "topo da longarina") + " | " + cs.Count + " balaústres | CH01 " + F(chl);
            try { ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set("PAG CE | " + resumo); } catch { }
            return resumo + (velhos.Count > 0 ? " | substituiu o anterior" : "");
        }

        // ===================== ENCONTRO ESCADA x PLATAFORMA =====================
        // Decisão do usuário 15/10/2026 (igual ao Gerador.ExecutaPlano do AS): a ponta do painel que cai sobre a perna do topo do
        // corrimão de escada recua até a face externa da perna do painel ficar FOLGA_PAINEL além da face do tubo da perna da escada.
        // Perna considerada: até 150 de lado da linha do painel, até 300 de altura do piso, até 150 além da ponta. Só encurta.
        const double FOLGA_PAINEL = PadraoGuardaCorpo.FOLGA, PONTA_PAINEL = PadraoGuardaCorpo.PONTA;   // os mesmos do AS (Padrao.FOLGA/PONTA), no Comum
        // eixo da perna até o eixo do 1º/último balaústre: parâmetro de instância PAG_Ponta da família (padrão 300; 16/10/2026 -
        // trocar só num painel). Família antiga sem o parâmetro = 300.
        public static double Ponta(FamilyInstance fi) { var p = fi.LookupParameter("PAG_Ponta"); double v = p == null ? 0 : p.AsDouble() * PE; return v > 0 ? v : PONTA_PAINEL; }
        public static List<string> RecuaPaineis(Document d, IEnumerable<FamilyInstance> paineis)
        {
            var log = new List<string>();
            var todas = Longarinas(d);
            var pernas = new List<XYZ>();
            foreach (var ds in new FilteredElementCollector(d).OfClass(typeof(DirectShape)).Cast<DirectShape>().Where(x => (x.ApplicationDataId ?? "").StartsWith("PAGCE:")))
            {
                var lg = d.GetElement(ds.ApplicationDataId.Substring(6)) as FamilyInstance;
                if (lg == null) continue;
                string com = ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "";
                try { GeraEscada(d, lg, todas, com.Contains("topo da longarina") ? 0 : 1, false, pernas); } catch { }
            }
            if (pernas.Count == 0) return log;
            foreach (var fi in paineis)
            {
                var lc = fi.Location as LocationCurve;
                if (!(lc?.Curve is Line ln)) continue;
                XYZ a = ln.GetEndPoint(0), b = ln.GetEndPoint(1);
                XYZ U = new XYZ(b.X - a.X, b.Y - a.Y, 0).Normalize();
                XYZ Out = Fora(fi); Out = new XYZ(Out.X, Out.Y, 0).Normalize();
                double z0 = a.Z + (fi.get_Parameter(BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM)?.AsDouble() ?? 0.0);
                double L = a.DistanceTo(b) * PE, r0 = 0, r1 = 0;
                foreach (var q in pernas)
                {
                    double qu = (q - a).DotProduct(U) * PE, qn = (q - a).DotProduct(Out) * PE;
                    if (Math.Abs(qn) > 150 || Math.Abs(q.Z - z0) * PE > 300 || qu < -150 || qu > L + 150) continue;
                    if (qu < L / 2) r0 = Math.Max(r0, qu + RT + FOLGA_PAINEL);
                    else r1 = Math.Max(r1, L - (qu - RT - FOLGA_PAINEL));
                }
                if (r0 < 0.05 && r1 < 0.05) continue;
                string marca = fi.LookupParameter("PAG_Painel_Marca")?.AsString();
                if (string.IsNullOrEmpty(marca)) marca = "id " + fi.Id;
                if (L - r0 - r1 - 2 * RT < 2 * Ponta(fi)) { log.Add(marca + ": NÃO recuado - ficaria curto demais (" + F(L - r0 - r1) + " mm) para a perna do corrimão da escada. Ajuste à mão."); continue; }
                lc.Curve = Line.CreateBound(a + U * (Math.Max(r0, 0) / PE), b - U * (Math.Max(r1, 0) / PE));
                log.Add(marca + ": encontro com a escada -" + (r0 > 0.05 ? " começo recuado " + F(r0) + " mm" : "") + (r1 > 0.05 ? " fim recuado " + F(r1) + " mm" : "") + " (perna do painel a " + F(FOLGA_PAINEL) + " da perna do corrimão)");
            }
            return log;
        }

        // ===================== ATUALIZAR ESCADAS =====================
        // Regenera os corrimãos já gerados (DirectShape "PAGCE:<UniqueId da longarina>") pela longarina como está agora
        // (perfil trocado → CH01, montantes e alturas recalculados). Se a longarina foi apagada e desenhada de novo, passa o
        // corrimão para a longarina nova no mesmo lugar (a mais próxima, sem corrimão próprio). Seleção: só os corrimãos ou
        // longarinas selecionados; sem seleção, todos do projeto. Mantém o modo de altura (bocel / topo da longarina).
        public static List<string> AtualizaEscadas(Document d, ICollection<ElementId> selecao, out int nOk, out int nTotal)
        {
            var log = new List<string>();
            nOk = 0;
            var todas = Longarinas(d);
            var corrimaos = new FilteredElementCollector(d).OfClass(typeof(DirectShape)).Cast<DirectShape>().Where(x => (x.ApplicationDataId ?? "").StartsWith("PAGCE:")).ToList();
            var tags = new HashSet<string>(corrimaos.Select(x => x.ApplicationDataId));
            if (selecao != null && selecao.Count > 0)
            {
                var sel = new HashSet<ElementId>(selecao);
                var uids = new HashSet<string>(selecao.Select(d.GetElement).Where(e => e != null).Select(e => "PAGCE:" + e.UniqueId));
                corrimaos = corrimaos.Where(x => sel.Contains(x.Id) || uids.Contains(x.ApplicationDataId)).ToList();
            }
            // 16/10/2026: corrimão copiado/duplicado tem o mesmo tag - o GeraEscada da 1ª cópia apaga todas ("velhos") e o laço
            // lia a cópia já apagada fora do try ("The referenced object is not valid") e o Revit abortava o comando. Um por tag.
            corrimaos = corrimaos.GroupBy(x => x.ApplicationDataId).Select(g => g.First()).ToList();
            nTotal = corrimaos.Count;
            var usadas = new HashSet<ElementId>();
            foreach (var ds in corrimaos)
            {
                if (!ds.IsValidObject) continue;                 // apagado por um passo anterior deste laço
                ElementId dsId = ds.Id;
                string tag = ds.ApplicationDataId;
                string com = ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "";
                int modo = com.Contains("topo da longarina") ? 0 : 1;
                try
                {
                    var lg = d.GetElement(tag.Substring(6)) as FamilyInstance;
                    if (lg != null && todas.Any(x => x.Id == lg.Id))
                    {
                        usadas.Add(lg.Id);
                        string r = GeraEscada(d, lg, todas, modo);
                        bool ok = r.Contains("balaústres");
                        if (ok) nOk++;
                        log.Add(lg.Id + ": " + (ok ? "" : "NÃO atualizado - ") + r);
                        continue;
                    }
                    // longarina apagada: procura a nova no mesmo lugar (sem corrimão próprio), a mais perto do corrimão antigo
                    var bb = ds.get_BoundingBox(null);
                    if (bb == null) { log.Add("corrimão " + dsId + ": longarina não existe mais e sem geometria para procurar a nova - mantido."); continue; }
                    XYZ cen = (bb.Min + bb.Max) / 2;
                    FamilyInstance nova = null; double melhor = 1500;
                    foreach (var c in todas)
                    {
                        if (usadas.Contains(c.Id) || tags.Contains("PAGCE:" + c.UniqueId)) continue;
                        var l = (c.Location as LocationCurve).Curve as Line;
                        XYZ m = (l.GetEndPoint(0) + l.GetEndPoint(1)) / 2;
                        if (m.X < bb.Min.X - 500 / PE || m.X > bb.Max.X + 500 / PE || m.Y < bb.Min.Y - 500 / PE || m.Y > bb.Max.Y + 500 / PE) continue;
                        var lu = Line.CreateUnbound(l.Origin, l.Direction);
                        double dist = lu.Project(cen).Distance * PE;
                        if (dist < melhor) { melhor = dist; nova = c; }
                    }
                    if (nova == null) { log.Add("corrimão " + dsId + ": a longarina dele foi apagada e não achei outra no mesmo lugar - mantido. Selecione a longarina nova e use \"Corrimão de escada\"."); continue; }
                    usadas.Add(nova.Id);
                    string rn = GeraEscada(d, nova, todas, modo);
                    if (rn.Contains("balaústres")) { if (ds.IsValidObject) d.Delete(dsId); nOk++; log.Add(nova.Id + ": longarina nova (a antiga foi apagada) - " + rn + " | corrimão antigo removido"); }
                    else log.Add(nova.Id + ": NÃO atualizado - " + rn + " | corrimão antigo " + dsId + " mantido");
                }
                catch (Exception ex) { log.Add("corrimão " + dsId + ": ERRO " + ex.Message); }
            }
            return log;
        }
    }
    class FiltroPainel : ISelectionFilter { public bool AllowElement(Element e) => Nucleo.EhPainel(e); public bool AllowReference(Reference r, XYZ p) => false; }
    class FiltroLongarina : ISelectionFilter
    {
        public bool AllowElement(Element e) => e is FamilyInstance fi && fi.Category?.Id.Value == (long)BuiltInCategory.OST_StructuralFraming
            && (fi.Location as LocationCurve)?.Curve is Line l && Math.Abs(l.Direction.Z) > 0.3;
        public bool AllowReference(Reference r, XYZ p) => false;
    }

    // ---------------------------------------------------------------------------------
    // 29/10/2026 (ensaio de interface, item 1): todo comando passa por Ui.Executa - exceção vira janela com o que fazer e Cancelled.
    [Transaction(TransactionMode.Manual)]
    public class CmdCarregarFamilia : IExternalCommand
    {
        const string T = "Carregar família";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els)
            => Ui.Executa(T, "Confira se o arquivo " + Nucleo.RfaPadrao + " existe e abre no Revit e clique de novo em 'Carregar família'.", () => Corpo(c));
        static Result Corpo(ExternalCommandData c)
        {
            var doc = c.Application.ActiveUIDocument?.Document;
            if (doc == null || doc.IsFamilyDocument) { Ui.Aviso(T, "Abra um projeto."); return Result.Cancelled; }
            string local = Path.Combine(Path.GetDirectoryName(typeof(App).Assembly.Location), "PAG_Guarda-corpo_Painel.rfa");
            string rfa = File.Exists(Nucleo.RfaPadrao) ? Nucleo.RfaPadrao : local;
            if (!File.Exists(rfa)) { Ui.Aviso(T, "Não achei a família:\n" + Nucleo.RfaPadrao + "\n" + local + "\nReinstale o RVT RM (Instalar_RVT_RM.cmd, com o Revit fechado). Nada foi alterado."); return Result.Cancelled; }
            PagSemAvisos av;
            using (var t = new Transaction(doc, "PAG - carregar família"))
            {
                t.Start();
                av = Nucleo.SemAvisos(t);
                doc.LoadFamily(rfa, new OpcoesCarga(), out Family f);
                t.Commit();
            }
            Ui.Relatorio(T, "Família carregada/atualizada:\n" + rfa, new[] { "Lance o painel com \"Selecionar linhas\" na borda externa da mesa da viga, com a linha no TOPO DO PISO (deslocamento = espessura do piso se o nível estiver no topo da viga). Painel até 6 m; folga de 20 entre painéis; seta dupla inverte o lado." }, av.Avisos);
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class CmdAjustarVigas : IExternalCommand
    {
        const string T = "Ajustar pela viga";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els)
            => Ui.Executa(T, "Selecione só os painéis com problema (ou nenhum, para todos) e clique de novo em 'Ajustar pela viga'.", () => Corpo(c));
        static Result Corpo(ExternalCommandData c)
        {
            var uidoc = c.Application.ActiveUIDocument; var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) { Ui.Aviso(T, "Abra um projeto."); return Result.Cancelled; }
            var paineis = uidoc.Selection.GetElementIds().Select(doc.GetElement).Where(Nucleo.EhPainel).Cast<FamilyInstance>().ToList();
            bool todos = paineis.Count == 0;
            if (todos) paineis = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Where(Nucleo.EhPainel).Cast<FamilyInstance>().ToList();
            if (paineis.Count == 0) { Ui.Aviso(T, "Nenhum painel " + Nucleo.FAMILIA + " no projeto."); return Result.Cancelled; }
            var log = new List<string>(); PagSemAvisos av;
            using (var t = new Transaction(doc, "PAG - ajustar CH01 pela viga"))
            {
                t.Start();
                av = Nucleo.SemAvisos(t);
                foreach (var fi in paineis) { try { log.Add(Nucleo.Ajusta(doc, fi)); } catch (Exception ex) { log.Add(fi.Id + ": ERRO " + ex.Message); } }
                try { log.AddRange(Nucleo.RecuaPaineis(doc, paineis)); } catch (Exception ex) { log.Add("encontro com escada: ERRO " + ex.Message); }
                t.Commit();
            }
            int ok = log.Count(l => !l.Contains("NÃO achei") && !l.Contains("ERRO") && !l.Contains("não consegui"));
            Ui.Relatorio(T, ok + " de " + paineis.Count + " painéis ajustados" + (todos ? " (todos do projeto)" : " (selecionados)"), log, av.Avisos);
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class CmdCorrimaoEscada : IExternalCommand
    {
        const string T = "Corrimão de escada";
        const string SELECIONE = "Selecione as longarinas da escada (vigas inclinadas) e clique de novo em 'Corrimão de escada'.";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els) => Ui.Executa(T, SELECIONE, () => Corpo(c));
        static Result Corpo(ExternalCommandData c)
        {
            var uidoc = c.Application.ActiveUIDocument; var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) { Ui.Aviso(T, "Abra um projeto."); return Result.Cancelled; }
            var todas = Nucleo.Longarinas(doc);
            var filtro = new FiltroLongarina();
            var sel = uidoc.Selection.GetElementIds().Select(doc.GetElement).Where(filtro.AllowElement).Cast<FamilyInstance>().ToList();
            if (sel.Count == 0)
            {
                // 29/10/2026 (ensaio, item 1): sem seleção, a escolha na tela falhou e a exceção escapava ("Falha de comando...")
                try { sel = uidoc.Selection.PickObjects(ObjectType.Element, filtro, "Selecione as longarinas (vigas inclinadas) que recebem o corrimão e clique em Concluir").Select(r => doc.GetElement(r)).Cast<FamilyInstance>().ToList(); }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                catch (Exception ex) { Ui.Aviso(T, Mensagens.FalhaEscolha("nas longarinas", SELECIONE, ex.Message)); return Result.Cancelled; }
            }
            if (sel.Count == 0) return Result.Cancelled;
            var log = new List<string>(); PagSemAvisos av;
            using (var t = new Transaction(doc, "PAG - corrimão de escada"))
            {
                t.Start();
                av = Nucleo.SemAvisos(t);
                foreach (var lg in sel) { try { log.Add(lg.Id + ": " + Nucleo.GeraEscada(doc, lg, todas, 1)); } catch (Exception ex) { log.Add(lg.Id + ": ERRO " + ex.Message); } }
                try { log.AddRange(Nucleo.RecuaPaineis(doc, Nucleo.Paineis(doc))); } catch (Exception ex) { log.Add("encontro com a plataforma: ERRO " + ex.Message); }
                t.Commit();
            }
            Ui.Relatorio(T, sel.Count + " longarina(s) processada(s). Alturas a partir do bocel. Se a escada mudar, rode de novo (substitui).", log, av.Avisos);
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class CmdAtualizarEscadas : IExternalCommand
    {
        const string T = "Atualizar escadas";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els)
            => Ui.Executa(T, "Selecione só os corrimãos ou longarinas com problema (ou nada, para todos) e clique de novo em 'Atualizar escadas'.", () => Corpo(c));
        static Result Corpo(ExternalCommandData c)
        {
            var uidoc = c.Application.ActiveUIDocument; var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) { Ui.Aviso(T, "Abra um projeto."); return Result.Cancelled; }
            var sel = uidoc.Selection.GetElementIds();
            List<string> log; int ok, total; PagSemAvisos av;
            using (var t = new Transaction(doc, "PAG - atualizar corrimãos de escada"))
            {
                t.Start();
                av = Nucleo.SemAvisos(t);
                log = Nucleo.AtualizaEscadas(doc, sel, out ok, out total);
                if (total > 0) try { log.AddRange(Nucleo.RecuaPaineis(doc, Nucleo.Paineis(doc))); } catch (Exception ex) { log.Add("encontro com a plataforma: ERRO " + ex.Message); }
                t.Commit();
            }
            if (total == 0) { Ui.Aviso(T, sel.Count > 0 ? "Nada selecionado tem corrimão de escada gerado. Selecione o corrimão ou a longarina (ou nada, para atualizar todos)." : "Nenhum corrimão de escada gerado neste projeto. Use \"Corrimão de escada\" primeiro."); return Result.Cancelled; }
            Ui.Relatorio(T, ok + " de " + total + " corrimão(s) atualizado(s)" + (sel.Count > 0 ? " (selecionados)" : " (todos do projeto)") + ". Depois exporte de novo para o AS.", log, av.Avisos);
            return Result.Succeeded;
        }
    }
}
