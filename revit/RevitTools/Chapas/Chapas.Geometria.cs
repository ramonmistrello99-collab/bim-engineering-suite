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

        // ---------- geometria (pés) ----------
        /// <summary>Chapa entre as curvas A e B (mesmo nº de pontos) com espessura e centrada na superfície média.</summary>
        static List<XYZ[]> Faixa(XYZ[] A, XYZ[] B, bool fechado, double e, Func<int, XYZ> fora)
        {
            int n = A.Length, seg = fechado ? n : n - 1;
            // 23/10: normal de cada faixa k..k+1 e, no ponto, a "meia-esquadria" das 2 vizinhas (canto da tremonha reto, sem chanfro)
            var nf = new XYZ[seg];
            for (int k = 0; k < seg; k++)
            {
                int j = (k + 1) % n;
                XYZ nr = (A[j] - A[k] + B[j] - B[k]).CrossProduct(B[k] - A[k] + B[j] - A[j]), fk = fora(k);
                nr = nr.GetLength() < 1e-12 ? fk.Normalize() : nr.Normalize();
                nf[k] = nr.DotProduct(fk) >= 0 ? nr : -nr;
            }
            var nA = new XYZ[n];
            for (int k = 0; k < n; k++)
            {
                XYZ n1 = fechado ? nf[(k - 1 + seg) % seg] : nf[Math.Max(0, k - 1)], n2 = fechado ? nf[k % seg] : nf[Math.Min(seg - 1, k)];
                nA[k] = (n1 + n2) / Math.Max(0.2, 1 + n1.DotProduct(n2));
            }
            double h = e / 2;
            XYZ[] OA = A.Select((p, k) => p + nA[k] * h).ToArray(), IA = A.Select((p, k) => p - nA[k] * h).ToArray();
            XYZ[] OB = B.Select((p, k) => p + nA[k] * h).ToArray(), IB = B.Select((p, k) => p - nA[k] * h).ToArray();
            var f = new List<XYZ[]>();
            void Quad(XYZ a, XYZ b, XYZ c, XYZ d) { f.Add(new[] { a, b, c }); f.Add(new[] { a, c, d }); }
            for (int k = 0; k < seg; k++)
            {
                int j = (k + 1) % n;
                Quad(OA[k], OA[j], OB[j], OB[k]);       // face de fora
                Quad(IA[k], IB[k], IB[j], IA[j]);       // face de dentro
                Quad(OA[k], IA[k], IA[j], OA[j]);       // borda A
                Quad(OB[k], OB[j], IB[j], IB[k]);       // borda B
            }
            if (!fechado) { Quad(OA[0], OB[0], IB[0], IA[0]); Quad(OA[n - 1], IA[n - 1], IB[n - 1], OB[n - 1]); }
            Pecas?.Add(new Peca { A = A, B = B, OA = OA, IA = IA, OB = OB, IB = IB, Fechado = fechado, Faces = f });
            return f;
        }

        /// <summary>Faces da chapa (pés) pelos parâmetros da instância; null + motivo quando falta parâmetro.</summary>
        public static List<XYZ[]> Geometria(FamilyInstance fi, out string motivo)
        {
            motivo = null;
            Eixos(fi, out XYZ o, out XYZ ex, out XYZ ey, out XYZ ez);
            XYZ L(double x, double y, double z) => ex * x + ey * y + ez * z;
            string tipo = Tipo(fi), rf = Txt(fi, "PAG_Ref", "externo").ToLowerInvariant();
            double e = Mm(fi, "PAG_Espessura");
            if (!(e > 0)) { motivo = "PAG_Espessura sem valor"; return null; }
            if (tipo == "cone")
            {
                double d1 = Mm(fi, "PAG_D1"), d2 = Mm(fi, "PAG_D2"), h = Mm(fi, "PAG_H"), x1 = Mm(fi, "PAG_X1"), y1 = Mm(fi, "PAG_Y1"), inc = Graus(fi, "PAG_Inclinacao");
                if (new[] { d1, d2, h, x1, y1, inc }.Any(double.IsNaN) || d1 <= 0 || d2 <= 0 || h <= 0) { motivo = "D1/D2/H/X1/Y1/Inclinação inválidos"; return null; }
                int n = Math.Max(48, Int(fi, "PAG_NDiv", 16));
                double r1 = LinhaMedia.Medio(d1, e, rf) / 2 / PE, r2 = LinhaMedia.Medio(d2, e, rf) / 2 / PE, ir = inc * Math.PI / 180;
                XYZ ct = o + L(x1 / PE, y1 / PE, h / PE), ut = L(Math.Cos(ir), 0, -Math.Sin(ir));      // mesma construção do ConeGeo do AS
                var A = new XYZ[n]; var B = new XYZ[n];
                for (int k = 0; k < n; k++) { double a = 2 * Math.PI * k / n; A[k] = o + L(Math.Cos(a), Math.Sin(a), 0) * r1; B[k] = ct + ut * (r2 * Math.Cos(a)) + ey * (r2 * Math.Sin(a)); }
                return Faixa(A, B, true, e / PE, k => A[k] - o);
            }
            if (tipo == "anel")
            {
                double d = Mm(fi, "PAG_Diametro"), alt = Mm(fi, "PAG_Altura"), ang = Graus(fi, "PAG_Abertura"), a0 = Graus(fi, "PAG_Ang0");
                if (new[] { d, alt, ang }.Any(double.IsNaN) || d <= 0 || alt <= 0 || ang <= 0) { motivo = "Diâmetro/Altura/Abertura inválidos"; return null; }
                if (double.IsNaN(a0)) a0 = 0;
                bool fechado = ang >= 359.999; double sw = Math.Min(360, ang) * Math.PI / 180, r = LinhaMedia.Medio(d, e, rf) / 2 / PE;
                int m = Math.Max(8, (int)Math.Round(Math.Max(64, Int(fi, "PAG_NDiv", 64)) * sw / (2 * Math.PI)));
                int np = fechado ? m : m + 1;
                var A = new XYZ[np]; var B = new XYZ[np];
                for (int k = 0; k < np; k++) { double a = a0 * Math.PI / 180 + sw * k / m; A[k] = o + L(Math.Cos(a), Math.Sin(a), 0) * r; B[k] = A[k] + ez * (alt / PE); }
                return Faixa(A, B, fechado, e / PE, k => A[k] - o);
            }
            if (tipo == "anel_plano")
            {
                double de = Mm(fi, "PAG_De"), di = Mm(fi, "PAG_Di"), ang = Graus(fi, "PAG_Abertura"), a0 = Graus(fi, "PAG_Ang0");
                if (new[] { de, di, ang }.Any(double.IsNaN) || di < 0 || de <= di || ang <= 0) { motivo = "De/Di/Abertura inválidos (Di entre 0 e De; 0 = disco)"; return null; }
                if (double.IsNaN(a0)) a0 = 0;
                bool fechado = ang >= 359.999; double sw = Math.Min(360, ang) * Math.PI / 180;
                int m = Math.Max(8, (int)Math.Round(96 * sw / (2 * Math.PI))), np = fechado ? m : m + 1;
                if (di == 0)
                {
                    // Disco/setor maciço: não introduzir um furo fictício que não existe na exportação para o AS.
                    // Os arcos definem o contorno exato; as faces são apenas a representação alternativa.
                    if (fechado) sw = 2 * Math.PI; // fechamento exato também para entradas arredondadas, como 359,999°
                    double raio = de / 2 / PE, inicio = a0 * Math.PI / 180, meia = e / 2 / PE;
                    XYZ P(double a, double z) => o + L(Math.Cos(a) * raio, Math.Sin(a) * raio, z);
                    XYZ baixo = o - ez * meia, cima = o + ez * meia;
                    var facesDisco = new List<XYZ[]>();
                    for (int k = 0; k < m; k++)
                    {
                        double a = inicio + sw * k / m, b = inicio + sw * (k + 1) / m;
                        XYZ a0p = P(a, -meia), b0p = P(b, -meia), a1p = P(a, meia), b1p = P(b, meia);
                        facesDisco.Add(new[] { baixo, b0p, a0p }); facesDisco.Add(new[] { cima, a1p, b1p });
                        facesDisco.Add(new[] { a0p, b0p, b1p }); facesDisco.Add(new[] { a0p, b1p, a1p });
                    }
                    if (!fechado)
                    {
                        XYZ a0p = P(inicio, -meia), a1p = P(inicio, meia), b0p = P(inicio + sw, -meia), b1p = P(inicio + sw, meia);
                        facesDisco.Add(new[] { baixo, a0p, a1p }); facesDisco.Add(new[] { baixo, a1p, cima });
                        facesDisco.Add(new[] { baixo, cima, b1p }); facesDisco.Add(new[] { baixo, b1p, b0p });
                    }
                    Pecas?.Add(new Peca { Faces = facesDisco, Tubo = () =>
                    {
                        var curvas = new List<Curve>
                        {
                            Arc.Create(P(inicio, -meia), P(inicio + sw / 2, -meia), P(inicio + sw / 4, -meia)),
                            Arc.Create(P(inicio + sw / 2, -meia), P(inicio + sw, -meia), P(inicio + 3 * sw / 4, -meia))
                        };
                        if (!fechado) { curvas.Add(Line.CreateBound(P(inicio + sw, -meia), baixo)); curvas.Add(Line.CreateBound(baixo, P(inicio, -meia))); }
                        return GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { Orienta(Laco(curvas), ez, true) }, ez, 2 * meia,
                            new SolidOptions(ElementId.InvalidElementId, ElementId.InvalidElementId));
                    } });
                    return facesDisco;
                }
                var A = new XYZ[np]; var B = new XYZ[np];
                for (int k = 0; k < np; k++) { double a = a0 * Math.PI / 180 + sw * k / m; XYZ u = L(Math.Cos(a), Math.Sin(a), 0); A[k] = o + u * (di / 2 / PE); B[k] = o + u * (de / 2 / PE); }
                return Faixa(A, B, fechado, e / PE, k => ez);
            }
            if (tipo == "transicao" || tipo == "tremonha")
            {
                // lados do retângulo na linha média; A = base (z=0), B = topo; os 2 contornos andam lado a lado (m pontos por lado)
                double Lr(double v) => LinhaMedia.Medio(v, e, rf);     // lado do retângulo na linha média (mesma regra do Ø, PAGold.Comum)
                double a = Lr(Mm(fi, "PAG_A")), b = Lr(Mm(fi, "PAG_B")), h = Mm(fi, "PAG_H"), x1 = Mm(fi, "PAG_X1"), y1 = Mm(fi, "PAG_Y1");
                if (new[] { a, b, h, x1, y1 }.Any(double.IsNaN) || a <= 0 || b <= 0 || h <= 0) { motivo = "A/B/H/X1/Y1 inválidos"; return null; }
                const int m = 16;
                var cantos = new[] { (-a / 2, -b / 2), (a / 2, -b / 2), (a / 2, b / 2), (-a / 2, b / 2) };
                var A = new List<XYZ>(); var B = new List<XYZ>();
                XYZ ct = o + L(x1 / PE, y1 / PE, h / PE);
                if (tipo == "transicao")
                {
                    double d = Mm(fi, "PAG_Diametro"), inc = Graus(fi, "PAG_Inclinacao");
                    if (double.IsNaN(d) || d <= 0) { motivo = "PAG_Diametro inválido"; return null; }
                    if (double.IsNaN(inc)) inc = 0;
                    double r = LinhaMedia.Medio(d, e, rf) / 2 / PE, ir = inc * Math.PI / 180;
                    XYZ ut = L(Math.Cos(ir), 0, -Math.Sin(ir));
                    for (int s = 0; s < 4; s++)
                    {
                        var (xa, ya) = cantos[s]; var (xb, yb) = cantos[(s + 1) % 4];
                        double a0 = Math.Atan2(ya, xa), a1 = Math.Atan2(yb, xb); if (a1 < a0) a1 += 2 * Math.PI;
                        for (int k = 0; k < m; k++)
                        {
                            double t = (double)k / m, ang = a0 + (a1 - a0) * t;
                            A.Add(o + L((xa + (xb - xa) * t) / PE, (ya + (yb - ya) * t) / PE, 0));
                            B.Add(ct + ut * (r * Math.Cos(ang)) + ey * (r * Math.Sin(ang)));
                        }
                    }
                }
                else
                {
                    double a2 = Lr(Mm(fi, "PAG_A2")), b2 = Lr(Mm(fi, "PAG_B2"));
                    if (double.IsNaN(a2) || double.IsNaN(b2) || a2 <= 0 || b2 <= 0) { motivo = "A2/B2 inválidos"; return null; }
                    var cantos2 = new[] { (-a2 / 2, -b2 / 2), (a2 / 2, -b2 / 2), (a2 / 2, b2 / 2), (-a2 / 2, b2 / 2) };
                    for (int s = 0; s < 4; s++)
                        for (int k = 0; k < m; k++)
                        {
                            double t = (double)k / m;
                            var (xa, ya) = cantos[s]; var (xb, yb) = cantos[(s + 1) % 4]; var (xc, yc) = cantos2[s]; var (xd, yd) = cantos2[(s + 1) % 4];
                            A.Add(o + L((xa + (xb - xa) * t) / PE, (ya + (yb - ya) * t) / PE, 0));
                            B.Add(ct + L((xc + (xd - xc) * t) / PE, (yc + (yd - yc) * t) / PE, 0));
                        }
                }
                var Aa = A.ToArray(); XYZ c0 = o + (ct - o) * 0.5;
                return Faixa(Aa, B.ToArray(), true, e / PE, k => Aa[k] - c0);
            }
            if (tipo == "cilindro_corte")
            {
                double d = Mm(fi, "PAG_Diametro"), h = Mm(fi, "PAG_Altura"), a1 = Graus(fi, "PAG_Ang1"), a2 = Graus(fi, "PAG_Ang2");
                if (new[] { d, h }.Any(double.IsNaN) || d <= 0 || h <= 0) { motivo = "Diâmetro/Altura inválidos"; return null; }
                double t1 = Math.Tan((double.IsNaN(a1) ? 0 : a1) * Math.PI / 180), t2 = Math.Tan((double.IsNaN(a2) ? 0 : a2) * Math.PI / 180), r = LinhaMedia.Medio(d, e, rf) / 2;
                const int n = 64; var A = new XYZ[n]; var B = new XYZ[n];
                for (int k = 0; k < n; k++) { double ang = 2 * Math.PI * k / n, x = r * Math.Cos(ang), y = r * Math.Sin(ang); A[k] = o + L(x / PE, y / PE, x * t1 / PE); B[k] = o + L(x / PE, y / PE, (h + x * t2) / PE); }
                return Faixa(A, B, true, e / PE, k => A[k] - o - ez * (A[k] - o).DotProduct(ez));
            }
            if (tipo == "curva_gomos")
            {
                // mesma construção do Loft do AS: eixo sai de o em +Z e curva para +X (raio R); ng gomos, os 2 das pontas meio-gomos
                double d = Mm(fi, "PAG_Diametro"), R = Mm(fi, "PAG_Raio"), A0 = Graus(fi, "PAG_Abertura"); int ng = Math.Max(2, Int(fi, "PAG_NGomos", 5));
                if (new[] { d, R, A0 }.Any(double.IsNaN) || d <= 0 || R <= 0 || A0 <= 0) { motivo = "Diâmetro/Raio/Abertura inválidos"; return null; }
                double r = LinhaMedia.Medio(d, e, rf) / 2 / PE, Ar = A0 * Math.PI / 180, th = Ar / (ng - 1), Lg = 2 * R / PE * Math.Tan(th / 2);
                XYZ T(double t) => L(Math.Sin(t), 0, Math.Cos(t));
                var dirs = Enumerable.Range(0, ng).Select(k => T(k * th)).ToList();
                var nrm = Enumerable.Range(0, ng + 1).Select(k => k == 0 ? dirs[0] : k == ng ? dirs[ng - 1] : T((k - 0.5) * th)).ToList();
                var J = new List<XYZ> { o };
                for (int k = 0; k < ng; k++) J.Add(J[k] + dirs[k] * (k == 0 || k == ng - 1 ? Lg / 2 : Lg));
                var todas = new List<XYZ[]>(); const int n = 48;
                for (int k = 0; k < ng; k++)
                {
                    XYZ dk = dirs[k], u = ey.CrossProduct(dk).Normalize();
                    XYZ Corte(int j, double ang) { XYZ rad = (u * Math.Cos(ang) + ey * Math.Sin(ang)) * r; double s = ((J[j] - J[k]).DotProduct(nrm[j]) - rad.DotProduct(nrm[j])) / dk.DotProduct(nrm[j]); return J[k] + rad + dk * s; }
                    var A = Enumerable.Range(0, n).Select(i => Corte(k, 2 * Math.PI * i / n)).ToArray();
                    var B = Enumerable.Range(0, n).Select(i => Corte(k + 1, 2 * Math.PI * i / n)).ToArray();
                    XYZ jk = J[k];
                    todas.AddRange(Faixa(A, B, true, e / PE, i => { XYZ v = A[i] - jk; return v - dk * v.DotProduct(dk); }));
                }
                return todas;
            }
            if (tipo == "boca_lobo")
            {
                double d = Mm(fi, "PAG_Diametro"), dp = Mm(fi, "PAG_D_Principal"), h = Mm(fi, "PAG_Altura"), be = Graus(fi, "PAG_Ang1"), exc = Mm(fi, "PAG_Excentricidade");
                if (new[] { d, dp, h }.Any(double.IsNaN) || d <= 0 || dp <= 0 || h <= 0) { motivo = "Diâmetro/D_Principal/Altura inválidos"; return null; }
                if (double.IsNaN(be) || be <= 0) be = 90; if (double.IsNaN(exc)) exc = 0;
                double r = LinhaMedia.Medio(d, e, rf) / 2, R = LinhaMedia.Medio(dp, e, rf) / 2, br = be * Math.PI / 180;
                if (Math.Abs(exc) + r >= R) { motivo = "ramal + excentricidade maior que o tubo principal"; return null; }
                XYZ Dd = L(Math.Cos(br), 0, Math.Sin(br)), u = L(-Math.Sin(br), 0, Math.Cos(br));
                const int n = 64; var A = new XYZ[n]; var B = new XYZ[n];
                for (int k = 0; k < n; k++)
                {
                    double ang = 2 * Math.PI * k / n, y = r * Math.Sin(ang) + exc, uz = r * Math.Cos(ang) * Math.Cos(br);
                    double s = (Math.Sqrt(R * R - y * y) - uz) / Math.Sin(br);
                    A[k] = o + u * (r * Math.Cos(ang) / PE) + ey * (y / PE) + Dd * (s / PE);
                    B[k] = o + Dd * (h / PE) + u * (r * Math.Cos(ang) / PE) + ey * (y / PE);
                }
                XYZ eixo0 = o + ey * (exc / PE);
                var faces = Faixa(A, B, true, e / PE, k => { XYZ v = A[k] - eixo0; return v - Dd * v.DotProduct(Dd); });
                // 22/10: tubo principal (eixo X local por o, centrado em o) com o furo da derivação quando PAG_Comprimento > 0
                double comp = Mm(fi, "PAG_Comprimento");
                if (comp > 0)
                {
                    var tf = TuboFurado((x, y, z) => o + L(x / PE, y / PE, z / PE), R, comp, e, r, br, exc); faces.AddRange(tf);
                    XYZ oo = o, exx = ex, eyy = ey, ezz = ez; double Rr = R, cc = comp, ee = e, rr = r, bb = br, xc = exc;
                    Pecas?.Add(new Peca { Faces = tf, Tubo = () =>
                    {
                        // tubo (coroa R±e/2 extrudada em X) menos o cilindro médio do ramal
                        var op = new SolidOptions(ElementId.InvalidElementId, ElementId.InvalidElementId);
                        XYZ b0 = oo - exx * (cc / 2 / PE);
                        CurveLoop Circ(XYZ c, XYZ nn, double raio) { var pl = Plane.CreateByNormalAndOrigin(nn, c); return Laco(new Curve[] { Arc.Create(pl, raio / PE, 0, Math.PI), Arc.Create(pl, raio / PE, Math.PI, 2 * Math.PI) }); }
                        var tubo = GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { Orienta(Circ(b0, exx, Rr + ee / 2), exx, true), Orienta(Circ(b0, exx, Rr - ee / 2), exx, false) }, exx, cc / PE, op);
                        XYZ dd = (exx * Math.Cos(bb) + ezz * Math.Sin(bb)).Normalize();
                        var furo = GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { Orienta(Circ(oo + eyy * (xc / PE), dd, rr), dd, true) }, dd, (Rr + ee) / PE * 1.05 / Math.Max(0.2, Math.Sin(bb)), op);
                        return BooleanOperationsUtils.ExecuteBooleanOperation(tubo, furo, BooleanOperationsType.Difference);
                    } });
                }
                return faces;
            }
            if (tipo == "perfil")
            {
                double comp = Mm(fi, "PAG_Comprimento"); string per = Txt(fi, "PAG_Perfil", "");
                if (double.IsNaN(comp) || comp <= 0 || per == "") { motivo = "PAG_Comprimento / PAG_Perfil inválidos"; return null; }
                List<double> v;
                try { v = per.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(s => double.Parse(s, CI)).ToList(); } catch { motivo = "PAG_Perfil: use lado,ângulo,lado,... (ex.: 50,90,200,90,50)"; return null; }
                if (v.Count % 2 == 0) { motivo = "PAG_Perfil precisa de nº ímpar de valores (lado,ângulo,lado,...)"; return null; }
                string rp = Txt(fi, "PAG_Ref", "externo").ToLowerInvariant();
                // 26/10/2026: a série de furos usa exatamente a mesma poligonal média; 28/10/2026: ela vem de PAGold.Comum (a mesma do AS)
                var pts = LinhaMedia.PontosPerfil(v, e, rp).Select(q => o + L(q[0] / PE, 0, q[1] / PE)).ToList();
                var A = pts.ToArray(); var B = A.Select(p => p + ey * (comp / PE)).ToArray();
                return Faixa(A, B, false, e / PE, k => { XYZ t = A[Math.Min(A.Length - 1, k + 1)] - A[Math.Max(0, k - 1)]; return t.CrossProduct(ey); });
            }
            motivo = "PAG_Chapa_Tipo \"" + tipo + "\" desconhecido";
            return null;
        }
    }
}
