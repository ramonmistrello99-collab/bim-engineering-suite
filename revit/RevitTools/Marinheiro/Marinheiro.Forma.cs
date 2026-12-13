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
    static partial class Marinheiro
    {

        // ---------- forma (pés) - mesma geometria do gerador do AS ----------
        // 28/10/2026 (fase 3): montante, barra dos aros e raio do pescoço (curva SCH40 raio longo ANSI B16.9 p/ 1.1/4") e as estações
        // (1º degrau, aros, verticais, fixações) vêm de Plugins/Comum (PAGold.Comum.FormaMarinheiro), as mesmas do AS. Desde 28/10/2026
        // (decisão do usuário) o raio do degrau desenhado também: RD = FormaMarinheiro.RD = 33,4/2 = 16,7, o do AS (antes 16,705 aqui)
        const double RT = FormaMarinheiro.RT, RD = FormaMarinheiro.RD, TBC = FormaMarinheiro.TBC, HBC = FormaMarinheiro.HBC, RPESC = FormaMarinheiro.RPESC;
        static XYZ O_, X_, Y_; static readonly XYZ Z_ = XYZ.BasisZ;
        static XYZ P(double x, double y, double z) => O_ + X_ * (x / PE) + Y_ * (y / PE) + Z_ * (z / PE);

        static Solid Cilindro(XYZ a, XYZ b, double r)
        {
            var ax = (b - a).Normalize(); var pl = Plane.CreateByNormalAndOrigin(ax, a);
            var c = CurveLoop.Create(new List<Curve> { Arc.Create(pl, r / PE, 0, Math.PI), Arc.Create(pl, r / PE, Math.PI, 2 * Math.PI) });
            return GeometryCreationUtilities.CreateExtrusionGeometry(new[] { c }, ax, a.DistanceTo(b));
        }
        /// <summary>Caixa: base retangular (centro cb, eixos u/v em mm locais) extrudada em Z de z0 a z1.</summary>
        static Solid Prisma(IList<XYZ> poli, double alt)
        {
            var cl = new CurveLoop(); for (int i = 0; i < poli.Count; i++) cl.Append(Line.CreateBound(poli[i], poli[(i + 1) % poli.Count]));
            return GeometryCreationUtilities.CreateExtrusionGeometry(new[] { cl }, Z_, alt / PE);
        }
        static Solid Caixa(double x0, double y0, double x1, double y1, double z0, double z1)
            => Prisma(new[] { P(x0, y0, z0), P(x1, y0, z0), P(x1, y1, z0), P(x0, y1, z0) }, z1 - z0);
        /// <summary>Barra reta horizontal de a para b (locais) com espessura t e altura h (centro em z).</summary>
        static Solid Barra(double ax, double ay, double bx, double by, double z, double t, double h)
        {
            double dx = bx - ax, dy = by - ay, L = Math.Sqrt(dx * dx + dy * dy); double nx = -dy / L * t / 2, ny = dx / L * t / 2;
            return Prisma(new[] { P(ax + nx, ay + ny, z - h / 2), P(bx + nx, by + ny, z - h / 2), P(bx - nx, by - ny, z - h / 2), P(ax - nx, ay - ny, z - h / 2) }, h);
        }
        /// <summary>Faixa em arco (aro) de a0 a a1 graus, raio médio r, espessura t, altura h centrada em z.</summary>
        static Solid Aro(double cx, double cy, double r, double a0, double a1, double z, double t, double h)
        {
            var pl = Plane.CreateByOriginAndBasis(P(cx, cy, z - h / 2), X_, Y_);
            double s = a0 * Math.PI / 180, f = a1 * Math.PI / 180;
            var ext = Arc.Create(pl, (r + t / 2) / PE, s, f); var inn = Arc.Create(pl, (r - t / 2) / PE, s, f);
            var cl = new CurveLoop();
            cl.Append(ext); cl.Append(Line.CreateBound(ext.GetEndPoint(1), inn.GetEndPoint(1)));
            cl.Append(inn.CreateReversed()); cl.Append(Line.CreateBound(inn.GetEndPoint(0), ext.GetEndPoint(0)));
            return GeometryCreationUtilities.CreateExtrusionGeometry(new[] { cl }, Z_, h / PE);
        }

        public static string Atualiza(Document d, FamilyInstance fi)
        {
            string tag = PREFIXO + fi.UniqueId;
            var velhos = Formas(d).Where(x => x.ApplicationDataId == tag).Select(x => x.Id).ToList();
            if (velhos.Count > 0) d.Delete(velhos);
            var e0 = Le(fi);
            var err = Confere(e0, "escada " + (e0.marca == "" ? fi.Id.ToString() : e0.marca));
            if (err.Any(s => s.Contains("sem valor"))) return string.Join("; ", err);
            var t = fi.GetTotalTransform();
            O_ = t.Origin; Y_ = new XYZ(t.BasisY.X, t.BasisY.Y, 0).Normalize(); X_ = Y_.CrossProduct(Z_);
            var sol = new List<GeometryObject>();
            void Add(Func<Solid> f) { try { var s = f(); if (s != null && s.Volume > 1e-9) sol.Add(s); } catch { } }

            var O0 = O_;
            foreach (var (ek, xo, zo) in Lances(e0)) { O_ = O0 + X_ * (xo / PE) + Z_ * (zo / PE); Desenha(ek); }
            O_ = O0;
            void Desenha(E e)
            {
            double xm = FormaMarinheiro.EixoMontante(e.larg), ym = e.afast, ztop = e.h + e.ext;
            foreach (double sx in new[] { -1.0, 1.0 })
            {
                Add(() => Cilindro(P(sx * xm, ym, 0), P(sx * xm, ym, e.h), RT));
                // topo (mesma regra do Pecas.Topo do AS): lado da saída = pescoço que sobe, curva para a plataforma e desce até a sapata no piso
                bool frente = e.saida == "frente", lado = (e.saida == "dir" && sx > 0) || (e.saida == "esq" && sx < 0);
                if (frente || lado)
                {
                    // um tubo só, varrido ao longo do caminho reto-arco-reto-arco-reto: curvas lisas (sem gomos) - usuário 22/10/2026
                    double R = RPESC, xf = frente ? sx * xm : sx * (xm + 400), yf = frente ? -150 : ym;
                    XYZ a = P(sx * xm, ym, e.h), b = P(sx * xm, ym, ztop - R), c0 = frente ? P(sx * xm, ym - R, ztop) : P(sx * (xm + R), ym, ztop);
                    XYZ c1 = frente ? P(xf, yf + R, ztop) : P(xf - sx * R, yf, ztop), d0 = P(xf, yf, ztop - R), d1 = P(xf, yf, e.h + 6.35);
                    XYZ k1 = P(sx * xm, ym, ztop), k2 = P(xf, yf, ztop);           // cantos (vértices) das duas curvas
                    Arc Curva(XYZ p0, XYZ k, XYZ p1) { var m = (p0 + p1) / 2; var dir = (k - m).Normalize(); double rr = R / PE; var cen = k + (m - k) * 2; var meio = cen + (k - cen).Normalize() * rr; return Arc.Create(p0, p1, meio); }
                    Add(() =>
                    {
                        var path = new CurveLoop();
                        path.Append(Line.CreateBound(a, b)); path.Append(Curva(b, k1, c0)); path.Append(Line.CreateBound(c0, c1)); path.Append(Curva(c1, k2, d0)); path.Append(Line.CreateBound(d0, d1));
                        var pl = Plane.CreateByNormalAndOrigin(Z_, a);
                        var perfil = CurveLoop.Create(new List<Curve> { Arc.Create(pl, RT / PE, 0, Math.PI), Arc.Create(pl, RT / PE, Math.PI, 2 * Math.PI) });
                        return GeometryCreationUtilities.CreateSweptGeometry(path, 0, 0, new[] { perfil });
                    });
                    double xs = xf, ys = yf; Add(() => Caixa(xs - 60, ys - 60, xs + 60, ys + 60, e.h, e.h + 6.35));   // sapata 120 x 120 x 1/4"
                }
                else Add(() => Cilindro(P(sx * xm, ym, e.h), P(sx * xm, ym, ztop), RT));
                // fixações na estrutura (igual ao Pecas.Fixacoes do AS): chapa de afastamento 3/8" por fora do montante, da estrutura até o eixo
                // do tubo, + chapa de base 100 x altura encostada na estrutura; 1ª a 300, depois a cada <= espaçamento, a última abaixo da
                // chegada (níveis pela regra comum, FormaMarinheiro.NiveisFixacoes)
                {
                    // 29/10/2026 (pedido do usuário): 1ª fixação (PAG_Fixacao_Inicio), espessura, largura da base e as vigas escolhidas
                    // (PAG_Fixacao_Vigas, altura do piso de partida da escada inteira: no lance, menos o nível do pé dele)
                    double t = e.fetk, alt = e.falt, z0 = e.fini, larg = e.flarg, xa = sx * (xm + RT + t / 2);
                    var niv = FormaMarinheiro.NiveisFixacoes(e.h, alt, e.fesp, z0, e.vigas.Select(v => v - e.zlance));
                    foreach (var zf in niv)
                    {
                        double zb0 = zf - alt / 2;
                        Add(() => Prisma(new[] { P(xa - t / 2, t, zb0), P(xa + t / 2, t, zb0), P(xa + t / 2, ym, zb0), P(xa - t / 2, ym, zb0) }, alt));
                        double xb0 = xa - sx * t / 2, xb1 = xa + sx * (larg - t / 2);   // base em L: aba só para fora da escada (igual ao AS)
                        Add(() => Prisma(new[] { P(Math.Min(xb0, xb1), 0, zb0), P(Math.Max(xb0, xb1), 0, zb0), P(Math.Max(xb0, xb1), t, zb0), P(Math.Min(xb0, xb1), t, zb0) }, alt));
                    }
                }
            }
            // degraus: último no piso de chegada, passo fixo; 1º com o resto (150..400) - FormaMarinheiro.PrimeiroDegrau, a mesma do AS
            double ini = FormaMarinheiro.PrimeiroDegrau(e.h, e.passo);
            for (double z = ini; z <= e.h + 0.5; z += e.passo) { double zz = z; Add(() => Cilindro(P(-xm, ym, zz), P(xm, ym, zz), RD)); }
            if (e.TemGaiola)
            {
                // aros e verticais pela conta comum com o AS (PAGold.Comum.GaiolaMarinheiro, a do Pecas.Gaiola): aberta do lado da
                // saída acima da chegada (corda de 600, a saida_larg padrão do AS)
                var g = new GaiolaMarinheiro(e.larg, e.gd, e.afast, e.saida, FormaMarinheiro.SAIDA_LARG);
                double yc = g.YC;
                var niv = FormaMarinheiro.NiveisAros(e.h, e.gini, e.aros, e.gtopo);
                foreach (var z in niv)
                {
                    var (i0, f0) = g.Aro(z, e.h);
                    double zz = z; Add(() => Aro(0, yc, g.RC, i0, f0, zz, TBC, HBC));
                }
                // verticais entre os montantes (<= 40°) e, com saída lateral, a borda da abertura: do aro da chegada ao último aro
                // (aros de cima não ficam soltos)
                foreach (var v in g.Verticais(niv, e.h))
                {
                    double ang = v.Ang, x = v.X, y = v.Y, tx = -Math.Sin(ang) * HBC / 2, ty = Math.Cos(ang) * HBC / 2, nx = Math.Cos(ang) * TBC / 2, ny = Math.Sin(ang) * TBC / 2;
                    double z0 = v.Z0, z1 = v.Z1;
                    Add(() => Prisma(new[] { P(x - tx - nx, y - ty - ny, z0), P(x + tx - nx, y + ty - ny, z0), P(x + tx + nx, y + ty + ny, z0), P(x - tx + nx, y - ty + ny, z0) }, z1 - z0));
                }
                if (e.alc)
                {
                    // 06/11/2026 (usuário: "tem que arrumar o do Revit também para ficar igual o do AS"): a MESMA geometria do
                    // Pecas.Alcapao do AS (alçapão do PRJ0001, eixo vertical em gonzos). Antes era uma placa fina no nível do 1º aro.
                    // Folha logo abaixo do 1º aro (15 mm), raio da gaiola; barra de apoio 1/4" junto aos montantes, barras a 160,
                    // diagonal do canto dos gonzos até o aro do outro lado; 2 gonzos 3/4" x 80 no montante "dir" (o padrão do AS,
                    // alc_gonzo; o Revit ainda não tem parâmetro para o lado), escora tubo 1" do gonzo de baixo (350 abaixo) até o aro;
                    // cadeado no outro montante: chapa da folha sobre a chapa do montante. Valores = constantes do AS (Pecas).
                    const double FOLGA_ALC = 15, GAP_ALC = 10, T01 = 6.35, ALT_ESCORA = 350, R_GONZO = 13.35, L_GONZO = 80, PASSO_ALC = 160, T_CH = 6.35;
                    int s = 1;                                                            // gonzos no montante "dir" (+X local)
                    double zA = niv.First() - HBC - FOLGA_ALC, ra = g.RC, yco = e.afast + RT + GAP_ALC + T01 / 2, dy = yco - yc;
                    if (Math.Abs(dy) < ra)
                    {
                        double xc = Math.Sqrt(ra * ra - dy * dy), aI = Math.Atan2(dy, xc) * 180 / Math.PI, aF = 180 - aI;
                        Add(() => Aro(0, yc, ra, aI, aF, zA, TBC, HBC));                                            // aro da folha
                        Add(() => Barra(-xc, yco, xc, yco, zA, T01, HBC));                                           // barra de apoio
                        for (int k = -7; k <= 7; k += 2)
                        {
                            double xb = k * PASSO_ALC / 2; if (Math.Abs(xb) > xc - 30) continue;
                            double yf = yc + Math.Sqrt(ra * ra - xb * xb) - TBC / 2;
                            Add(() => Barra(xb, yco + T01 / 2, xb, yf, zA, TBC, HBC));                               // barras a 160
                        }
                        double xd = xc * 0.85, yd = yc + Math.Sqrt(ra * ra - xd * xd) - TBC;
                        Add(() => Barra(s * (xc - 20), yco + T01 / 2, -s * xd, yd, zA, TBC, HBC));                   // diagonal
                        double dG = (RT + R_GONZO) * Math.Sqrt(0.5), xg = s * (xm + dG), yg = e.afast + dG, zg1 = zA + HBC / 2 - L_GONZO / 2, zg2 = zA - ALT_ESCORA;
                        foreach (double zg in new[] { zg1, zg2 }) { double zz = zg; Add(() => Cilindro(P(xg, yg, zz - L_GONZO / 2), P(xg, yg, zz + L_GONZO / 2), R_GONZO)); }   // gonzos
                        Add(() => Cilindro(P(xg, yg, zg2), P(s * ra, yc, zA - HBC / 2), RD));                       // escora tubo 1"
                        double xp = -s * xm, zi = zA - HBC / 2;
                        Add(() => Caixa(xp - 25, yco - T01 / 2, xp + 25, e.afast + RT + 60, zi - T_CH, zi));                         // chapa do cadeado da folha
                        Add(() => Caixa(xp - 25, e.afast + RT - 2, xp + 25, e.afast + RT + 60, zi - 2 * T_CH - 1, zi - T_CH - 1));  // chapa do cadeado do montante
                    }
                }
            }
            if (e.plat)
            {
                int sx = e.saida == "esq" ? -1 : 1; double x0 = e.gd / 2 + TBC + 20, x1 = x0 + e.pcomp;
                double X(double v) => sx * v;
                Add(() => Caixa(Math.Min(X(x0), X(x1)), 0, Math.Max(X(x0), X(x1)), e.plarg, e.h - 108, e.h));        // quadro U 4" + piso 1/4"
                foreach (var (px, py) in new[] { (x0 + 30, e.plarg - 30), (x1 - 30, e.plarg - 30), (x1 - 30, 60.0) }) { double a = X(px), b = py; Add(() => Cilindro(P(a, b, e.h), P(a, b, e.h + 1200), RT)); }
                Add(() => Cilindro(P(X(x0 + 30), e.plarg - 30, e.h + 1200), P(X(x1 - 30), e.plarg - 30, e.h + 1200), RT));
                Add(() => Cilindro(P(X(x1 - 30), e.plarg - 30, e.h + 1200), P(X(x1 - 30), 60, e.h + 1200), RT));
                Add(() => Barra(X(x0 + 30), e.plarg - 30, X(x1 - 30), e.plarg - 30, e.h + 108, 6.35, 203));
                Add(() => Barra(X(x1 - 30), e.plarg - 30, X(x1 - 30), 60, e.h + 108, 6.35, 203));
            }
            }
            var ds = DirectShape.CreateElement(d, new ElementId(BuiltInCategory.OST_GenericModel));
            ds.ApplicationId = "PAG_Marinheiro"; ds.ApplicationDataId = tag;
            ds.SetShape(sol);
            try { ds.SetName("PAG Escada marinheiro " + e0.marca); } catch { }
            try { ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set("PAG EM | instância " + fi.Id); } catch { }
            return fi.Id + ": escada " + e0.marca + " ok (" + sol.Count + " sólidos)" + (err.Count > 0 ? " - NR-12: " + string.Join("; ", err) : "");
        }

        public static int LimpaOrfas(Document d)
        {
            var orfas = Formas(d).Where(x => !(d.GetElement(x.ApplicationDataId.Substring(PREFIXO.Length)) is FamilyInstance)).Select(x => x.Id).ToList();
            if (orfas.Count > 0) d.Delete(orfas);
            return orfas.Count;
        }
    }
}
