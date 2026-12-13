using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.CADLink.Database;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AdvanceSteel.Modelling;
using AsPt = Autodesk.AdvanceSteel.Geometry.Point3d;
using AsVec = Autodesk.AdvanceSteel.Geometry.Vector3d;
using AsPlane = Autodesk.AdvanceSteel.Geometry.Plane;
using AsPoly = Autodesk.AdvanceSteel.Geometry.Polyline3d;
using AsMat2 = Autodesk.AdvanceSteel.Geometry.Matrix2d;
using AsVec2 = Autodesk.AdvanceSteel.Geometry.Vector2d;
using AsPt2 = Autodesk.AdvanceSteel.Geometry.Point2d;
using PAGold.Comum;

namespace PAGold.Chapas
{

    public static class Loft
    {
        public static readonly HashSet<string> Tipos = new HashSet<string> { "transicao", "tremonha", "cilindro_corte", "curva_gomos", "boca_lobo" };
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        static string P(V3 v) => string.Format(CI, "[{0:0.###},{1:0.###},{2:0.###}]", v.X, v.Y, v.Z);
        static string Poli(IEnumerable<V3> pts, bool d3 = false) => "{\"tipo\":\"" + (d3 ? "poli3d" : "poli") + "\",\"fechada\":true,\"pts\":[" + string.Join(",", pts.Select(P)) + "]}";
        /// <summary>Contorno "quase fechado" para a chapa torcida: n+1 pontos de a0 até a0+360°-folga (1 mm na emenda).</summary>
        static string Aberta(Func<double, V3> pt, int n, double raio, double a0 = Math.PI / 2, bool d3 = false)
        {
            double folga = 1.0 / Math.Max(raio, 1), sw = 2 * Math.PI - folga;
            return "{\"tipo\":\"" + (d3 ? "poli3d" : "poli") + "\",\"fechada\":false,\"pts\":[" + string.Join(",", Enumerable.Range(0, n + 1).Select(k => P(pt(a0 + sw * k / n)))) + "]}";
        }
        static string Circ(V3 c, V3 n, double r) => "{\"tipo\":\"circulo\",\"c\":" + P(c) + ",\"n\":" + P(n.Unit) + ",\"r\":" + r.ToString("0.###", CI) + "}";

        /// <summary>Retângulo a x b centrado em c no plano (u, v).</summary>
        static V3[] Ret(V3 c, V3 u, V3 v, double a, double b) => new[] { c - u * (a / 2) - v * (b / 2), c + u * (a / 2) - v * (b / 2), c + u * (a / 2) + v * (b / 2), c - u * (a / 2) + v * (b / 2) };

        public static List<ConeNativo.ItemCone> Itens(JsonElement c)
        {
            double D(string n, double p) => c.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : p;
            string S(string n, string p) => c.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : p;
            // 28/10/2026: "ref" obrigatório no plano (antes "medio" escondido); quem chama confere antes com PlanoChapa.Falta
            string tipo = S("tipo", ""), id = S("id", tipo), rf = PlanoChapa.Ref(c);
            double e = D("e", 6.35);
            var f = Gerador.Eixos(c); var oa = c.TryGetProperty("o", out var ov) ? ov.EnumerateArray().Select(x => x.GetDouble()).ToArray() : new double[] { 0, 0, 0 };
            V3 o = new V3(oa[0], oa[1], oa[2]);
            double Lr(double lado) => LinhaMedia.Medio(lado, e, rf);     // lado do retângulo na linha média (mesma regra do Ø, PAGold.Comum)
            var r = new List<ConeNativo.ItemCone>();
            ConeNativo.ItemCone Item(string sufixo, string a, string b, string fac, string padrao) => new ConeNativo.ItemCone
            {
                id = id + sufixo, mat = S("mat", "ASTMA36"), nota = S("item", "") + (sufixo == "" || S("item", "") == "" ? "" : "-" + sufixo.TrimStart('#')),
                o = oa, e = e, rf = rf, contA = a, contB = b, facetas = fac, padrao = padrao, just = S("just_dlg", null), jrel = D("just_rel", -1), d1 = 0, d2 = 0, f1 = 1, f2 = 1, alvo1 = 0, alvo2 = 0, furos = FuroTubo.Json(c)
            };
            if (tipo == "transicao")
            {
                // retângulo a x b na base (z=0) -> círculo Ø d no topo (h, x1, y1, inclinação como no cone 070)
                int nf = Math.Max(1, (int)D("nfac", 4)); double inc = D("inc", 0) * Math.PI / 180;
                double rr = LinhaMedia.Medio(D("d", 500), e, rf) / 2 * Facetado.FatorPerimetro(Math.PI / 2 / nf);
                r.Add(Item("", Poli(Ret(o, f.X, f.Y, Lr(D("a", 1000)), Lr(D("b", 1000)))),
                           Circ(o + f.L(new V3(D("x1", 0), D("y1", 0), D("h", 800))), f.L(new V3(Math.Sin(inc), 0, Math.Cos(inc))), rr), nf.ToString(CI), "TRANSICAO RET-RED"));
            }
            else if (tipo == "tremonha")
            {
                r.Add(Item("", Poli(Ret(o, f.X, f.Y, Lr(D("a", 1200)), Lr(D("b", 800)))),
                           Poli(Ret(o + f.L(new V3(D("x1", 0), D("y1", 0), D("h", 700))), f.X, f.Y, Lr(D("a2", 400)), Lr(D("b2", 300)))), "1", "TREMONHA"));
            }
            else if (tipo == "cilindro_corte")
            {
                // cilindro Ø d, altura h no eixo; base cortada pelo plano inclinado ang1 e topo por ang2 (giram em torno de Y local)
                // chapa torcida entre os 2 cortes (contornos abertos): o AS liga os pontos de divisão em ordem - pareamento certo
                // (teste 21/10: planificação 1570,8 x 744 exata; a chapa cônica com 2 polígonos torcia a faixa)
                int n = Math.Max(8, (int)D("ndiv", 48)); double rr = LinhaMedia.Medio(D("d", 500), e, rf) / 2;
                double t1 = Math.Tan(D("ang1", 0) * Math.PI / 180), t2 = Math.Tan(D("ang2", 30) * Math.PI / 180), h = D("h", 600);
                V3 Pt(double a, double z0, double tg) { double x = rr * Math.Cos(a), y = rr * Math.Sin(a); return o + f.L(new V3(x, y, z0 + x * tg)); }
                var it1 = Item("", Aberta(a => Pt(a, 0, t1), n, rr), Aberta(a => Pt(a, h, t2), n, rr), n.ToString(CI), "CILINDRO CORTE OBLIQUO"); it1.torcida = true; r.Add(it1);
            }
            else if (tipo == "curva_gomos")
            {
                // curva de gomos: eixo sai de o em +Z e curva para +X com raio R; ng gomos (os 2 das pontas são meio-gomos)
                int n = Math.Max(8, (int)D("ndiv", 48)), ng = Math.Max(2, (int)D("ngomos", 5));
                double rr = LinhaMedia.Medio(D("d", 500), e, rf) / 2, R = PlanoChapa.Raio(c), A = D("ang", 90) * Math.PI / 180;   // raio obrigatório (antes 750 escondido)
                double th = A / (ng - 1), Lg = 2 * R * Math.Tan(th / 2);
                V3 T(double t) => f.L(new V3(Math.Sin(t), 0, Math.Cos(t)));     // tangente do eixo no ângulo t
                var dirs = Enumerable.Range(0, ng).Select(k => T(k * th)).ToList();
                var nrm = Enumerable.Range(0, ng + 1).Select(k => k == 0 ? dirs[0] : k == ng ? dirs[ng - 1] : T((k - 0.5) * th)).ToList();
                var J = new List<V3> { o };
                for (int k = 0; k < ng; k++) J.Add(J[k] + dirs[k] * (k == 0 || k == ng - 1 ? Lg / 2 : Lg));
                for (int k = 0; k < ng; k++)
                {
                    V3 d = dirs[k], u = f.Y.Cross(d).Unit, w = f.Y;      // u no plano da curva, w = binormal
                    V3 Corte(int j, double a) { V3 rad = (u * Math.Cos(a) + w * Math.Sin(a)) * rr; double s = ((J[j] - J[k]).Dot(nrm[j]) - rad.Dot(nrm[j])) / d.Dot(nrm[j]); return J[k] + rad + d * s; }
                    int kk = k;   // emenda no lado neutro (a = 90°, binormal)
                    // cada gomo é feito na posição padrão (eixo = Z na origem) e depois levado ao lugar: no lugar, o meio-gomo final
                    // (boca reta num plano vertical) saiu sem planificação (21/10)
                    V3 Jk = J[k]; V3 Can(V3 p) => new V3((p - Jk).Dot(u), (p - Jk).Dot(w), (p - Jk).Dot(d));
                    string cA = Aberta(a => Can(Corte(kk, a)), n, rr), cB = Aberta(a => Can(Corte(kk + 1, a)), n, rr);
                    // a boca reta (perpendicular ao eixo) vai primeiro: com ela por último o AS não planificou o meio-gomo final (21/10)
                    if (k == ng - 1) (cA, cB) = (cB, cA);
                    var g1 = Item("#" + (k + 1), cA, cB, n.ToString(CI), "GOMO " + (k + 1) + "/" + ng);
                    g1.torcida = true; g1.xf = new[] { Jk.X, Jk.Y, Jk.Z, u.X, u.Y, u.Z, w.X, w.Y, w.Z, d.X, d.Y, d.Z }; r.Add(g1);
                }
            }
            else if (tipo == "boca_lobo")
            {
                // derivação Ø d sobre tubo principal Ø dp (eixo = X local por o); ramal sai em ang (90 = perpendicular) no plano XZ,
                // com excentricidade exc em Y; topo do ramal a h do eixo principal
                int n = Math.Max(8, (int)D("ndiv", 48));
                double rr = LinhaMedia.Medio(D("d", 300), e, rf) / 2, R = LinhaMedia.Medio(D("dp", 800), e, rf) / 2;
                double be = D("ang", 90) * Math.PI / 180, ex = D("exc", 0), h = D("h", 900);
                if (Math.Abs(ex) + rr >= R) throw new ArgumentException("boca de lobo: ramal + excentricidade maior que o tubo principal");
                V3 Dd = f.L(new V3(Math.Cos(be), 0, Math.Sin(be))), u = f.L(new V3(-Math.Sin(be), 0, Math.Cos(be)));
                V3 Sela(double a)
                {
                    double y = rr * Math.Sin(a) + ex, uz = rr * Math.Cos(a) * Math.Cos(be);
                    double s = (Math.Sqrt(R * R - y * y) - uz) / Math.Sin(be);
                    return o + u * (rr * Math.Cos(a)) + f.Y * y + Dd * s;
                }
                V3 Topo(double a) => o + Dd * h + u * (rr * Math.Cos(a)) + f.Y * (rr * Math.Sin(a) + ex);
                // emenda no ponto mais alto da sela (a = 90°/270° = lado); teste 21/10: torcida aberta = planificação certa
                var bl = Item("", Aberta(Topo, n, rr), Aberta(Sela, n, rr, Math.PI / 2, true), n.ToString(CI), "BOCA DE LOBO"); bl.torcida = true; r.Add(bl);
            }
            return r;
        }
    }
}
