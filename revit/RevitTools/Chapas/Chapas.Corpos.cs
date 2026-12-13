using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace PAGold.RevitTools
{
    static partial class Chapas
    {

        // ---------- forma lisa (22/10/2026): sólidos curvos do Revit em vez da malha de triângulos (sem as "linhas de calandragem") ----------
        sealed class Peca { public XYZ[] A, B, OA, IA, OB, IB; public bool Fechado; public List<XYZ[]> Faces; public Func<Solid> Tubo; }
        [ThreadStatic] static List<Peca> Pecas;

        /// <summary>Curvas pelos pontos: spline suave se a curva não tem cantos; segmentos retos (sem pontos alinhados) se tem.</summary>
        static List<Curve> Curvas(IList<XYZ> p, bool fechado)
        {
            int n = p.Count; var r = new List<Curve>();
            double Giro(int k) { XYZ a = (p[k] - p[(k - 1 + n) % n]).Normalize(), b = (p[(k + 1) % n] - p[k]).Normalize(); return Math.Acos(Math.Max(-1, Math.Min(1, a.DotProduct(b)))) * 180 / Math.PI; }
            bool cantos = n < 12 || Enumerable.Range(fechado ? 0 : 1, fechado ? n : n - 2).Any(k => Giro(k) > 25);
            if (cantos)
            {
                var q = Enumerable.Range(0, n).Where(k => (!fechado && (k == 0 || k == n - 1)) || Giro(k) > 0.5).Select(k => p[k]).ToList();
                for (int k = 0; k < (fechado ? q.Count : q.Count - 1); k++) r.Add(Line.CreateBound(q[k], q[(k + 1) % q.Count]));
                return r;
            }
            if (!fechado) { r.Add(HermiteSpline.Create(p, false)); return r; }
            // 23/10: fechada -> 2 metades (o spline periódico + MakeBound falhava e a virola voltava para a malha com as linhas)
            int hm = n / 2;
            if (Circulo(p)) { r.Add(Arc.Create(p[0], p[hm], p[hm / 2])); r.Add(Arc.Create(p[hm], p[0], p[(hm + n) / 2])); return r; }
            XYZ Tg(int k) => (p[(k + 1) % n] - p[(k - 1 + n) % n]).Normalize();
            HermiteSpline Meia(int i0, int i1)
            {
                var q = new List<XYZ>(); for (int k = i0; k <= i1; k++) q.Add(p[k % n]);
                var tg = new HermiteSplineTangents { StartTangent = Tg(i0 % n), EndTangent = Tg(i1 % n) };   // mesma tangente na emenda: sem quina
                return HermiteSpline.Create(q, false, tg);
            }
            r.Add(Meia(0, hm)); r.Add(Meia(hm, n)); return r;
        }
        /// <summary>Pontos num círculo (plano, mesma distância do centro): vira arcos exatos.</summary>
        static bool Circulo(IList<XYZ> p)
        {
            XYZ c = XYZ.Zero; foreach (var q in p) c += q; c /= p.Count;
            double r0 = (p[0] - c).GetLength(); if (r0 < 1e-9) return false;
            XYZ nz = (p[0] - c).CrossProduct(p[p.Count / 4] - c); if (nz.GetLength() < 1e-12) return false; nz = nz.Normalize();
            return p.All(q => Math.Abs((q - c).GetLength() - r0) < 1e-6 + r0 * 1e-6 && Math.Abs((q - c).DotProduct(nz)) < 1e-6);
        }
        static CurveLoop Laco(IEnumerable<Curve> cs) { var l = new CurveLoop(); foreach (var c in cs) l.Append(c); return l; }
        static CurveLoop Orienta(CurveLoop l, XYZ n, bool anti) { if (l.IsCounterclockwise(n) != anti) l.Flip(); return l; }
        /// <summary>Área de um laço plano (polígono pelos pontos das curvas), para saber qual laço é o externo.</summary>
        static double AreaLaco(CurveLoop l, XYZ nz)
        {
            var pts = l.SelectMany(c => { var t = c.Tessellate(); return t.Take(t.Count - 1); }).ToList();
            XYZ s = XYZ.Zero; for (int k = 0; k < pts.Count; k++) s += pts[k].CrossProduct(pts[(k + 1) % pts.Count]);
            return Math.Abs(s.DotProduct(nz)) / 2;
        }

        /// <summary>Sólido liso de uma faixa (null se não deu): plana -> extrusão pela normal; translação -> extrusão da seção; fechada -> loft externo - interno.</summary>
        static Solid Liso(Peca p)
        {
            if (p.Tubo != null) return p.Tubo();
            int n = p.OA.Length; var op = new SolidOptions(ElementId.InvalidElementId, ElementId.InvalidElementId);
            XYZ v0 = p.OB[0] - p.OA[0];
            bool translacao = v0.GetLength() > 1e-6 && Enumerable.Range(0, n).All(k => (p.OB[k] - p.OA[k] - v0).GetLength() < 1e-6);
            XYZ dn = p.OA[0] - p.IA[0];
            bool plana = !translacao && Enumerable.Range(0, n).All(k => (p.OA[k] - p.IA[k] - dn).GetLength() < 1e-6 && (p.OB[k] - p.IB[k] - dn).GetLength() < 1e-6);
            if (translacao || plana)
            {
                // seção: entre O e I (translação: extrudada ao longo de B-A) ou entre B e A na face de baixo (plana: extrudada na espessura)
                XYZ[] c1 = translacao ? p.OA : p.IB, c2 = p.IA; XYZ dir = translacao ? v0 : dn, nz = dir.Normalize();
                var lacos = new List<CurveLoop>();
                if (p.Fechado)
                {
                    CurveLoop l1 = Laco(Curvas(c1, true)), l2 = Laco(Curvas(c2, true));
                    bool f1 = AreaLaco(l1, nz) >= AreaLaco(l2, nz);
                    lacos.Add(Orienta(f1 ? l1 : l2, nz, true)); lacos.Add(Orienta(f1 ? l2 : l1, nz, false));
                }
                else
                {
                    var cs = Curvas(c1, false); cs.Add(Line.CreateBound(c1[n - 1], c2[n - 1])); cs.AddRange(Curvas(c2.Reverse().ToArray(), false)); cs.Add(Line.CreateBound(c2[0], c1[0]));
                    lacos.Add(Orienta(Laco(cs), nz, true));
                }
                return GeometryCreationUtilities.CreateExtrusionGeometry(lacos, nz, dir.GetLength(), op);
            }
            if (!p.Fechado) return null;
            // 23/10: bordas de fora e de dentro no plano de cada ponta; o de dentro passa 2 mm além das pontas -> pontas abertas
            // (antes a borda de dentro ficava fora do plano e sobrava uma película fechando a ponta)
            Pontas(p, p.OA, p.OB, 0, out var oa, out var ob); Pontas(p, p.IA, p.IB, 2 / PE, out var ia, out var ib);
            Lacos(oa, ob, out var lo1, out var lo2); Lacos(ia, ib, out var li1, out var li2);
            var fora = GeometryCreationUtilities.CreateLoftGeometry(new List<CurveLoop> { lo1, lo2 }, op);
            var dentro = GeometryCreationUtilities.CreateLoftGeometry(new List<CurveLoop> { li1, li2 }, op);
            return BooleanOperationsUtils.ExecuteBooleanOperation(fora, dentro, BooleanOperationsType.Difference);
        }

        /// <summary>Plano médio dos pontos (Newell); false se não são planos.</summary>
        static bool Plano(XYZ[] p, out XYZ c, out XYZ nz)
        {
            c = XYZ.Zero; foreach (var q in p) c += q; c /= p.Length;
            nz = XYZ.Zero; for (int k = 0; k < p.Length; k++) nz += p[k].CrossProduct(p[(k + 1) % p.Length]);
            if (nz.GetLength() < 1e-12) return false; nz = nz.Normalize();
            XYZ cc = c, nn = nz; return p.All(q => Math.Abs((q - cc).DotProduct(nn)) < 1e-5);
        }
        /// <summary>Leva as geratrizes P[k]->Q[k] até o plano de cada ponta da superfície média, deslocado "alem" para fora da peça
        /// (ponta não plana, como a sela da boca de lobo: só estende "alem" pela geratriz).</summary>
        static void Pontas(Peca pc, XYZ[] P, XYZ[] Q, double alem, out XYZ[] a, out XYZ[] b)
        {
            int n = P.Length; a = new XYZ[n]; b = new XYZ[n];
            bool pa = Plano(pc.A, out XYZ ca, out XYZ na), pb = Plano(pc.B, out XYZ cb, out XYZ nb);
            if (pa) { if (na.DotProduct(ca - cb) < 0) na = -na; ca += na * alem; }
            if (pb) { if (nb.DotProduct(cb - ca) < 0) nb = -nb; cb += nb * alem; }
            for (int k = 0; k < n; k++)
            {
                XYZ g = Q[k] - P[k];
                a[k] = pa && Math.Abs(g.DotProduct(na)) > 1e-9 ? P[k] + g * ((ca - P[k]).DotProduct(na) / g.DotProduct(na)) : P[k] - g.Normalize() * alem;
                b[k] = pb && Math.Abs(g.DotProduct(nb)) > 1e-9 ? P[k] + g * ((cb - P[k]).DotProduct(nb) / g.DotProduct(nb)) : Q[k] + g.Normalize() * alem;
            }
        }
        /// <summary>Os 2 laços de um loft com o mesmo nº de curvas: quebra nos cantos de qualquer um dos dois (transição: retângulo x círculo
        /// em 4 trechos cada); trecho reto vira linha, curvo vira spline. Sem cantos: Curvas (arcos / 2 splines).</summary>
        static void Lacos(XYZ[] a, XYZ[] b, out CurveLoop la, out CurveLoop lb)
        {
            int n = a.Length;
            double Giro(XYZ[] p, int k) { XYZ u = (p[k] - p[(k - 1 + n) % n]).Normalize(), v = (p[(k + 1) % n] - p[k]).Normalize(); return Math.Acos(Math.Max(-1, Math.Min(1, u.DotProduct(v)))) * 180 / Math.PI; }
            var q = Enumerable.Range(0, n).Where(k => Giro(a, k) > 25 || Giro(b, k) > 25).ToList();
            if (q.Count == 0) { la = Laco(Curvas(a, true)); lb = Laco(Curvas(b, true)); return; }
            if (q.Count == 1) q.Add((q[0] + n / 2) % n);
            Curve Trecho(XYZ[] p, int i0, int i1)
            {
                var s = new List<XYZ>(); for (int k = i0; k <= i1; k++) s.Add(p[k % n]);
                XYZ d = (s[s.Count - 1] - s[0]).Normalize();
                bool reto = s.All(x => ((x - s[0]) - d * (x - s[0]).DotProduct(d)).GetLength() < 1e-5);
                return reto || s.Count < 3 ? (Curve)Line.CreateBound(s[0], s[s.Count - 1]) : HermiteSpline.Create(s, false);
            }
            la = new CurveLoop(); lb = new CurveLoop();
            for (int t = 0; t < q.Count; t++)
            {
                int i0 = q[t], i1 = t + 1 < q.Count ? q[t + 1] : q[0] + n;
                la.Append(Trecho(a, i0, i1)); lb.Append(Trecho(b, i0, i1));
            }
        }

        /// <summary>
        /// Tubo principal da boca de lobo (superfície média raio R, eixo X local, x de -comp/2 a +comp/2, espessura ±e/2) com o furo
        /// da derivação: o furo é a região do tubo dentro do cilindro médio do ramal (raio r, direção (cos br, 0, sin br), excentricidade
        /// exc em Y) - mesma superfície que gera a Sela do Loft do AS. Malha em (x, ângulo) refinada na faixa do furo; as células que
        /// cortam a borda são recortadas pela curva (interpolação linear da distância ao eixo do ramal), com parede no furo e nas pontas.
        /// W(x, y, z) leva mm locais para pontos do modelo (pés). Todas as medidas em mm.
        /// </summary>
        static List<XYZ[]> TuboFurado(Func<double, double, double, XYZ> W, double R, double comp, double e, double r, double br, double exc)
        {
            double cb = Math.Cos(br), sb = Math.Sin(br), h = e / 2;
            // f < 0 dentro do furo: distância ao eixo do ramal menos r (só do lado para onde o ramal sai)
            double F(double x, double th)
            {
                double vy = R * Math.Cos(th) - exc, vz = R * Math.Sin(th), t = x * cb + vz * sb;
                if (t <= 0) return 1e9;
                double px = x - cb * t, pz = vz - sb * t;
                return Math.Sqrt(px * px + vy * vy + pz * pz) - r;
            }
            // extensão do furo pela curva da sela (mesma fórmula do AS)
            var sx = new List<double>(); var sth = new List<double>();
            for (int k = 0; k < 128; k++)
            {
                double a = 2 * Math.PI * k / 128, y = r * Math.Sin(a) + exc, uz = r * Math.Cos(a) * cb;
                double s = (Math.Sqrt(Math.Max(0, R * R - y * y)) - uz) / Math.Max(1e-9, sb);
                double x = -sb * r * Math.Cos(a) + cb * s, z = cb * r * Math.Cos(a) + sb * s;
                sx.Add(x); sth.Add(Math.Atan2(z, y));
            }
            double thc = Math.Atan2(sth.Sum(Math.Sin), sth.Sum(Math.Cos));      // centro angular do furo; a emenda fica do lado oposto
            double Wrap(double a) { while (a > Math.PI) a -= 2 * Math.PI; while (a <= -Math.PI) a += 2 * Math.PI; return a; }
            var sphi = sth.Select(t => Wrap(t - thc)).ToList();
            double L2 = comp / 2;
            List<double> Grade(double lo, double hi, double zlo, double zhi, double hc, double hf)
            {
                var g = new List<double> { lo }; double cur = lo;
                while (cur < hi - 1e-9)
                {
                    double step = cur >= zlo - 1e-9 && cur < zhi ? hf : hc, nx = cur + step;
                    if (cur < zlo - 1e-9 && nx > zlo) nx = zlo;
                    if (nx > hi - 0.3 * step) nx = hi;
                    g.Add(nx); cur = nx;
                }
                return g;
            }
            double hfx = r / 8, hcx = Math.Max(hfx, Math.Min(comp / 8, 2 * Math.PI * R / 48));
            double hfp = (r / R) / 8, hcp = Math.Max(hfp, 2 * Math.PI / 64);
            var xs = Grade(-L2, L2, sx.Min() - 2.5 * hfx, sx.Max() + 2.5 * hfx, hcx, hfx);     // meio passo: a borda não cai em nó da malha
            var ps = Grade(-Math.PI, Math.PI, sphi.Min() - 2.5 * hfp, sphi.Max() + 2.5 * hfp, hcp, hfp);

            XYZ Pt(double x, double phi, double dr) { double th = thc + phi; return W(x, (R + dr) * Math.Cos(th), (R + dr) * Math.Sin(th)); }
            var f = new List<XYZ[]>();
            void Tri(XYZ a, XYZ b, XYZ c) { if ((b - a).CrossProduct(c - a).GetLength() > 1e-10) f.Add(new[] { a, b, c }); }
            void Quad(XYZ a, XYZ b, XYZ c, XYZ d) { Tri(a, b, c); Tri(a, c, d); }
            var val = new double[xs.Count, ps.Count];
            for (int i = 0; i < xs.Count; i++) for (int j = 0; j < ps.Count; j++) val[i, j] = F(xs[i], thc + ps[j]);
            for (int i = 0; i + 1 < xs.Count; i++)
                for (int j = 0; j + 1 < ps.Count; j++)
                {
                    // cantos em ordem anti-horária no plano (x, ângulo); recorte pela borda do furo (f >= 0 fica)
                    var cx = new[] { xs[i], xs[i + 1], xs[i + 1], xs[i] }; var cp = new[] { ps[j], ps[j], ps[j + 1], ps[j + 1] };
                    var cv = new[] { val[i, j], val[i + 1, j], val[i + 1, j + 1], val[i, j + 1] };
                    if (cv.All(v => v < 0)) continue;                        // célula toda dentro do furo
                    var poly = new List<(double x, double p, bool furo)>();
                    for (int k = 0; k < 4; k++)
                    {
                        int m = (k + 1) % 4;
                        if (cv[k] >= 0) poly.Add((cx[k], cp[k], false));
                        if ((cv[k] < 0) != (cv[m] < 0))
                        {
                            // ponto da borda: interpolado sempre do mesmo extremo, para coincidir com a célula vizinha
                            int a = k, b = m;
                            if (cx[a] > cx[b] || (cx[a] == cx[b] && cp[a] > cp[b])) { a = m; b = k; }
                            double t = cv[a] / (cv[a] - cv[b]);
                            poly.Add((cx[a] + (cx[b] - cx[a]) * t, cp[a] + (cp[b] - cp[a]) * t, true));
                        }
                    }
                    if (poly.Count < 3) continue;
                    var O = poly.Select(q => Pt(q.x, q.p, h)).ToArray(); var I = poly.Select(q => Pt(q.x, q.p, -h)).ToArray();
                    for (int k = 1; k + 1 < poly.Count; k++) { Tri(O[0], O[k + 1], O[k]); Tri(I[0], I[k], I[k + 1]); }   // face de fora / de dentro
                    for (int k = 0; k < poly.Count; k++)
                    {
                        int m = (k + 1) % poly.Count;
                        bool borda = (poly[k].furo && poly[m].furo)                                                   // parede do furo
                            || (Math.Abs(poly[k].x - L2) < 1e-9 && Math.Abs(poly[m].x - L2) < 1e-9)                      // ponta +X
                            || (Math.Abs(poly[k].x + L2) < 1e-9 && Math.Abs(poly[m].x + L2) < 1e-9);                     // ponta -X
                        if (borda) Quad(O[k], O[m], I[m], I[k]);
                    }
                }
            return f;
        }
    }
}
