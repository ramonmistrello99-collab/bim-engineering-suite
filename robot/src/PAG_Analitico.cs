// BIM Engineering Suite - Analítico: gera o modelo analítico de estruturas metálicas no Revit 2025 e envia ao Robot (RobotOM).
// Painel "Analítico" na aba "RVT RM 1.1": Simular | Gerar analítico | Verificar | Enviar ao Robot.
// v1.2 (22/10/2026) - gerador 3D:
//  - níveis = agrupamento dos centroides das vigas horizontais (vários níveis); pilares contínuos divididos nos níveis;
//  - por nível: vigas na linha de pilares alinhadas ao eixo e levadas até o pilar (rotuladas); demais pontas prolongam
//    até pilar/viga/anel/arco (máx. 700 mm); anel completo dividido nos nós (barra que chega nele é rígida nessa ponta);
//    arco parcial com as pontas levadas ao pilar/viga mais próximo (máx. 300 mm), rotulado nas pontas;
//  - vigas inclinadas e contraventamentos: pontas no ponto de trabalho mais próximo (nó viga-pilar, máx. 700 mm) ou
//    na barra mais próxima (máx. 250 mm); rotulados nas pontas; ponta livre no chão vira apoio rotulado;
//  - base dos pilares engastada; pisos estruturais e chapas viram painéis no nível das vigas.
// RobotOM: I_BERV_NONE = preso, I_BERV_FIXED = LIBERADO (nome invertido). Unidades SI.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using RobotOM;
using Media = System.Windows.Media;
using Imaging = System.Windows.Media.Imaging;
using Wpf = System.Windows;

namespace PAGold.RevitTools.Analitico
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
        public const string Tab = "RVT RM 1.1", Panel = "Analítico";
        // Permite carregar os botões numa sessão já aberta (ex.: pelo MCP) sem reiniciar o Revit.
        public static string Attach(UIApplication application, string assemblyPath)
        {
            try { application.CreateRibbonTab(Tab); } catch (Autodesk.Revit.Exceptions.ArgumentException) { }
            var panel = application.GetRibbonPanels(Tab).FirstOrDefault(p => p.Name == Panel)
                ?? application.CreateRibbonPanel(Tab, Panel);
            Add(panel, assemblyPath);
            return string.Join(", ", panel.GetItems().Select(item => item.ItemText.Replace("\n", " ")));
        }
        public static void Add(RibbonPanel panel, string assemblyPath)
        {
            AddButton(panel, assemblyPath, "PAG_AN_Simular", "Simular", typeof(SimularCommand),
                "Mostra o analítico que seria gerado (níveis, prolongamentos, divisões, vínculos, painéis e pontas livres) sem alterar o modelo.");
            AddButton(panel, assemblyPath, "PAG_AN_Gerar", "Gerar\nanalítico", typeof(GerarCommand),
                "Cria as barras analíticas (pilares, vigas, inclinadas, contraventamentos, arcos) e os painéis dos pisos/chapas, associa ao físico, aplica as rótulas BIM Engineering Suite e os apoios. Uma transação (Ctrl+Z desfaz).");
            AddButton(panel, assemblyPath, "PAG_AN_Verificar", "Verificar", typeof(VerificarCommand),
                "Confere o analítico existente: pontas livres, nós, seções, associação ao físico, painéis e apoios. Seleciona as barras com problema.");
            AddButton(panel, assemblyPath, "PAG_AN_Ler", "Ler do\nRobot", typeof(LerRobotCommand),
                "Verifica os membros pela norma de aço do Robot (NBR 8800) e traz para o Revit: taxa de aproveitamento, perfil e status em parâmetros das vigas/pilares, cores na vista ativa (verde/amarelo/vermelho) e troca do tipo quando o perfil foi mudado no Robot.");
            AddButton(panel, assemblyPath, "PAG_AN_Robot", "Enviar ao\nRobot", typeof(EnviarRobotCommand),
                "Cria o modelo no Robot pela API (nós, barras, perfis da base do Robot, rótulas, apoios, painéis e caso PP), um membro (superbarra) por peça do Revit com o tipo 'PAG Viga contida nos nós' nas vigas, norma NBR 8800:2008, calcula o peso próprio e salva o .rtd na pasta Robot ao lado do .rvt.");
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
            button.Image = Icon(name, 16);
            button.LargeImage = Icon(name, 32);
        }
        public static System.Windows.Media.ImageSource Icon(string name, int pixels) => PAGold.RM.Icones.PorBotao(name, pixels);   // RM_Icones.cs (24/10/2026)
    }

    public class ProjectAvailable : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication application, CategorySet categories)
        { return application.ActiveUIDocument != null && !application.ActiveUIDocument.Document.IsFamilyDocument; }
    }

    // ------------------------------------------------------------------ planejamento (sem alterar o modelo)

    public class BarraPlano
    {
        public FamilyInstance Fisico; public AnalyticalStructuralRole Papel; public Curve Curva; public double Rot;
        public ReleaseType R0, R1;
    }
    public class PainelPlano
    {
        public Element Fisico; public CurveLoop Contorno; public List<CurveLoop> Aberturas = new List<CurveLoop>();
        public double EspessuraMm; public ElementId Material = ElementId.InvalidElementId; public bool Concreto; public double Z;
    }
    public class ApoioPlano { public XYZ Ponto; public bool Engaste; }

    public class Plano
    {
        public List<double> Niveis = new List<double>();
        public List<BarraPlano> Barras = new List<BarraPlano>();
        public List<PainelPlano> Paineis = new List<PainelPlano>();
        public List<ApoioPlano> Apoios = new List<ApoioPlano>();
        public List<string> Linhas = new List<string>();
        public List<string> Avisos = new List<string>();
        public int Nos, PontasLivres;
        public string Resumo()
        {
            return string.Format("Níveis: {0} | {1} nós | {2} barras analíticas | {3} painéis | {4} apoios ({5} engastes) | pontas livres: {6}",
                Niveis.Count == 0 ? "-" : string.Join(" / ", Niveis.Select(z => (z / 1000).ToString("0.000", CultureInfo.InvariantCulture))),
                Nos, Barras.Count, Paineis.Count, Apoios.Count, Apoios.Count(a => a.Engaste), PontasLivres);
        }
    }

    // vetor em mm
    public struct V
    {
        public double X, Y, Z;
        public V(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static V operator +(V a, V b) { return new V(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static V operator -(V a, V b) { return new V(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static V operator *(V a, double k) { return new V(a.X * k, a.Y * k, a.Z * k); }
        public double Dot(V b) { return X * b.X + Y * b.Y + Z * b.Z; }
        public double Len { get { return Math.Sqrt(X * X + Y * Y + Z * Z); } }
        public V Unit { get { var l = Len; return l < 1e-9 ? new V(0, 0, 0) : this * (1 / l); } }
        public double DistPlan(V b) { return Math.Sqrt((X - b.X) * (X - b.X) + (Y - b.Y) * (Y - b.Y)); }
        public static V Of(XYZ p) { return new V(p.X * 304.8, p.Y * 304.8, p.Z * 304.8); }
        public XYZ Xyz { get { return new XYZ(X / 304.8, Y / 304.8, Z / 304.8); } }
    }

    public static class Planejador
    {
        const double MM = 304.8;
        public const double TOL_NO = 10, TOL_COL = 60, TOL_EXT = 700, TOL_EXT_PILAR = 3000, TOL_ANEL = 40, PREF_PILAR = 80,
            TOL_NIVEL = 150, TOL_TOPO = 400, TOL_ARCO_PONTA = 300, TOL_WP = 700, TOL_LINHA = 250, TOL_PAINEL = 400;

        class Membro
        {
            public FamilyInstance Fi; public string Tipo; // P pilar | H horizontal reta | I inclinada | A arco parcial | R anel completo
            public AnalyticalStructuralRole Papel = AnalyticalStructuralRole.StructuralRoleBeam;
            public V A, B; public double Zc, Rot; public int Nivel = -1;
            public double Cx, Cy, R, A0, A1; public V Meio;
            public bool NaLinhaPilar; public double Desloc;
            public double[] Ext = new double[2]; public string[] Ponta = { "", "" };
            public double Len { get { return (B - A).Len; } }
        }
        static double Cr(double ax, double ay, double bx, double by) { return ax * by - ay * bx; }
        static double Ang(double x, double y, double cx, double cy) { var a = Math.Atan2(y - cy, x - cx); return a < 0 ? a + 2 * Math.PI : a; }
        static bool NoArco(Membro m, double ang, double tolRad)
        {
            if (m.Tipo == "R") return true;
            double a = ang; while (a < m.A0 - tolRad) a += 2 * Math.PI;
            return a <= m.A1 + tolRad;
        }

        public static Plano Planejar(Document doc)
        {
            var plano = new Plano();
            var mem = new List<Membro>();

            // ---- 1) leitura
            foreach (FamilyInstance fi in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().Cast<FamilyInstance>())
            {
                var lp = fi.Location as LocationPoint; var lc = fi.Location as LocationCurve;
                var bb = fi.get_BoundingBox(null);
                if (lp != null)
                    mem.Add(new Membro { Fi = fi, Tipo = "P", Papel = AnalyticalStructuralRole.StructuralRoleColumn, A = new V(lp.Point.X * MM, lp.Point.Y * MM, bb.Min.Z * MM), B = new V(lp.Point.X * MM, lp.Point.Y * MM, bb.Max.Z * MM), Rot = lp.Rotation });
                else if (lc != null && lc.Curve is Line)
                    mem.Add(new Membro { Fi = fi, Tipo = "I", Papel = AnalyticalStructuralRole.StructuralRoleColumn, A = V.Of(lc.Curve.GetEndPoint(0)), B = V.Of(lc.Curve.GetEndPoint(1)) });
                else plano.Avisos.Add("Pilar sem geometria suportada, ignorado: " + fi.Id.Value);
            }
            foreach (FamilyInstance fi in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().Cast<FamilyInstance>())
            {
                if (fi.StructuralType == StructuralType.NonStructural) continue;
                var lc = fi.Location as LocationCurve; if (lc == null) continue;
                var c = lc.Curve; var a = V.Of(c.GetEndPoint(0)); var b = V.Of(c.GetEndPoint(1));
                double h = 0;
                try { var s = fi.Symbol.GetStructuralSection(); var pi = s == null ? null : s.GetType().GetProperty("Height"); if (pi != null) h = (double)pi.GetValue(s) * MM; } catch { }
                var pz = fi.get_Parameter(BuiltInParameter.Z_JUSTIFICATION); int zj = pz == null ? 2 : pz.AsInteger();
                var rotP = fi.get_Parameter(BuiltInParameter.STRUCTURAL_BEND_DIR_ANGLE);
                var m = new Membro { Fi = fi, A = a, B = b, Rot = rotP == null ? 0 : rotP.AsDouble() };
                if (fi.StructuralType == StructuralType.Brace) m.Papel = AnalyticalStructuralRole.StructuralRoleMember;
                Func<double, double> Centro = z => zj == 0 ? z - h / 2 : zj == 3 ? z + h / 2 : z;
                var arc = c as Arc;
                if (arc != null)
                {
                    if (Math.Abs(arc.Normal.Z) < 0.99) { plano.Avisos.Add("Arco fora do plano horizontal, ignorado: " + fi.Id.Value); continue; }
                    m.Cx = arc.Center.X * MM; m.Cy = arc.Center.Y * MM; m.R = arc.Radius * MM; m.Zc = Centro(arc.Center.Z * MM);
                    if (c.Length * MM >= 0.98 * 2 * Math.PI * m.R) m.Tipo = "R";
                    else
                    {
                        m.Tipo = "A"; m.Meio = V.Of(c.Evaluate(0.5, true));
                        double a0 = Ang(a.X, a.Y, m.Cx, m.Cy), am = Ang(m.Meio.X, m.Meio.Y, m.Cx, m.Cy), a1 = Ang(b.X, b.Y, m.Cx, m.Cy);
                        Func<double, double, double> Ccw = (from, to) => { var d = to - from; while (d < 0) d += 2 * Math.PI; return d; };
                        if (Ccw(a0, am) < Ccw(a0, a1)) { m.A0 = a0; m.A1 = a0 + Ccw(a0, a1); }
                        else { m.A0 = a1; m.A1 = a1 + Ccw(a1, a0); var t = m.A; m.A = m.B; m.B = t; }
                    }
                }
                else if (c is Line)
                {
                    if (Math.Abs(a.Z - b.Z) <= TOL_NO) { m.Tipo = "H"; m.Zc = Centro((a.Z + b.Z) / 2); }
                    else m.Tipo = "I";
                }
                else { plano.Avisos.Add("Curva não suportada, ignorada: " + fi.Id.Value); continue; }
                mem.Add(m);
            }
            var pil = mem.Where(m => m.Tipo == "P").ToList();
            var horiz = mem.Where(m => m.Tipo == "H" || m.Tipo == "A" || m.Tipo == "R").ToList();
            var incl = mem.Where(m => m.Tipo == "I").ToList();
            if (mem.Count == 0) { plano.Avisos.Add("Nenhum pilar ou viga estrutural encontrado."); return plano; }

            // ---- 2) níveis (centroides das vigas horizontais e arcos agrupados)
            var zs = horiz.Select(m => m.Zc).OrderBy(z => z).ToList();
            var grupos = new List<List<double>>();
            foreach (var z in zs) { if (grupos.Count == 0 || z - grupos.Last().Last() > TOL_NIVEL) grupos.Add(new List<double>()); grupos.Last().Add(z); }
            plano.Niveis = grupos.Select(g => g[g.Count / 2]).ToList();
            foreach (var m in horiz)
            {
                int best = -1; double bd = double.MaxValue;
                for (int i = 0; i < plano.Niveis.Count; i++) { var d = Math.Abs(m.Zc - plano.Niveis[i]); if (d < bd) { bd = d; best = i; } }
                m.Nivel = best;
                if (bd > 120) plano.Avisos.Add(string.Format("Viga {0} com centroide {1:0} mm longe do nível {2:0}: conferir justificação/rotação no físico.", m.Fi.Id.Value, m.Zc, plano.Niveis[best]));
            }

            // ---- 3) topo analítico dos pilares = nível mais alto perto do topo físico
            foreach (var p in pil)
            {
                var cand = plano.Niveis.Where(z => z <= p.B.Z + TOL_TOPO && z >= p.B.Z - TOL_TOPO && z > p.A.Z + 500).ToList();
                if (cand.Count > 0) p.B = new V(p.B.X, p.B.Y, cand.Max());
            }

            var nos = new List<V>();
            Func<V, V> AddNo = q => { foreach (var n in nos) if ((n - q).Len <= TOL_NO) return n; nos.Add(q); return q; };

            // ---- 4) processamento em planta, nível a nível
            for (int L = 0; L < plano.Niveis.Count; L++)
            {
                double Lz = plano.Niveis[L];
                var ativos = pil.Where(p => p.A.Z - TOL_NO <= Lz && Lz <= p.B.Z + TOL_NO).ToList();
                var retas = horiz.Where(m => m.Nivel == L && m.Tipo == "H").ToList();
                var curvas = horiz.Where(m => m.Nivel == L && m.Tipo != "H").ToList();

                // 4a) alinhar ao eixo dos pilares que estão na linha da viga
                foreach (var v in retas)
                {
                    double Lv = v.A.DistPlan(v.B), ux = (v.B.X - v.A.X) / Lv, uy = (v.B.Y - v.A.Y) / Lv, nx = -uy, ny = ux;
                    var offs = new List<double>();
                    foreach (var p in ativos)
                    {
                        double dx = p.A.X - v.A.X, dy = p.A.Y - v.A.Y, t = dx * ux + dy * uy, d = dx * nx + dy * ny;
                        if (Math.Abs(d) <= TOL_COL && t >= -TOL_EXT_PILAR && t <= Lv + TOL_EXT_PILAR) offs.Add(d);
                    }
                    if (offs.Count > 0)
                    {
                        v.NaLinhaPilar = true; double mo = offs.Average(); v.Desloc = mo;
                        v.A = new V(v.A.X + mo * nx, v.A.Y + mo * ny, Lz); v.B = new V(v.B.X + mo * nx, v.B.Y + mo * ny, Lz);
                    }
                    else { v.A = new V(v.A.X, v.A.Y, Lz); v.B = new V(v.B.X, v.B.Y, Lz); }
                }

                // 4b) prolongar/aparar pontas das retas (geometria alinhada original: sem efeito de ordem)
                var orig = retas.ToDictionary(v => v, v => new[] { v.A, v.B });
                var novos = new Dictionary<Membro, V[]>();
                foreach (var v in retas)
                {
                    var g = orig[v]; var res = (V[])g.Clone();
                    double Lv = g[0].DistPlan(g[1]), dx0 = (g[1].X - g[0].X) / Lv, dy0 = (g[1].Y - g[0].Y) / Lv;
                    for (int k = 0; k < 2; k++)
                    {
                        double px = g[k].X, py = g[k].Y, ux = k == 0 ? -dx0 : dx0, uy = k == 0 ? -dy0 : dy0;
                        string ponta = null; double qx = px, qy = py, s = 0;
                        foreach (var r in curvas)
                        {
                            double fx = px - r.Cx, fy = py - r.Cy, d = Math.Sqrt(fx * fx + fy * fy);
                            if (Math.Abs(d - r.R) <= TOL_ANEL && NoArco(r, Ang(px, py, r.Cx, r.Cy), 0.05))
                            { qx = r.Cx + fx / d * r.R; qy = r.Cy + fy / d * r.R; ponta = r.Tipo == "R" ? "anel" : "arco"; break; }
                        }
                        if (ponta == null)
                        {
                            double best = double.MaxValue, bx = 0, by = 0, bestCol = double.MaxValue, cx = 0, cy = 0;
                            string lab = null, labCol = null;
                            double limCol = v.NaLinhaPilar ? TOL_EXT_PILAR : TOL_EXT;
                            foreach (var p in ativos)
                            {
                                double ex = p.A.X - px, ey = p.A.Y - py, t = ex * ux + ey * uy, perp = Math.Abs(Cr(ux, uy, ex, ey));
                                if (perp <= TOL_COL && t >= -TOL_COL && t <= limCol && t < bestCol) { bestCol = t; cx = p.A.X; cy = p.A.Y; labCol = "pilar " + p.Fi.Id.Value; }
                            }
                            foreach (var w in retas)
                            {
                                if (w == v) continue;
                                var hh = orig[w]; double Lw = hh[0].DistPlan(hh[1]), wx = (hh[1].X - hh[0].X) / Lw, wy = (hh[1].Y - hh[0].Y) / Lw;
                                double den = Cr(ux, uy, wx, wy); if (Math.Abs(den) < 1e-3) continue;
                                double ex = hh[0].X - px, ey = hh[0].Y - py;
                                double t = Cr(ex, ey, wx, wy) / den, tw = Cr(ex, ey, ux, uy) / den;
                                double limW = w.NaLinhaPilar ? TOL_EXT_PILAR : TOL_EXT;
                                if (tw >= -limW && tw <= Lw + limW && t >= -TOL_COL && t <= TOL_EXT && t < best) { best = t; bx = px + t * ux; by = py + t * uy; lab = "viga " + w.Fi.Id.Value; }
                            }
                            foreach (var r in curvas)
                            {
                                double fx = px - r.Cx, fy = py - r.Cy, bq = fx * ux + fy * uy, cq = fx * fx + fy * fy - r.R * r.R, disc = bq * bq - cq;
                                if (disc < 0) continue;
                                foreach (var t in new[] { -bq - Math.Sqrt(disc), -bq + Math.Sqrt(disc) })
                                    if (t >= -TOL_COL && t <= TOL_EXT && t < best && NoArco(r, Ang(px + t * ux, py + t * uy, r.Cx, r.Cy), 0.05))
                                    { best = t; bx = px + t * ux; by = py + t * uy; lab = r.Tipo == "R" ? "anel" : "arco"; }
                            }
                            if (labCol != null && (v.NaLinhaPilar || bestCol <= best + PREF_PILAR)) { qx = cx; qy = cy; s = bestCol; ponta = labCol; }
                            else if (lab != null) { qx = bx; qy = by; s = best; ponta = lab; }
                            else { ponta = "LIVRE"; plano.PontasLivres++; }
                        }
                        res[k] = new V(qx, qy, Lz); v.Ext[k] = s; v.Ponta[k] = ponta;
                    }
                    novos[v] = res;
                }
                foreach (var v in retas) { v.A = novos[v][0]; v.B = novos[v][1]; }

                // 4c) pontas dos arcos parciais: pilar ou viga mais próximos (máx. 300 mm), arco refeito pelos 3 pontos
                foreach (var r in curvas.Where(c => c.Tipo == "A"))
                {
                    var pts = new[] { r.A, r.B };
                    for (int k = 0; k < 2; k++)
                    {
                        var e = pts[k]; double best = TOL_ARCO_PONTA; V alvo = e; string lab = null;
                        foreach (var p in ativos) { var d = e.DistPlan(p.A); if (d <= best) { best = d; alvo = new V(p.A.X, p.A.Y, Lz); lab = "pilar " + p.Fi.Id.Value; } }
                        if (lab == null)
                            foreach (var w in retas)
                            {
                                var ab = w.B - w.A; double l2 = ab.X * ab.X + ab.Y * ab.Y; if (l2 < 1) continue;
                                double t = Math.Max(0, Math.Min(1, ((e.X - w.A.X) * ab.X + (e.Y - w.A.Y) * ab.Y) / l2));
                                var q = new V(w.A.X + ab.X * t, w.A.Y + ab.Y * t, Lz); var d = e.DistPlan(q);
                                if (d <= best) { best = d; alvo = q; lab = "viga " + w.Fi.Id.Value; }
                            }
                        if (lab == null) { lab = "LIVRE"; plano.PontasLivres++; alvo = new V(e.X, e.Y, Lz); }
                        pts[k] = alvo; r.Ponta[k] = lab; r.Ext[k] = (alvo - e).Len;
                    }
                    var mid = new V(r.Meio.X, r.Meio.Y, Lz);
                    var arc = Arc.Create(pts[0].Xyz, pts[1].Xyz, mid.Xyz);
                    r.A = pts[0]; r.B = pts[1]; r.Cx = arc.Center.X * MM; r.Cy = arc.Center.Y * MM; r.R = arc.Radius * MM; r.Meio = mid;
                    double a0 = Ang(r.A.X, r.A.Y, r.Cx, r.Cy), am = Ang(mid.X, mid.Y, r.Cx, r.Cy), a1 = Ang(r.B.X, r.B.Y, r.Cx, r.Cy);
                    Func<double, double, double> Ccw = (from, to) => { var d = to - from; while (d < 0) d += 2 * Math.PI; return d; };
                    if (Ccw(a0, am) < Ccw(a0, a1)) { r.A0 = a0; r.A1 = a0 + Ccw(a0, a1); }
                    else { r.A0 = a1; r.A1 = a1 + Ccw(a1, a0); var t = r.A; r.A = r.B; r.B = t; var tp = r.Ponta[0]; r.Ponta[0] = r.Ponta[1]; r.Ponta[1] = tp; }
                }

                // 4d) nós do nível
                foreach (var p in ativos) AddNo(new V(p.A.X, p.A.Y, Lz));
                foreach (var v in retas) { AddNo(v.A); AddNo(v.B); }
                foreach (var r in curvas.Where(c => c.Tipo == "A")) { AddNo(r.A); AddNo(r.B); }
            }

            // ---- 5) pilares: base e topo
            foreach (var p in pil) { AddNo(p.A); AddNo(p.B); }
            double zMin = pil.Count > 0 ? pil.Min(p => p.A.Z) : (nos.Count > 0 ? nos.Min(n => n.Z) : 0);

            // ---- 6) inclinadas e contraventamentos: ponto de trabalho ou barra mais próxima
            Func<IEnumerable<V[]>> Segmentos = () =>
                pil.Select(p => new[] { p.A, p.B })
                   .Concat(horiz.Where(m => m.Tipo == "H").Select(m => new[] { m.A, m.B }))
                   .Concat(incl.Select(m => new[] { m.A, m.B }));
            foreach (var m in incl)
            {
                var pts = new[] { m.A, m.B };
                var u = (m.B - m.A).Unit;
                for (int k = 0; k < 2; k++)
                {
                    var e = pts[k]; var dir = k == 0 ? u * -1 : u;
                    double best = double.MaxValue; V alvo = e; string lab = null;
                    foreach (var n in nos)
                    {
                        var d = (n - e).Len; if (d > TOL_WP || d >= best) continue;
                        if (d < 150 || (n - e).Unit.Dot(dir) > 0.5) { best = d; alvo = n; lab = "nó"; }
                    }
                    if (lab == null)
                    {
                        best = TOL_LINHA;
                        foreach (var sgm in Segmentos())
                        {
                            if (sgm[0].Equals(m.A) && sgm[1].Equals(m.B)) continue;
                            var ab = sgm[1] - sgm[0]; double l = ab.Len; if (l < 1) continue;
                            var ua = ab * (1 / l);
                            double t = Math.Max(-50, Math.Min(l + 50, (e - sgm[0]).Dot(ua)));
                            var q = sgm[0] + ua * Math.Max(0, Math.Min(l, t)); var d = (q - e).Len;
                            if (d < best) { best = d; alvo = q; lab = "barra"; }
                        }
                    }
                    if (lab == null)
                    {
                        if (e.Z <= zMin + 150) { lab = "apoio"; plano.Apoios.Add(new ApoioPlano { Ponto = e.Xyz, Engaste = false }); }
                        else { lab = "LIVRE"; plano.PontasLivres++; }
                    }
                    pts[k] = AddNo(alvo); m.Ponta[k] = lab; m.Ext[k] = (alvo - e).Len;
                }
                m.A = pts[0]; m.B = pts[1];
            }
            plano.Nos = nos.Count;

            // ---- 7) barras analíticas divididas nos nós
            Func<V, V, List<double>> Cortes = (a, b) =>
            {
                var ab = b - a; double l = ab.Len; if (l < 1) return new List<double> { 0 };
                var ua = ab * (1 / l);
                var ts = new List<double> { 0, l };
                foreach (var n in nos)
                {
                    double t = (n - a).Dot(ua); if (t <= TOL_NO || t >= l - TOL_NO) continue;
                    if ((a + ua * t - n).Len <= TOL_NO) ts.Add(t);
                }
                return ts.OrderBy(x => x).ToList();
            };
            Action<Membro, V, V, ReleaseType, ReleaseType> Reta = (m, a, b, r0, r1) =>
            {
                var ts = Cortes(a, b); var ua = (b - a).Unit;
                if (ts.Count < 2) { plano.Avisos.Add("Barra de comprimento zero ignorada: " + m.Fi.Id.Value); return; }
                for (int i = 0; i < ts.Count - 1; i++)
                    plano.Barras.Add(new BarraPlano
                    {
                        Fisico = m.Fi, Papel = m.Papel, Rot = m.Rot, Curva = Line.CreateBound((a + ua * ts[i]).Xyz, (a + ua * ts[i + 1]).Xyz),
                        R0 = i == 0 ? r0 : ReleaseType.Fixed, R1 = i == ts.Count - 2 ? r1 : ReleaseType.Fixed
                    });
            };
            plano.Linhas.Add("PILARES (base engastada, contínuos, divididos nos níveis)");
            foreach (var p in pil)
            {
                Reta(p, p.A, p.B, ReleaseType.Fixed, ReleaseType.Fixed);
                plano.Apoios.Add(new ApoioPlano { Ponto = p.A.Xyz, Engaste = true });
                plano.Linhas.Add(string.Format("  {0} {1} ({2:0},{3:0}) z {4:0} -> {5:0} | {6} trecho(s)", p.Fi.Id.Value, p.Fi.Symbol.Name, p.A.X, p.A.Y, p.A.Z, p.B.Z, Cortes(p.A, p.B).Count - 1));
            }
            for (int L = 0; L < plano.Niveis.Count; L++)
            {
                double Lz = plano.Niveis[L];
                plano.Linhas.Add(string.Format("NÍVEL {0:0} mm", Lz));
                foreach (var v in horiz.Where(m => m.Nivel == L && m.Tipo == "H"))
                {
                    var r0 = v.Ponta[0] == "anel" ? ReleaseType.Fixed : ReleaseType.Pinned; var r1 = v.Ponta[1] == "anel" ? ReleaseType.Fixed : ReleaseType.Pinned;
                    Reta(v, v.A, v.B, r0, r1);
                    plano.Linhas.Add(string.Format("  {0} {1} L={2:0}{3} | ponta0 {4:+0;-0;0} -> {5} | ponta1 {6:+0;-0;0} -> {7} | {8} trecho(s)", v.Fi.Id.Value, v.Fi.Symbol.Name, v.Len,
                        Math.Abs(v.Desloc) > 0.5 ? string.Format(" alinhada {0:+0;-0;0}", v.Desloc) : "", v.Ext[0], v.Ponta[0], v.Ext[1], v.Ponta[1], Cortes(v.A, v.B).Count - 1));
                }
                foreach (var r in horiz.Where(m => m.Nivel == L && m.Tipo != "H"))
                {
                    var angs = nos.Where(n => Math.Abs(n.Z - Lz) <= TOL_NO && Math.Abs(Math.Sqrt((n.X - r.Cx) * (n.X - r.Cx) + (n.Y - r.Cy) * (n.Y - r.Cy)) - r.R) <= TOL_ANEL)
                                  .Select(n => Ang(n.X, n.Y, r.Cx, r.Cy)).ToList();
                    var center = new XYZ(r.Cx / MM, r.Cy / MM, Lz / MM);
                    if (r.Tipo == "R")
                    {
                        angs = angs.OrderBy(x => x).ToList();
                        if (angs.Count < 2) { plano.Avisos.Add("Anel " + r.Fi.Id.Value + " com menos de 2 nós: não gerado."); continue; }
                        for (int i = 0; i < angs.Count; i++)
                        {
                            double a0 = angs[i], a1 = i == angs.Count - 1 ? angs[0] + 2 * Math.PI : angs[i + 1];
                            plano.Barras.Add(new BarraPlano { Fisico = r.Fi, Papel = r.Papel, Rot = 0, R0 = ReleaseType.Fixed, R1 = ReleaseType.Fixed, Curva = Arc.Create(center, r.R / MM, a0, a1, XYZ.BasisX, XYZ.BasisY) });
                        }
                        plano.Linhas.Add(string.Format("  ANEL {0} R={1:0}: {2} arcos contínuos", r.Fi.Id.Value, r.R, angs.Count));
                    }
                    else
                    {
                        var cortes = angs.Select(a => { while (a < r.A0) a += 2 * Math.PI; return a; }).Where(a => a > r.A0 + 1e-3 && a < r.A1 - 1e-3).Distinct().OrderBy(x => x).ToList();
                        var lim = new List<double> { r.A0 }; lim.AddRange(cortes); lim.Add(r.A1);
                        for (int i = 0; i < lim.Count - 1; i++)
                            plano.Barras.Add(new BarraPlano { Fisico = r.Fi, Papel = r.Papel, Rot = 0, Curva = Arc.Create(center, r.R / MM, lim[i], lim[i + 1], XYZ.BasisX, XYZ.BasisY),
                                R0 = i == 0 ? ReleaseType.Pinned : ReleaseType.Fixed, R1 = i == lim.Count - 2 ? ReleaseType.Pinned : ReleaseType.Fixed });
                        plano.Linhas.Add(string.Format("  ARCO {0} R={1:0} {2:0}° | ponta0 {3:+0;-0;0} -> {4} | ponta1 {5:+0;-0;0} -> {6} | {7} trecho(s)", r.Fi.Id.Value, r.R, (r.A1 - r.A0) * 180 / Math.PI, r.Ext[0], r.Ponta[0], r.Ext[1], r.Ponta[1], lim.Count - 1));
                    }
                }
            }
            plano.Linhas.Add("INCLINADAS / CONTRAVENTAMENTOS (rotulados nas pontas)");
            foreach (var m in incl)
            {
                Reta(m, m.A, m.B, ReleaseType.Pinned, ReleaseType.Pinned);
                plano.Linhas.Add(string.Format("  {0} {1} {2} L={3:0} | ponta0 {4:0} mm -> {5} | ponta1 {6:0} mm -> {7}", m.Fi.Id.Value, m.Fi.Symbol.Name,
                    m.Fi.StructuralType == StructuralType.Brace ? "contraventamento" : "inclinada", m.Len, m.Ext[0], m.Ponta[0], m.Ext[1], m.Ponta[1]));
            }

            // ---- 8) painéis: pisos estruturais e chapas
            var fisicos = new List<Element>();
            fisicos.AddRange(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).WhereElementIsNotElementType()
                .Where(e => { var p = e.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL); return p == null || p.AsInteger() == 1; }));
            fisicos.AddRange(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructConnectionPlates).WhereElementIsNotElementType());
            foreach (var e in fisicos)
            {
                bool placa = e.Category != null && e.Category.Id.Value == (long)BuiltInCategory.OST_StructConnectionPlates;
                var pp = Painel(doc, e, plano.Niveis);
                // placas de ligação (base, gusset) não são piso: só entra chapa horizontal com área >= 0,5 m²
                if (placa && (pp == null || AreaM2(pp.Contorno) < 0.5)) continue;
                if (pp == null) { plano.Avisos.Add("Piso sem face horizontal, ignorado: " + e.Id.Value); continue; }
                plano.Paineis.Add(pp);
                plano.Linhas.Add(string.Format("PAINEL {0} {1} e={2:0.0} mm {3} em z={4:0}", e.Id.Value, e.Name, pp.EspessuraMm, pp.Concreto ? "concreto" : "aço", pp.Z));
            }
            return plano;
        }

        static double AreaM2(CurveLoop cl)
        {
            var pts = cl.SelectMany(c => { var t = c.Tessellate(); return t.Take(t.Count - 1); }).ToList(); double a = 0;
            for (int i = 0; i < pts.Count; i++) { var p = pts[i]; var q = pts[(i + 1) % pts.Count]; a += p.X * q.Y - q.X * p.Y; }
            return Math.Abs(a / 2) * 0.09290304;
        }

        static PainelPlano Painel(Document doc, Element e, List<double> niveis)
        {
            if (e.get_BoundingBox(null) == null) return null;
            PlanarFace topo = null;
            var opt = new Options { ComputeReferences = false, DetailLevel = ViewDetailLevel.Fine };
            var geo = e.get_Geometry(opt); if (geo == null) return null;
            var solidos = new List<Solid>();
            foreach (var go in geo) { var s = go as Solid; if (s != null && s.Volume > 0) solidos.Add(s); var gi = go as GeometryInstance; if (gi != null) solidos.AddRange(gi.GetInstanceGeometry().OfType<Solid>().Where(x => x.Volume > 0)); }
            foreach (var s in solidos) foreach (Face f in s.Faces) { var pf = f as PlanarFace; if (pf != null && pf.FaceNormal.Z > 0.99 && (topo == null || pf.Area > topo.Area)) topo = pf; }
            if (topo == null) return null;
            var loops = topo.GetEdgesAsCurveLoops().ToList();
            Func<CurveLoop, double> Area = cl =>
            {
                var pts = cl.SelectMany(c => c.Tessellate().Take(c.Tessellate().Count - 1)).ToList(); double a = 0;
                for (int i = 0; i < pts.Count; i++) { var p = pts[i]; var q = pts[(i + 1) % pts.Count]; a += p.X * q.Y - q.X * p.Y; }
                return Math.Abs(a / 2);
            };
            var externo = loops.OrderByDescending(Area).First();
            double zTopo = topo.Origin.Z * MM;
            double esp = 0; ElementId mat = ElementId.InvalidElementId;
            var fl = e as Floor;
            if (fl != null)
            {
                var cs = fl.FloorType.GetCompoundStructure();
                if (cs != null) { esp = cs.GetWidth() * MM; int i = cs.StructuralMaterialIndex; if (i >= 0 && i < cs.LayerCount) mat = cs.GetMaterialId(i); }
            }
            if (esp <= 0) { var bb = e.get_BoundingBox(null); esp = (bb.Max.Z - bb.Min.Z) * MM; }
            if (mat == ElementId.InvalidElementId)
            {
                var pm = e.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM) ?? e.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM);
                if (pm != null && pm.StorageType == StorageType.ElementId) mat = pm.AsElementId();
            }
            var m = doc.GetElement(mat) as Material;
            string nm = m == null ? "" : (m.Name + " " + m.MaterialClass).ToLowerInvariant();
            bool concreto = nm.Contains("concr") || (fl != null && m == null);
            double z = zTopo - esp / 2;
            var perto = niveis.Where(n => Math.Abs(n - zTopo) <= TOL_PAINEL).OrderBy(n => Math.Abs(n - zTopo)).ToList();
            if (perto.Count > 0) z = perto[0];
            var tr = Transform.CreateTranslation(new XYZ(0, 0, (z - zTopo) / MM));
            var pp = new PainelPlano { Fisico = e, EspessuraMm = esp, Material = mat, Concreto = concreto, Z = z, Contorno = CurveLoop.CreateViaTransform(externo, tr) };
            foreach (var cl in loops.Where(l => l != externo)) pp.Aberturas.Add(CurveLoop.CreateViaTransform(cl, tr));
            return pp;
        }
    }

    // ------------------------------------------------------------------ comandos

    static class Ui
    {
        public static void Mostrar(string titulo, string principal, IEnumerable<string> detalhes)
        {
            var td = new TaskDialog("RVT RM 1.1 - " + titulo) { MainInstruction = titulo, MainContent = principal };
            var txt = string.Join("\n", detalhes);
            if (txt.Length > 0) td.ExpandedContent = txt.Length > 12000 ? txt.Substring(0, 12000) + "\n..." : txt;
            td.Show();
        }
    }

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

    [Transaction(TransactionMode.ReadOnly)]
    public class SimularCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var plano = Planejador.Planejar(data.Application.ActiveUIDocument.Document);
            Ui.Mostrar("Simular analítico", plano.Resumo() + (plano.Avisos.Count > 0 ? "\n\nAVISOS:\n" + string.Join("\n", plano.Avisos) : "") + "\n\nNada foi alterado.", plano.Linhas);
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class GerarCommand : IExternalCommand
    {
        const double TOL_PONTA = 2 / 304.8; // 2 mm

        static bool MesmaCurva(Curve a, Curve b)
        {
            if ((a is Arc) != (b is Arc)) return false;
            XYZ a0 = a.GetEndPoint(0), a1 = a.GetEndPoint(1), b0 = b.GetEndPoint(0), b1 = b.GetEndPoint(1);
            bool pontas = (a0.DistanceTo(b0) < TOL_PONTA && a1.DistanceTo(b1) < TOL_PONTA) || (a0.DistanceTo(b1) < TOL_PONTA && a1.DistanceTo(b0) < TOL_PONTA);
            if (!pontas) return false;
            return !(a is Arc) || a.Evaluate(0.5, true).DistanceTo(b.Evaluate(0.5, true)) < TOL_PONTA;
        }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var doc = data.Application.ActiveUIDocument.Document;
            var plano = Planejador.Planejar(doc);
            if (plano.Barras.Count == 0) { Ui.Mostrar("Gerar analítico", "Nada a gerar.", plano.Avisos); return Result.Cancelled; }
            var membrosExist = new FilteredElementCollector(doc).OfClass(typeof(AnalyticalMember)).Cast<AnalyticalMember>().ToList();
            var paineisExist = new FilteredElementCollector(doc).OfClass(typeof(AnalyticalPanel)).Cast<AnalyticalPanel>().ToList();
            bool atualizar = false;
            if (membrosExist.Count + paineisExist.Count > 0)
            {
                var td = new TaskDialog("RVT RM 1.1 - Gerar analítico")
                {
                    MainInstruction = "Já existem " + (membrosExist.Count + paineisExist.Count) + " elementos analíticos (barras/painéis) neste modelo.",
                    MainContent = plano.Resumo(),
                    CommonButtons = TaskDialogCommonButtons.Cancel
                };
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Atualizar (recomendado)", "Mantém as barras e painéis que não mudaram, com as rótulas e ajustes manuais; refaz só as peças que mudaram, cria as novas e apaga as que não existem mais.");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Recriar tudo", "Apaga todo o analítico e os apoios e gera de novo (perde ajustes manuais).");
                var r = td.Show();
                if (r == TaskDialogResult.CommandLink1) atualizar = true;
                else if (r != TaskDialogResult.CommandLink2) return Result.Cancelled;
            }
            if (plano.PontasLivres > 0)
            {
                var td = new TaskDialog("RVT RM 1.1 - Gerar analítico")
                {
                    MainInstruction = plano.PontasLivres + " ponta(s) livre(s) na simulação.",
                    MainContent = "O modelo vai ficar instável no Robot se essas pontas não forem ligadas. Gerar mesmo assim?\nUse Simular para ver quais.",
                    CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No, DefaultButton = TaskDialogResult.No
                };
                if (td.Show() != TaskDialogResult.Yes) return Result.Cancelled;
            }

            var erros = new List<string>();
            int nAssoc = 0, nApoios = 0, nPaineis = 0, nBarrasCriadas = 0, mantidos = 0, refeitos = 0, novos = 0, apagados = 0, apoiosMantidos = 0;
            var falhas = new RollBackFailures();
            TransactionStatus st;
            using (var t = new Transaction(doc, atualizar ? "PAG - Atualizar modelo analítico" : "PAG - Gerar modelo analítico"))
            {
                var o = t.GetFailureHandlingOptions(); o.SetFailuresPreprocessor(falhas); t.SetFailureHandlingOptions(o);
                t.Start();
                var mgr = AnalyticalToPhysicalAssociationManager.GetAnalyticalToPhysicalAssociationManager(doc);

                // analítico existente por peça física (associação ou "PAG fisico=" no Comentário)
                Func<Element, long> FisDe = e =>
                {
                    try { var s = mgr.GetAssociatedElementIds(e.Id); if (s != null && s.Count > 0) return s.First().Value; } catch { }
                    var pc = e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS); var txt = pc == null ? null : pc.AsString(); long v;
                    return txt != null && txt.StartsWith("PAG fisico=") && long.TryParse(txt.Substring(11), out v) ? v : -1;
                };
                var existPorFis = membrosExist.GroupBy(m => FisDe(m)).ToDictionary(g => g.Key, g => g.ToList());
                var painelPorFis = paineisExist.GroupBy(p => FisDe(p)).ToDictionary(g => g.Key, g => g.ToList());

                var manter = new HashSet<ElementId>();
                var barrasCriar = new List<BarraPlano>();
                var paineisCriar = new List<PainelPlano>();
                var fisicosRefazer = new HashSet<ElementId>();
                foreach (var g in plano.Barras.GroupBy(b => b.Fisico.Id))
                {
                    List<AnalyticalMember> ex;
                    if (atualizar && existPorFis.TryGetValue(g.Key.Value, out ex) && ex.Count == g.Count()
                        && g.All(b => ex.Any(e => MesmaCurva(e.GetCurve(), b.Curva))))
                    { foreach (var e in ex) manter.Add(e.Id); mantidos++; continue; }
                    if (atualizar && existPorFis.ContainsKey(g.Key.Value)) refeitos++; else novos++;
                    barrasCriar.AddRange(g); fisicosRefazer.Add(g.Key);
                }
                foreach (var p in plano.Paineis)
                {
                    List<AnalyticalPanel> ex;
                    if (atualizar && painelPorFis.TryGetValue(p.Fisico.Id.Value, out ex) && ex.Count == 1)
                    {
                        var c = ex[0].GetOuterContour(); var a = c.First().GetEndPoint(0); var b = p.Contorno.First().GetEndPoint(0);
                        bool igual = Math.Abs(c.GetExactLength() - p.Contorno.GetExactLength()) < 0.01 && Math.Abs(a.Z - b.Z) < TOL_PONTA
                                     && Math.Abs(ex[0].Thickness - p.EspessuraMm / 304.8) < TOL_PONTA;
                        if (igual) { manter.Add(ex[0].Id); mantidos++; continue; }
                    }
                    paineisCriar.Add(p); fisicosRefazer.Add(p.Fisico.Id);
                }
                // soltar associações antigas das peças refeitas e apagar o que não foi mantido
                foreach (var fid in fisicosRefazer) try { if (mgr.HasAssociation(fid)) mgr.RemoveAssociation(fid); } catch { }
                var apagar = membrosExist.Select(m => m.Id).Concat(paineisExist.Select(p => p.Id)).Where(id => !manter.Contains(id)).ToList();
                foreach (var id in apagar) { try { var f = FisDe(doc.GetElement(id)); if (f > 0 && mgr.HasAssociation(new ElementId(f)) && !fisicosRefazer.Contains(new ElementId(f))) mgr.RemoveAssociation(new ElementId(f)); } catch { } }
                if (apagar.Count > 0) { doc.Delete(apagar); doc.Regenerate(); }

                var porFisico = new Dictionary<ElementId, List<ElementId>>();
                var criados = new List<AnalyticalMember>();
                foreach (var b in barrasCriar)
                {
                    var am = AnalyticalMember.Create(doc, b.Curva);
                    am.StructuralRole = b.Papel;
                    try { am.SectionTypeId = b.Fisico.Symbol.Id; } catch (Exception ex) { erros.Add("seção " + b.Fisico.Id.Value + ": " + ex.Message); }
                    try { var pm = b.Fisico.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM); if (pm != null && pm.AsElementId() != ElementId.InvalidElementId) am.MaterialId = pm.AsElementId(); } catch (Exception ex) { erros.Add("material " + b.Fisico.Id.Value + ": " + ex.Message); }
                    try { am.CrossSectionRotation = b.Rot; } catch (Exception ex) { erros.Add("rotação " + b.Fisico.Id.Value + ": " + ex.Message); }
                    am.SetReleaseType(true, b.R0); am.SetReleaseType(false, b.R1);
                    if (!porFisico.ContainsKey(b.Fisico.Id)) porFisico[b.Fisico.Id] = new List<ElementId>();
                    porFisico[b.Fisico.Id].Add(am.Id);
                    criados.Add(am);
                }
                // um físico -> vários trechos: AddAssociation(conjunto, conjunto); a peça também fica no Comentário
                // de cada trecho ("PAG fisico=<id>"), que o Enviar ao Robot usa se a associação faltar
                foreach (var kv in porFisico)
                {
                    foreach (var id in kv.Value)
                        try { var pc = doc.GetElement(id).get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS); if (pc != null && !pc.IsReadOnly) pc.Set("PAG fisico=" + kv.Key.Value); } catch { }
                    try
                    {
                        if (kv.Value.Count == 1) mgr.AddAssociation(kv.Value[0], kv.Key);
                        else mgr.AddAssociation(new HashSet<ElementId>(kv.Value), new HashSet<ElementId> { kv.Key });
                        nAssoc++;
                    }
                    catch (Exception ex)
                    {
                        try { mgr.AddAssociation(kv.Value[0], kv.Key); erros.Add("associação parcial (só 1º trecho; os demais pelo Comentário) " + kv.Key.Value + ": " + ex.Message); nAssoc++; }
                        catch (Exception ex2) { erros.Add("associação " + kv.Key.Value + ": " + (ex2.InnerException ?? ex2).Message); }
                    }
                }
                foreach (var p in paineisCriar)
                {
                    try
                    {
                        var ap = AnalyticalPanel.Create(doc, p.Contorno);
                        ap.StructuralRole = AnalyticalStructuralRole.StructuralRoleFloor;
                        ap.Thickness = p.EspessuraMm / 304.8;
                        if (p.Material != ElementId.InvalidElementId) ap.MaterialId = p.Material;
                        foreach (var ab in p.Aberturas) try { AnalyticalOpening.Create(doc, ab, ap.Id); } catch (Exception ex) { erros.Add("abertura no painel " + p.Fisico.Id.Value + ": " + ex.Message); }
                        try { var pc = ap.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS); if (pc != null && !pc.IsReadOnly) pc.Set("PAG fisico=" + p.Fisico.Id.Value); } catch { }
                        try { mgr.AddAssociation(ap.Id, p.Fisico.Id); } catch (Exception ex) { erros.Add("associação painel " + p.Fisico.Id.Value + ": " + ex.Message); }
                        nPaineis++;
                    }
                    catch (Exception ex) { erros.Add("painel " + p.Fisico.Id.Value + ": " + ex.Message); }
                }
                // apoios: mantém o que já está no ponto; cria na ponta da barra analítica (nova ou mantida) que cai no ponto
                var bcs = new FilteredElementCollector(doc).OfClass(typeof(BoundaryConditions)).Cast<BoundaryConditions>()
                    .Select(bc => { XYZ p = null; try { p = bc.Point; } catch { } return p; }).Where(p => p != null).ToList();
                var todasBarras = criados.Concat(manter.Select(id => doc.GetElement(id)).OfType<AnalyticalMember>()).ToList();
                var getRef = typeof(AnalyticalMember).GetMethods().FirstOrDefault(m => m.Name == "GetReference" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(AnalyticalModelSelector));
                var newPbc = doc.Create.GetType().GetMethods().FirstOrDefault(m => m.Name == "NewPointBoundaryConditions");
                foreach (var ap in plano.Apoios)
                {
                    try
                    {
                        if (bcs.Any(p => p.DistanceTo(ap.Ponto) < TOL_PONTA)) { apoiosMantidos++; continue; }
                        if (getRef == null || newPbc == null) { erros.Add("API de apoio não encontrada - apoios não criados"); break; }
                        AnalyticalMember dono = null; AnalyticalCurveSelector lado = AnalyticalCurveSelector.StartPoint;
                        foreach (var am in todasBarras)
                        {
                            var c = am.GetCurve();
                            if (c.GetEndPoint(0).DistanceTo(ap.Ponto) < 0.005) { dono = am; lado = AnalyticalCurveSelector.StartPoint; break; }
                            if (c.GetEndPoint(1).DistanceTo(ap.Ponto) < 0.005) { dono = am; lado = AnalyticalCurveSelector.EndPoint; break; }
                        }
                        if (dono == null) { erros.Add("apoio sem barra no ponto " + V.Of(ap.Ponto).X.ToString("0") + "," + V.Of(ap.Ponto).Y.ToString("0")); continue; }
                        var rf = (Reference)getRef.Invoke(dono, new object[] { new AnalyticalModelSelector(dono.GetCurve(), lado) });
                        int idx = 0;
                        var args = newPbc.GetParameters().Select(pp =>
                        {
                            if (pp.ParameterType == typeof(Reference)) return (object)rf;
                            if (pp.ParameterType == typeof(TranslationRotationValue))
                                return (object)(idx++ < 3 || ap.Engaste ? TranslationRotationValue.Fixed : TranslationRotationValue.Release);
                            return (object)0.0;
                        }).ToArray();
                        newPbc.Invoke(doc.Create, args);
                        nApoios++;
                    }
                    catch (Exception ex) { erros.Add("apoio: " + (ex.InnerException ?? ex).Message); }
                }
                apagados = apagar.Count;
                st = t.Commit();
            }
            if (st != TransactionStatus.Committed)
            {
                Ui.Mostrar("Gerar analítico", "Nada foi alterado: o Revit emitiu avisos e a transação voltou.", falhas.Messages.Concat(erros));
                return Result.Failed;
            }
            string acao = atualizar
                ? string.Format("Atualizado: {0} peça(s)/painel(is) mantidos sem mexer, {1} peça(s) refeita(s), {2} nova(s); {3} elemento(s) analítico(s) apagado(s); {4} barras e {5} painéis criados; apoios: {6} mantidos, {7} novos.",
                    mantidos, refeitos, novos, apagados, nBarrasCriadas, nPaineis, apoiosMantidos, nApoios)
                : string.Format("Criados: {0} barras, {1} físicos associados, {2} painéis, {3} apoios.", plano.Barras.Count, nAssoc, nPaineis, nApoios);
            Ui.Mostrar("Gerar analítico", plano.Resumo() + "\n\n" + acao + (erros.Count > 0 ? "\n\nERROS:\n" + string.Join("\n", erros) : "") + "\nCtrl+Z desfaz.",
                plano.Avisos.Concat(plano.Linhas));
            return Result.Succeeded;
        }
    }


    [Transaction(TransactionMode.ReadOnly)]
    public class VerificarCommand : IExternalCommand
    {
        const double MM = 304.8;
        static string K(XYZ p) { return string.Format(CultureInfo.InvariantCulture, "{0:0},{1:0},{2:0}", Math.Round(p.X * MM), Math.Round(p.Y * MM), Math.Round(p.Z * MM)); }
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var uidoc = data.Application.ActiveUIDocument; var doc = uidoc.Document;
            var membros = new FilteredElementCollector(doc).OfClass(typeof(AnalyticalMember)).Cast<AnalyticalMember>().ToList();
            int nPaineis = new FilteredElementCollector(doc).OfClass(typeof(AnalyticalPanel)).GetElementCount();
            if (membros.Count == 0) { Ui.Mostrar("Verificar analítico", "Não há modelo analítico. Use Gerar analítico.", new string[0]); return Result.Cancelled; }
            var pontas = new Dictionary<string, List<AnalyticalMember>>();
            foreach (var m in membros)
                foreach (var k in new[] { 0, 1 })
                {
                    var key = K(m.GetCurve().GetEndPoint(k));
                    if (!pontas.ContainsKey(key)) pontas[key] = new List<AnalyticalMember>();
                    pontas[key].Add(m);
                }
            var apoios = new HashSet<string>();
            foreach (var bc in new FilteredElementCollector(doc).OfClass(typeof(BoundaryConditions)).Cast<BoundaryConditions>()) { try { apoios.Add(K(bc.Point)); } catch { } }
            var assoc = AnalyticalToPhysicalAssociationManager.GetAnalyticalToPhysicalAssociationManager(doc);
            var problemas = new List<string>(); var sel = new HashSet<ElementId>();
            foreach (var kv in pontas.Where(x => x.Value.Count == 1 && !apoios.Contains(x.Key)))
            { problemas.Add("Ponta livre em (" + kv.Key + ") mm: barra " + kv.Value[0].Id.Value); sel.Add(kv.Value[0].Id); }
            foreach (var m in membros.Where(m => m.SectionTypeId == ElementId.InvalidElementId)) { problemas.Add("Sem seção: " + m.Id.Value); sel.Add(m.Id); }
            foreach (var m in membros) { ElementId f = null; try { f = assoc.GetAssociatedElementId(m.Id); } catch { } if (f == null || f == ElementId.InvalidElementId) { problemas.Add("Sem físico associado: " + m.Id.Value); sel.Add(m.Id); } }
            var chaves = pontas.Keys.Select(k => k.Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray()).ToList();
            for (int i = 0; i < chaves.Count; i++)
                for (int j = i + 1; j < chaves.Count; j++)
                {
                    double d = Math.Sqrt(chaves[i].Zip(chaves[j], (a, b) => (a - b) * (a - b)).Sum());
                    if (d > 1 && d < 60) problemas.Add(string.Format("Nós a {0:0} mm um do outro sem ligar: ({1}) e ({2})", d, string.Join(",", chaves[i]), string.Join(",", chaves[j])));
                }
            if (apoios.Count == 0) problemas.Add("Nenhum apoio no modelo.");
            if (sel.Count > 0) uidoc.Selection.SetElementIds(sel.ToList());
            Ui.Mostrar("Verificar analítico",
                string.Format("{0} barras | {1} nós | {2} painéis | {3} apoios\n{4}", membros.Count, pontas.Count, nPaineis, apoios.Count,
                    problemas.Count == 0 ? "Tudo conectado: nenhuma ponta livre, todas as barras com seção e físico." : problemas.Count + " problema(s); barras selecionadas no modelo."),
                problemas);
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class EnviarRobotCommand : IExternalCommand
    {
        const double MM = 304.8;
        const int CORDAS_ARCO = 4;
        public const string TipoMembroViga = "PAG Viga contida nos nós";
        public static readonly string ModeloRobot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Autodesk\Revit\Addins\2025\PAG_Gold\PAG_Robot_Modelo.rtd");
        static readonly Dictionary<string, string[]> CandidatosBase = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "W150X18", new[] { "W 150x18", "W150x18", "W 6x12" } },
            { "U 6\" x 1ª alma", new[] { "C 6x8.2", "C6x8.2" } },
            { "U 3\" x 1ª alma", new[] { "C 3x4.1", "C3x4.1" } },
        };
        static double FyDe(string nome)
        {
            var n = (nome ?? "").ToUpperInvariant();
            return n.Contains("A572") ? 345e6 : n.Contains("A36") ? 250e6 : 250e6;
        }
        static double Prop(object o, string n) { var pi = o == null ? null : o.GetType().GetProperty(n); return pi == null ? 0 : (double)pi.GetValue(o); }
        static bool EhConcreto(Material m) { return m != null && (m.Name + " " + m.MaterialClass).ToLowerInvariant().Contains("concr"); }

        public static XYZ EixoFisico(FamilyInstance fi)
        {
            var lc = fi.Location as LocationCurve;
            if (lc != null) { var l = lc.Curve as Line; return l == null ? null : l.Direction.Normalize(); }
            return fi.Location is LocationPoint ? XYZ.BasisZ : null;
        }
        // normal da maior face plana paralela ao eixo = face externa da alma (W: qualquer das duas; U: a de trás)
        public static XYZ NormalAlma(FamilyInstance fi, XYZ eixo)
        {
            PlanarFace best = null;
            var geo = fi.get_Geometry(new Options { ComputeReferences = false, DetailLevel = ViewDetailLevel.Fine });
            if (geo == null) return null;
            var solidos = new List<Solid>();
            foreach (var go in geo)
            {
                var s = go as Solid; if (s != null && s.Volume > 0) solidos.Add(s);
                var gi = go as GeometryInstance; if (gi != null) solidos.AddRange(gi.GetInstanceGeometry().OfType<Solid>().Where(x => x.Volume > 0));
            }
            foreach (var s in solidos) foreach (Face f in s.Faces)
            {
                var pf = f as PlanarFace;
                if (pf != null && Math.Abs(pf.FaceNormal.DotProduct(eixo)) < 0.05 && (best == null || pf.Area > best.Area)) best = pf;
            }
            return best == null ? null : best.FaceNormal.Normalize();
        }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var doc = data.Application.ActiveUIDocument.Document;
            var membros = new FilteredElementCollector(doc).OfClass(typeof(AnalyticalMember)).Cast<AnalyticalMember>().ToList();
            var paineis = new FilteredElementCollector(doc).OfClass(typeof(AnalyticalPanel)).Cast<AnalyticalPanel>().ToList();
            if (membros.Count == 0) { Ui.Mostrar("Enviar ao Robot", "Não há modelo analítico. Use Gerar analítico.", new string[0]); return Result.Cancelled; }
            string pasta = string.IsNullOrEmpty(doc.PathName) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PAG_Robot") : Path.Combine(Path.GetDirectoryName(doc.PathName), "Robot");
            Directory.CreateDirectory(pasta);
            string rtd = Path.Combine(pasta, doc.Title + ".rtd");
            var log = new List<string>();

            IRobotApplication rob;
            try { rob = (IRobotApplication)Activator.CreateInstance(Type.GetTypeFromProgID("Robot.Application", true)); }
            catch (Exception ex) { Ui.Mostrar("Enviar ao Robot", "Não foi possível abrir o Robot pela API: " + ex.Message, new string[0]); return Result.Failed; }

            string aberto = rob.Project.IsActive != 0 ? rob.Project.FileName : null;
            if (!string.IsNullOrEmpty(aberto) && string.Equals(Path.GetFullPath(aberto), Path.GetFullPath(rtd), StringComparison.OrdinalIgnoreCase))
            { rob.Interactive = 0; rob.Project.Close(); log.Add("Projeto anterior deste modelo fechado e recriado: " + rtd); }
            else if (rob.Project.IsActive != 0 && rob.Project.Structure.Nodes.GetAll().Count > 0)
            {
                Ui.Mostrar("Enviar ao Robot", "O Robot já tem outro projeto aberto (" + (aberto ?? "sem nome") + "). Salve e feche esse projeto e clique de novo. Nada foi alterado.", new string[0]);
                return Result.Cancelled;
            }
            try
            {
                rob.Interactive = 0;
                // Modelo do Robot (vazio) com os tipos de membro da BIM Engineering Suite criados uma vez na interface:
                // a API não consegue gravar tipo de membro com contenções, então o projeto nasce dessa cópia.
                // painéis exigem projeto do tipo Casca (o Pórtico 3D recusa no cálculo); o tipo não muda depois de criado
                var tipoProj = paineis.Count > 0 ? IRobotProjectType.I_PT_SHELL : IRobotProjectType.I_PT_FRAME_3D;
                bool usouModelo = false;
                if (File.Exists(ModeloRobot))
                {
                    File.Copy(ModeloRobot, rtd, true);
                    rob.Project.Open(rtd);
                    if (rob.Project.Structure.Nodes.GetAll().Count > 0)
                    {
                        rob.Project.Close();
                        Ui.Mostrar("Enviar ao Robot", "O modelo " + ModeloRobot + " não está vazio (tem nós). Salve o modelo sem geometria, só com os tipos de membro.", new string[0]);
                        return Result.Cancelled;
                    }
                    if (paineis.Count > 0 && rob.Project.Type != IRobotProjectType.I_PT_SHELL)
                    { rob.Project.Close(); log.Add("O modelo do Robot é Pórtico 3D e este projeto tem painéis: criado projeto Casca sem o modelo (salve o modelo como Casca para servir aos dois)."); }
                    else { usouModelo = true; log.Add("Projeto criado a partir do modelo " + ModeloRobot); }
                }
                if (!usouModelo)
                {
                    rob.Project.New(tipoProj);
                    if (!File.Exists(ModeloRobot)) log.Add("Sem o modelo " + ModeloRobot + ": projeto novo (as vigas ficam com o tipo de membro padrão).");
                }
                log.Add("Tipo de projeto: " + (rob.Project.Type == IRobotProjectType.I_PT_SHELL ? "Casca (barras + painéis)" : "Pórtico 3D"));
                var str = rob.Project.Structure; var lab = str.Labels;
                try { rob.Project.Preferences.SetActiveCode(IRobotCodeType.I_CT_STEEL_STRUCTURES, "ABNT NBR 8800:2008"); } catch { }
                log.Add("Norma de aço: " + rob.Project.Preferences.GetActiveCode(IRobotCodeType.I_CT_STEEL_STRUCTURES));

                // materiais (barras e painéis)
                var nomeMat = new Dictionary<ElementId, string>();
                foreach (var mid in membros.Select(m => m.MaterialId).Concat(paineis.Select(p => p.MaterialId)).Distinct())
                {
                    var mat = doc.GetElement(mid) as Material;
                    bool conc = EhConcreto(mat);
                    string revit = mat == null ? (conc ? "Concreto" : "Aço") : mat.Name, nome = "PAG " + revit.Replace("ASTM ", "");
                    if (nomeMat.ContainsValue(nome)) { nomeMat[mid] = nome; continue; }
                    var l = lab.Create(IRobotLabelType.I_LT_MATERIAL, nome);
                    var md = (IRobotMaterialData)l.Data;
                    if (conc) { md.Type = IRobotMaterialType.I_MT_CONCRETE; md.E = 25e9; md.NU = 0.2; md.Kirchoff = 10.4e9; md.RO = 25000; md.LX = 1e-5; md.RE = 25e6; }
                    else { md.Type = IRobotMaterialType.I_MT_STEEL; md.E = 200e9; md.NU = 0.3; md.Kirchoff = 77e9; md.RO = 77010; md.LX = 1.2e-5; md.RE = FyDe(revit); }
                    lab.Store(l);
                    nomeMat[mid] = nome;
                    log.Add(conc ? string.Format("Material {0}: concreto E = 25 GPa (CONFERIR fck/Ecs)", nome) : string.Format("Material {0}: aço fy = {1:0} MPa", nome, md.RE / 1e6));
                }
                // seções por (tipo, material)
                var nomeSec = new Dictionary<string, string>();
                foreach (var grp in membros.GroupBy(m => m.SectionTypeId.Value + "|" + m.MaterialId.Value))
                {
                    var am = grp.First(); var sym = doc.GetElement(am.SectionTypeId) as FamilySymbol;
                    if (sym == null) { log.Add("Barra sem seção ignorada: " + am.Id.Value); continue; }
                    string nome = sym.Name.Replace("ª", "a").Replace("\"", "in") + " " + nomeMat[am.MaterialId].Replace("PAG ", "");
                    var l = lab.Create(IRobotLabelType.I_LT_BAR_SECTION, nome);
                    var sd = (IRobotBarSectionData)l.Data;
                    string origem = null; string[] cands;
                    if (CandidatosBase.TryGetValue(sym.Name, out cands))
                        foreach (var c in cands)
                            try { if (sd.LoadFromDBase(c) != 0 && sd.GetValue(IRobotBarSectionDataValue.I_BSDV_AX) > 0) { origem = "base Robot '" + c + "'"; break; } } catch { }
                    if (origem == null)
                    {
                        var s = sym.GetStructuralSection();
                        double h = Prop(s, "Height") * 0.3048, b = Prop(s, "Width") * 0.3048, tw = Prop(s, "WebThickness") * 0.3048, tf = Prop(s, "FlangeThickness") * 0.3048;
                        bool u = s != null && s.StructuralSectionGeneralShape.ToString() == "GeneralU";
                        sd.Type = u ? IRobotBarSectionType.I_BST_NS_C : IRobotBarSectionType.I_BST_NS_I;
                        sd.ShapeType = u ? IRobotBarSectionShapeType.I_BSST_USER_C_SHAPE : IRobotBarSectionShapeType.I_BSST_USER_I_BISYM;
                        var ns = sd.CreateNonstd(0);
                        ns.SetValue(u ? IRobotBarSectionNonstdDataValue.I_BSNDV_C_H : IRobotBarSectionNonstdDataValue.I_BSNDV_I_H, h);
                        ns.SetValue(u ? IRobotBarSectionNonstdDataValue.I_BSNDV_C_B : IRobotBarSectionNonstdDataValue.I_BSNDV_I_B, b);
                        ns.SetValue(u ? IRobotBarSectionNonstdDataValue.I_BSNDV_C_TW : IRobotBarSectionNonstdDataValue.I_BSNDV_I_TW, tw);
                        ns.SetValue(u ? IRobotBarSectionNonstdDataValue.I_BSNDV_C_TF : IRobotBarSectionNonstdDataValue.I_BSNDV_I_TF, tf);
                        sd.CalcNonstdGeometry();
                        origem = string.Format(CultureInfo.InvariantCulture, "por dimensões do Revit (h={0:0.#} b={1:0.#} tw={2:0.#} tf={3:0.#} mm) - CONFERIR", h * 1000, b * 1000, tw * 1000, tf * 1000);
                    }
                    sd.MaterialName = nomeMat[am.MaterialId];
                    lab.Store(l);
                    nomeSec[grp.Key] = nome;
                    log.Add(string.Format(CultureInfo.InvariantCulture, "Seção {0}: {1} | A = {2:0.00} cm²", nome, origem, sd.GetValue(IRobotBarSectionDataValue.I_BSDV_AX) * 1e4));
                }
                // rótulas (Revit Pinned = My e Mz livres)
                var preso = IRobotBarEndReleaseValue.I_BERV_NONE; var livre = IRobotBarEndReleaseValue.I_BERV_FIXED;
                Func<string, bool, bool, string> CriaLib = (nome, ini, fim) =>
                {
                    var l = lab.Create(IRobotLabelType.I_LT_BAR_RELEASE, nome);
                    var rd = (IRobotBarReleaseData)l.Data;
                    foreach (var e in new[] { new { N = rd.StartNode, Rot = ini }, new { N = rd.EndNode, Rot = fim } })
                    { e.N.UX = preso; e.N.UY = preso; e.N.UZ = preso; e.N.RX = preso; e.N.RY = e.Rot ? livre : preso; e.N.RZ = e.Rot ? livre : preso; }
                    lab.Store(l);
                    return nome;
                };
                string libIni = CriaLib("PAG Rotula-Engaste", true, false), libFim = CriaLib("PAG Engaste-Rotula", false, true), libAmb = CriaLib("PAG Rotula-Rotula", true, true);

                // nós e barras
                var nos = new Dictionary<string, int>();
                Func<XYZ, int> No = p =>
                {
                    string k = Math.Round(p.X * MM) + "," + Math.Round(p.Y * MM) + "," + Math.Round(p.Z * MM);
                    int n;
                    if (!nos.TryGetValue(k, out n)) { n = nos.Count + 1; nos[k] = n; str.Nodes.Create(n, p.X * 0.3048, p.Y * 0.3048, p.Z * 0.3048); }
                    return n;
                };
                var assoc = AnalyticalToPhysicalAssociationManager.GetAnalyticalToPhysicalAssociationManager(doc);
                var mapa = new StringBuilder("barraRobot;idAnaliticoRevit;idFisicoRevit;secao;liberacao\r\n");
                int nb = 0;
                var barrasPorPeca = new Dictionary<long, List<int>>();   // peça física Revit -> barras do Robot (negativo = corda de arco)
                var vigaPorPeca = new Dictionary<long, bool>();
                foreach (var m in membros)
                {
                    string key = m.SectionTypeId.Value + "|" + m.MaterialId.Value;
                    if (!nomeSec.ContainsKey(key)) continue;
                    var c = m.GetCurve();
                    var pts = new List<XYZ>();
                    if (c is Arc) for (int i = 0; i <= CORDAS_ARCO; i++) pts.Add(c.Evaluate((double)i / CORDAS_ARCO, true));
                    else { pts.Add(c.GetEndPoint(0)); pts.Add(c.GetEndPoint(1)); }
                    ElementId fis = null; try { fis = assoc.GetAssociatedElementId(m.Id); } catch { }
                    if (fis == null || fis == ElementId.InvalidElementId)
                    {
                        var pc = m.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS); var txt = pc == null ? null : pc.AsString(); long v;
                        if (txt != null && txt.StartsWith("PAG fisico=") && long.TryParse(txt.Substring(11), out v)) fis = new ElementId(v);
                    }
                    for (int i = 0; i < pts.Count - 1; i++)
                    {
                        nb++;
                        str.Bars.Create(nb, No(pts[i]), No(pts[i + 1]));
                        var bar = (IRobotBar)str.Bars.Get(nb);
                        bar.SetLabel(IRobotLabelType.I_LT_BAR_SECTION, nomeSec[key]);
                        bar.Gamma = m.CrossSectionRotation * 180 / Math.PI;
                        bool ri = i == 0 && m.GetReleaseType(true) == ReleaseType.Pinned, rf = i == pts.Count - 2 && m.GetReleaseType(false) == ReleaseType.Pinned;
                        string lib = ri && rf ? libAmb : ri ? libIni : rf ? libFim : null;
                        if (lib != null) bar.SetLabel(IRobotLabelType.I_LT_BAR_RELEASE, lib);
                        mapa.AppendLine(nb + ";" + m.Id.Value + ";" + (fis == null ? -1 : fis.Value) + ";" + nomeSec[key] + ";" + (lib ?? "-"));
                        long peca = fis == null || fis == ElementId.InvalidElementId ? -m.Id.Value : fis.Value;
                        if (!barrasPorPeca.ContainsKey(peca)) { barrasPorPeca[peca] = new List<int>(); vigaPorPeca[peca] = m.StructuralRole == AnalyticalStructuralRole.StructuralRoleBeam; }
                        if (c is Line) barrasPorPeca[peca].Add(nb); else barrasPorPeca[peca].Add(-nb);
                    }
                }
                // orientação dos perfis: alma do perfil físico x eixos locais do Robot
                // (W/I: y local ao longo da largura da mesa; U: Robot põe as abas no +y local quando VY > VPY)
                int nGiro = 0; var abasMaisY = new Dictionary<string, bool>();
                Func<int, XYZ> Ly = bn =>
                {
                    var x = (RobotGeoPoint3D)rob.CmpntFactory.Create(IRobotComponentType.I_CT_GEO_POINT_3D);
                    var y = (RobotGeoPoint3D)rob.CmpntFactory.Create(IRobotComponentType.I_CT_GEO_POINT_3D);
                    var z = (RobotGeoPoint3D)rob.CmpntFactory.Create(IRobotComponentType.I_CT_GEO_POINT_3D);
                    str.Bars.GetLCS(bn, x, y, z); return new XYZ(y.X, y.Y, y.Z);
                };
                foreach (var kv in barrasPorPeca)
                {
                    var fi = kv.Key > 0 ? doc.GetElement(new ElementId(kv.Key)) as FamilyInstance : null; if (fi == null) continue;
                    string forma = ""; try { var ss = fi.Symbol.GetStructuralSection(); forma = ss == null ? "" : ss.StructuralSectionGeneralShape.ToString(); } catch { }
                    if (forma != "GeneralI" && forma != "GeneralU") continue;
                    var eixo = EixoFisico(fi); var nAlma = eixo == null ? null : NormalAlma(fi, eixo);
                    if (nAlma == null) { log.Add("Orientação não conferida (sem face de alma): peça " + kv.Key); continue; }
                    foreach (int bn in kv.Value.Where(x => x > 0))
                    {
                        var bar = (IRobotBar)str.Bars.Get(bn);
                        double g0 = bar.Gamma, g = g0; var ly = Ly(bn);
                        if (Math.Abs(ly.DotProduct(nAlma)) < 0.5) { g += 90; bar.Gamma = g; ly = Ly(bn); }
                        if (forma == "GeneralU")
                        {
                            string lbl = bar.GetLabelName(IRobotLabelType.I_LT_BAR_SECTION); bool maisY;
                            if (!abasMaisY.TryGetValue(lbl, out maisY))
                            {
                                var sd = (IRobotBarSectionData)lab.Get(IRobotLabelType.I_LT_BAR_SECTION, lbl).Data;
                                maisY = sd.GetValue(IRobotBarSectionDataValue.I_BSDV_VY) >= sd.GetValue(IRobotBarSectionDataValue.I_BSDV_VPY); abasMaisY[lbl] = maisY;
                            }
                            var abaRobot = maisY ? ly : ly.Negate();
                            if (abaRobot.DotProduct(nAlma.Negate()) < 0) { g += 180; bar.Gamma = g; }   // face externa da alma aponta para fora; as abas, para o outro lado
                        }
                        if (Math.Abs(g - g0) > 0.1) { bar.Gamma = ((g % 360) + 360) % 360; nGiro++; }
                    }
                }
                log.Add("Orientação dos perfis (W/U) conferida pela alma do físico: " + nGiro + " barra(s) corrigida(s) no Robot.");
                // apoios: engaste ou rótula conforme a condição de contorno do Revit
                var supE = lab.Create(IRobotLabelType.I_LT_NODE_SUPPORT, "PAG Engaste"); var sE = (IRobotNodeSupportData)supE.Data;
                sE.UX = 1; sE.UY = 1; sE.UZ = 1; sE.RX = 1; sE.RY = 1; sE.RZ = 1; lab.Store(supE);
                var supR = lab.Create(IRobotLabelType.I_LT_NODE_SUPPORT, "PAG Rotula"); var sR = (IRobotNodeSupportData)supR.Data;
                sR.UX = 1; sR.UY = 1; sR.UZ = 1; sR.RX = 0; sR.RY = 0; sR.RZ = 0; lab.Store(supR);
                int nE = 0, nR = 0;
                foreach (var bc in new FilteredElementCollector(doc).OfClass(typeof(BoundaryConditions)).Cast<BoundaryConditions>())
                {
                    XYZ p = null; try { p = bc.Point; } catch { }
                    if (p == null) continue;
                    // rótula = algum parâmetro interno de rotação do apoio com valor "Release"
                    bool rotula = bc.Parameters.Cast<Parameter>().Any(pr =>
                    {
                        var d = pr.Definition as InternalDefinition; if (d == null || pr.StorageType != StorageType.Integer) return false;
                        var n = d.BuiltInParameter.ToString();
                        return n.StartsWith("BOUNDARY") && n.Contains("ROT") && pr.AsInteger() == (int)TranslationRotationValue.Release;
                    });
                    ((IRobotNode)str.Nodes.Get(No(p))).SetLabel(IRobotLabelType.I_LT_NODE_SUPPORT, rotula ? "PAG Rotula" : "PAG Engaste");
                    if (rotula) nR++; else nE++;
                }
                // painéis (contorno do Revit, espessura constante)
                int nPan = 0;
                foreach (var ap in paineis)
                {
                    try
                    {
                        var cl = ap.GetOuterContour();
                        var pts = new List<XYZ>();
                        foreach (var c in cl) { var tess = c is Line ? new List<XYZ> { c.GetEndPoint(0) } : c.Tessellate().Take(c.Tessellate().Count - 1).ToList(); pts.AddRange(tess); }
                        if (pts.Count < 3) continue;
                        double t = ap.Thickness * 0.3048;
                        string mat = nomeMat.ContainsKey(ap.MaterialId) ? nomeMat[ap.MaterialId] : nomeMat.Values.First();
                        string nomeEsp = string.Format(CultureInfo.InvariantCulture, "PAG e={0:0.#} {1}", t * 1000, mat.Replace("PAG ", ""));
                        if (!lab.IsAvailable(IRobotLabelType.I_LT_PANEL_THICKNESS, nomeEsp))
                        {
                            var l = lab.Create(IRobotLabelType.I_LT_PANEL_THICKNESS, nomeEsp);
                            var th = (IRobotThicknessData)l.Data;
                            th.MaterialName = mat; th.ThicknessType = IRobotThicknessType.I_TT_HOMOGENEOUS;
                            var hd = (IRobotThicknessHomoData)th.Data; hd.Type = IRobotThicknessHomoType.I_THT_CONSTANT; hd.ThickConst = t;
                            lab.Store(l);
                        }
                        var pa = (RobotPointsArray)rob.CmpntFactory.Create(IRobotComponentType.I_CT_POINTS_ARRAY);
                        pa.SetSize(pts.Count);
                        for (int i = 0; i < pts.Count; i++) pa.Set(i + 1, pts[i].X * 0.3048, pts[i].Y * 0.3048, pts[i].Z * 0.3048);
                        int on = str.Objects.FreeNumber;
                        str.Objects.CreateContour(on, pa);
                        var obj = (IRobotObjObject)str.Objects.Get(on);
                        obj.Main.Attribs.Meshed = 1;
                        obj.SetLabel(IRobotLabelType.I_LT_PANEL_THICKNESS, nomeEsp);
                        obj.Initialize(); obj.Update();
                        ElementId fis = null; try { fis = assoc.GetAssociatedElementId(ap.Id); } catch { }
                        mapa.AppendLine(on + ";painel;" + (fis == null ? -1 : fis.Value) + ";" + nomeEsp + ";-");
                        nPan++;
                    }
                    catch (Exception ex) { log.Add("Painel " + ap.Id.Value + ": " + ex.Message); }
                }
                if (paineis.Count > 0) log.Add(string.Format("Painéis: {0} de {1} criados no Robot", nPan, paineis.Count));

                // membros de dimensionamento: uma superbarra por peça física (comprimento real do Revit)
                // + tipo de membro de viga contida nos nós (criado pelo usuário no modelo do Robot)
                bool temTipo = false; try { temTipo = lab.IsAvailable(IRobotLabelType.I_LT_MEMBER_TYPE, TipoMembroViga); } catch { }
                int nSuper = 0, nTipo = 0; var semSuper = new List<string>();
                foreach (var kv in barrasPorPeca)
                {
                    if (kv.Value.Any(x => x < 0)) { semSuper.Add(kv.Key + " (arco: fica em " + kv.Value.Count + " barras)"); continue; }
                    int alvo = kv.Value[0];
                    if (kv.Value.Count > 1)
                    {
                        try
                        {
                            int sbn = str.Bars.FreeNumber;
                            str.Bars.CreateSuperBar(sbn, string.Join(" ", kv.Value));
                            if (((IRobotBar)str.Bars.Get(sbn)).Length > 0) { alvo = sbn; nSuper++; mapa.AppendLine(sbn + ";superbarra;" + kv.Key + ";" + string.Join(" ", kv.Value) + ";-"); }
                            else { str.Bars.Delete(sbn); semSuper.Add(kv.Key + " (superbarra inválida)"); alvo = -1; }
                        }
                        catch (Exception ex) { semSuper.Add(kv.Key + " (" + ex.Message + ")"); alvo = -1; }
                    }
                    if (alvo > 0 && temTipo && vigaPorPeca[kv.Key])
                        try { ((IRobotBar)str.Bars.Get(alvo)).SetLabel(IRobotLabelType.I_LT_MEMBER_TYPE, TipoMembroViga); nTipo++; }
                        catch (Exception ex) { log.Add("Tipo de membro na barra " + alvo + ": " + ex.Message); }
                }
                log.Add(string.Format("Membros: {0} superbarras (peças do Revit em vários trechos); tipo '{1}' aplicado em {2} vigas{3}",
                    nSuper, TipoMembroViga, nTipo, temTipo ? "" : " (tipo não existe no projeto: vigas com o tipo padrão)"));
                foreach (var s in semSuper) log.Add("Peça sem superbarra: " + s);

                // caso PP
                var cs = str.Cases.CreateSimple(1, "PP", IRobotCaseNature.I_CN_PERMANENT, IRobotCaseAnalizeType.I_CAT_STATIC_LINEAR);
                var rec = (IRobotLoadRecord)cs.Records.Get(cs.Records.New(IRobotLoadRecordType.I_LRT_DEAD));
                rec.SetValue((short)IRobotDeadRecordValues.I_DRV_Z, -1);
                rec.SetValue((short)IRobotDeadRecordValues.I_DRV_ENTIRE_STRUCTURE, 1);

                // cálculo e checagem de estabilidade (peso próprio)
                try { var gp = rob.Project.CalcEngine.GenerationParams; gp.GenerateNodes_BarsAndFiniteElems = true; } catch { }
                rob.Project.CalcEngine.Calculate();
                double somaFz = 0, maxUz = 0; int nMax = 0;
                var todos = str.Nodes.GetAll();
                for (int i = 1; i <= todos.Count; i++)
                {
                    int n = ((IRobotNode)todos.Get(i)).Number;
                    try { somaFz += str.Results.Nodes.Reactions.Value(n, 1).FZ; } catch { }
                    try { var d = str.Results.Nodes.Displacements.Value(n, 1); if (Math.Abs(d.UZ) > Math.Abs(maxUz)) { maxUz = d.UZ; nMax = n; } } catch { }
                }
                bool estavel = Math.Abs(maxUz) < 0.5; // 500 mm sob peso próprio = mecanismo
                rob.Project.SaveAs(rtd);
                File.WriteAllText(Path.ChangeExtension(rtd, ".mapa.csv"), mapa.ToString(), Encoding.UTF8);
                rob.Interactive = 1; rob.Visible = 1; rob.UserControl = true;

                Ui.Mostrar("Enviar ao Robot",
                    string.Format(CultureInfo.InvariantCulture, "{0} nós | {1} barras | {2} painéis | apoios: {3} engastes, {4} rótulas | {5} membros (superbarras) | {6} vigas com '{7}' | caso 1 PP\nPeso próprio: reações = {8:0.00} kN | flecha máx = {9:0.0} mm (nó {10})\n{11}\n\nSalvo: {12}",
                        nos.Count, nb, nPan, nE, nR, nSuper, nTipo, TipoMembroViga, somaFz / 1000, maxUz * 1000, nMax,
                        estavel ? "Modelo estável." : "ATENÇÃO: deslocamento absurdo = mecanismo (rótulas/ligações). Use Verificar e confira as rótulas.", rtd),
                    log);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                try { rob.Interactive = 1; rob.Visible = 1; rob.UserControl = true; } catch { }
                Ui.Mostrar("Enviar ao Robot", "Erro na API do Robot: " + ex.Message, log);
                return Result.Failed;
            }
        }
    }

    // ------------------------------------------------------------------ volta do Robot para o Revit

    [Transaction(TransactionMode.Manual)]
    public class LerRobotCommand : IExternalCommand
    {
        const string P_TAXA = "PAG Taxa Robot", P_PERFIL = "PAG Perfil Robot", P_STATUS = "PAG Status Robot", P_CASO = "PAG Caso Robot";
        class Res { public double Taxa; public string Perfil, Caso; public bool Instavel; }
        static string Norm(string s) { return new string((s ?? "").ToUpperInvariant().Replace(',', '.').Where(ch => !char.IsWhiteSpace(ch)).ToArray()); }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var uiapp = data.Application; var doc = uiapp.ActiveUIDocument.Document;
            string pasta = string.IsNullOrEmpty(doc.PathName) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PAG_Robot") : Path.Combine(Path.GetDirectoryName(doc.PathName), "Robot");
            string rtd = Path.Combine(pasta, doc.Title + ".rtd"), mapaArq = Path.ChangeExtension(rtd, ".mapa.csv");
            if (!File.Exists(rtd) || !File.Exists(mapaArq)) { Ui.Mostrar("Ler do Robot", "Não achei " + rtd + " e o .mapa.csv. Use Enviar ao Robot primeiro.", new string[0]); return Result.Cancelled; }

            // mapa barra do Robot -> peça física do Revit e seção original
            var fisDe = new Dictionary<int, long>(); var secOrig = new Dictionary<int, string>(); var analDe = new Dictionary<int, long>();
            foreach (var l in File.ReadAllLines(mapaArq, Encoding.UTF8).Skip(1))
            {
                var c = l.Split(';'); int nb; long a, f;
                if (c.Length < 4 || !int.TryParse(c[0].Trim(), out nb) || !long.TryParse(c[1], out a) || !long.TryParse(c[2], out f)) continue;
                fisDe[nb] = f; secOrig[nb] = c[3]; analDe[nb] = a;
            }
            // diferenças Robot x Revit (geometria não volta: o Revit é o modelo-mestre; o relatório diz o que replicar)
            var soNoRobot = new List<string>(); var apagadasNoRobot = new List<int>(); var barPts = new Dictionary<int, XYZ[]>();
            var soNoRobotPts = new List<XYZ[]>();   // pontas (mm) das barras que só existem no Robot, para desenhar no Revit
            var soNoRobotSec = new List<string>();  // seção (etiqueta do Robot) de cada uma, na mesma ordem
            var log = new List<string>();
            IRobotApplication rob;
            try { rob = (IRobotApplication)Activator.CreateInstance(Type.GetTypeFromProgID("Robot.Application", true)); }
            catch (Exception ex) { Ui.Mostrar("Ler do Robot", "Não foi possível abrir o Robot pela API: " + ex.Message, new string[0]); return Result.Failed; }
            var porFis = new Dictionary<long, List<KeyValuePair<int, Res>>>();
            var secAtual = new Dictionary<int, string>();
            try
            {
                string aberto = rob.Project.IsActive != 0 ? rob.Project.FileName : null;
                if (string.IsNullOrEmpty(aberto) || !string.Equals(Path.GetFullPath(aberto), Path.GetFullPath(rtd), StringComparison.OrdinalIgnoreCase))
                {
                    if (rob.Project.IsActive != 0 && rob.Project.Structure.Nodes.GetAll().Count > 0)
                    { Ui.Mostrar("Ler do Robot", "O Robot está com outro projeto aberto (" + (aberto ?? "sem nome") + "). Salve e feche esse projeto, ou abra " + rtd + ", e clique de novo.", new string[0]); return Result.Cancelled; }
                    rob.Project.Open(rtd);
                }
                rob.Visible = 1; rob.UserControl = true;
                var str = rob.Project.Structure;
                if (str.Results.Available == 0) { rob.Interactive = 0; rob.Project.CalcEngine.Calculate(); rob.Interactive = 1; log.Add("Cálculo refeito no Robot (não havia resultados)."); }
                var casos = new List<int>(); var cs = str.Cases.GetAll();
                for (int i = 1; i <= cs.Count; i++) casos.Add(((IRobotCase)cs.Get(i)).Number);

                // verificação de aço pela norma ativa do Robot (RDim)
                var dim = (IRDimServer)rob.Kernel.GetExtension("RDimServer");
                dim.Mode = IRDimServerMode.I_DSM_STEEL;
                var eng = dim.CalculEngine; var par = eng.GetCalcParam(); var conf = eng.GetCalcConf();
                var st = dim.Connection.GetStream();
                st.Clear(); st.WriteText("all"); par.SetObjsList(IRDimCalcParamVerifType.I_DCPVT_MEMBERS_VERIF, st);
                par.SetLimitState(IRDimCalcParamLimitStateType.I_DCPLST_ULTIMATE, 1); par.SetLimitState(IRDimCalcParamLimitStateType.I_DCPLST_SERVICEABILITY, 0);
                st.Clear(); st.WriteText(string.Join(" ", casos)); par.SetLoadsList(st);
                eng.SetCalcParam(par); eng.SetCalcConf(conf);
                eng.Solve(null);
                var res = eng.Results();
                log.Add("Verificação: " + res.CodeName + " | " + res.ObjectsCount + " membros | casos " + string.Join(" ", casos));
                for (int i = 0; i < res.ObjectsCount; i++)
                {
                    int no = res.ObjectUsrNo(i);
                    var r = (IRDimDetailedRes)res.Get(no);
                    long f; if (!fisDe.TryGetValue(no, out f) || f <= 0) continue;
                    if (!porFis.ContainsKey(f)) porFis[f] = new List<KeyValuePair<int, Res>>();
                    porFis[f].Add(new KeyValuePair<int, Res>(no, new Res { Taxa = r.Ratio, Perfil = r.ProfileName, Caso = r.GovernCaseName, Instavel = r.ResOfCalc == IRDimMembCalcRetValue.I_DMCRV_INSTABILITY }));
                }
                foreach (var nb in fisDe.Keys) try { secAtual[nb] = ((IRobotBar)str.Bars.Get(nb)).GetLabelName(IRobotLabelType.I_LT_BAR_SECTION); } catch { }
                var todas = str.Bars.GetAll(); var noRobot = new HashSet<int>();
                for (int i = 1; i <= todas.Count; i++)
                {
                    var b = (IRobotBar)todas.Get(i); if (b.IsSuperBar) continue;
                    noRobot.Add(b.Number);
                    var n1 = (IRobotNode)str.Nodes.Get(b.StartNode); var n2 = (IRobotNode)str.Nodes.Get(b.EndNode);
                    var p1 = new XYZ(n1.X * 1000, n1.Y * 1000, n1.Z * 1000); var p2 = new XYZ(n2.X * 1000, n2.Y * 1000, n2.Z * 1000);
                    barPts[b.Number] = new[] { p1, p2 };
                    if (!fisDe.ContainsKey(b.Number))
                    {
                        string sec = ""; try { sec = b.GetLabelName(IRobotLabelType.I_LT_BAR_SECTION); } catch { }
                        soNoRobot.Add(string.Format(CultureInfo.InvariantCulture, "barra {0} ({1}): ({2:0},{3:0},{4:0}) -> ({5:0},{6:0},{7:0}) mm, L = {8:0} mm",
                            b.Number, sec, p1.X, p1.Y, p1.Z, p2.X, p2.Y, p2.Z, p1.DistanceTo(p2)));
                        soNoRobotPts.Add(new[] { p1, p2 }); soNoRobotSec.Add(sec);
                    }
                }
                apagadasNoRobot.AddRange(fisDe.Keys.Where(nb => !noRobot.Contains(nb)));
            }
            catch (Exception ex) { Ui.Mostrar("Ler do Robot", "Erro na API do Robot: " + ex.Message, log); return Result.Failed; }

            // lado do Revit: peças apagadas no Robot, peças apagadas no Revit, analítico novo e barras movidas no Robot
            var dif = new List<string>(); var selecionar = new HashSet<ElementId>(); var apagadasIds = new HashSet<ElementId>();
            foreach (var g in apagadasNoRobot.GroupBy(nb => fisDe[nb]))
            {
                var e = doc.GetElement(new ElementId(g.Key)) as FamilyInstance;
                dif.Add(string.Format("APAGADA NO ROBOT: barra(s) {0} da peça Revit {1}{2} - apague/ajuste no Revit se for intencional", string.Join(",", g), g.Key, e == null ? "" : " (" + e.Symbol.Name + ")"));
                if (e != null) { selecionar.Add(e.Id); apagadasIds.Add(e.Id); }
            }
            foreach (var s in soNoRobot) dif.Add("SÓ NO ROBOT (criada lá): " + s + " - modele no Revit e use Gerar > Atualizar");
            foreach (var f in fisDe.Values.Distinct().Where(f => f > 0 && doc.GetElement(new ElementId(f)) == null))
                dif.Add("APAGADA NO REVIT depois do envio: peça " + f + " ainda está no Robot - use Gerar > Atualizar e Enviar ao Robot");
            var analAtuais = new FilteredElementCollector(doc).OfClass(typeof(AnalyticalMember)).Cast<AnalyticalMember>().ToList();
            var enviados = new HashSet<long>(analDe.Values);
            foreach (var am in analAtuais.Where(am => !enviados.Contains(am.Id.Value)))
            {
                var c = am.GetCurve(); var a = V.Of(c.GetEndPoint(0)); var b = V.Of(c.GetEndPoint(1));
                dif.Add(string.Format(CultureInfo.InvariantCulture, "SÓ NO REVIT (gerada depois do último envio): barra analítica {0} ({1:0},{2:0},{3:0}) -> ({4:0},{5:0},{6:0}) mm - use Enviar ao Robot", am.Id.Value, a.X, a.Y, a.Z, b.X, b.Y, b.Z));
            }
            var porAnal = analAtuais.ToDictionary(am => am.Id.Value);
            foreach (var g in analDe.Where(kv => barPts.ContainsKey(kv.Key)).GroupBy(kv => kv.Value).Where(g => g.Count() == 1))
            {
                AnalyticalMember am; if (!porAnal.TryGetValue(g.Key, out am) || !(am.GetCurve() is Line)) continue;
                int nb = g.First().Key; var c = am.GetCurve(); var r0 = c.GetEndPoint(0) * 304.8; var r1 = c.GetEndPoint(1) * 304.8; var rb = barPts[nb];
                double d = Math.Min(Math.Max(r0.DistanceTo(rb[0]), r1.DistanceTo(rb[1])), Math.Max(r0.DistanceTo(rb[1]), r1.DistanceTo(rb[0])));
                if (d > 10)
                {
                    dif.Add(string.Format(CultureInfo.InvariantCulture, "MOVIDA NO ROBOT: barra {0} (peça Revit {1}) deslocada até {2:0} mm em relação ao analítico do Revit", nb, fisDe[nb], d));
                    var e = doc.GetElement(new ElementId(fisDe[nb])); if (e != null) selecionar.Add(e.Id);
                }
            }
            if (dif.Count > 0)
                try { File.WriteAllLines(Path.ChangeExtension(rtd, ".diferencas.txt"), new[] { "Diferenças Robot x Revit - " + DateTime.Now.ToString("dd/MM/yyyy HH:mm") }.Concat(dif), Encoding.UTF8); } catch { }

            // barras criadas no Robot: só voltam ao Revit com um tipo que JÁ existe no Revit e que foi o que gerou
            // aquela seção no envio (etiqueta do Robot -> tipo do Revit pelo .mapa.csv). Nenhum perfil novo é criado.
            var tipoViga = new Dictionary<string, FamilySymbol>(); var tipoPilar = new Dictionary<string, FamilySymbol>();
            foreach (var kv in secOrig)
            {
                long f; if (!fisDe.TryGetValue(kv.Key, out f) || f <= 0) continue;
                var fi = doc.GetElement(new ElementId(f)) as FamilyInstance; if (fi == null) continue;
                bool pilar = fi.Category != null && fi.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns;
                var dic = pilar ? tipoPilar : tipoViga; if (!dic.ContainsKey(kv.Value)) dic[kv.Value] = fi.Symbol;
            }
            var criarIdx = new List<int>(); var semTipo = new List<string>(); var jaNoRevit = new List<int>();
            // peças já existentes no Revit na mesma posição (ex.: criadas numa leitura anterior, antes de Gerar/Enviar): não duplica
            var eixosRevit = new FilteredElementCollector(doc).WherePasses(new LogicalOrFilter(new ElementCategoryFilter(BuiltInCategory.OST_StructuralFraming), new ElementCategoryFilter(BuiltInCategory.OST_StructuralColumns)))
                .WhereElementIsNotElementType().OfType<FamilyInstance>().Select(fi =>
                {
                    var lc = fi.Location as LocationCurve; if (lc != null) return new[] { lc.Curve.GetEndPoint(0) * 304.8, lc.Curve.GetEndPoint(1) * 304.8 };
                    var bb = fi.get_BoundingBox(null); var lp = fi.Location as LocationPoint;
                    return lp == null || bb == null ? null : new[] { new XYZ(lp.Point.X, lp.Point.Y, bb.Min.Z) * 304.8, new XYZ(lp.Point.X, lp.Point.Y, bb.Max.Z) * 304.8 };
                }).Where(x => x != null).ToList();
            Func<XYZ[], bool> Existe = pr => eixosRevit.Any(e => (e[0].DistanceTo(pr[0]) < 10 && e[1].DistanceTo(pr[1]) < 10) || (e[0].DistanceTo(pr[1]) < 10 && e[1].DistanceTo(pr[0]) < 10));
            for (int i = 0; i < soNoRobotPts.Count; i++)
            {
                if (Existe(soNoRobotPts[i])) { jaNoRevit.Add(i); continue; }
                var d = soNoRobotPts[i][1] - soNoRobotPts[i][0]; bool vertical = Math.Abs(d.Normalize().Z) > 0.99;
                if ((vertical ? tipoPilar : tipoViga).ContainsKey(soNoRobotSec[i])) criarIdx.Add(i);
                else semTipo.Add(soNoRobotSec[i]);
            }
            bool criar = false;
            if (criarIdx.Count > 0)
            {
                var td = new TaskDialog("RVT RM 1.1 - Ler do Robot")
                {
                    MainInstruction = criarIdx.Count + " barra(s) criada(s) no Robot com perfil que já existe no Revit.",
                    MainContent = "Criar essas peças no Revit com o mesmo tipo (eixo no centro do perfil, na posição do Robot)?\n"
                        + string.Join("\n", criarIdx.Select(i => soNoRobotSec[i] + string.Format(CultureInfo.InvariantCulture, ", L = {0:0} mm", soNoRobotPts[i][0].DistanceTo(soNoRobotPts[i][1]))))
                        + (semTipo.Count > 0 ? "\n\nSem tipo no Revit (não serão criadas, só desenhadas): " + string.Join(", ", semTipo.Distinct()) : ""),
                    CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No, DefaultButton = TaskDialogResult.No
                };
                criar = td.Show() == TaskDialogResult.Yes;
            }

            var linhas = new List<string>(); int nOk = 0, nNao = 0, nInst = 0, nTroca = 0, nCor = 0, nCriadas = 0;
            using (var t = new Transaction(doc, "PAG - Ler resultados do Robot"))
            {
                t.Start();
                string arqPar = Parametros(doc, uiapp.Application, log);
                var view = doc.ActiveView;
                bool cores = view != null && !view.IsTemplate && view.AreGraphicsOverridesAllowed();
                var solido = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>().FirstOrDefault(fp => fp.GetFillPattern().IsSolidFill);
                foreach (var kv in porFis)
                {
                    var fi = doc.GetElement(new ElementId(kv.Key)) as FamilyInstance; if (fi == null) continue;
                    var pior = kv.Value.OrderByDescending(x => x.Value.Instavel ? 1e9 : x.Value.Taxa).First();
                    bool inst = kv.Value.Any(x => x.Value.Instavel); double taxa = kv.Value.Max(x => x.Value.Taxa);
                    string status = inst ? "INSTABILIDADE/ESBELTEZ" : taxa > 1.0 ? "NAO PASSA" : "OK";
                    if (inst) nInst++; else if (taxa > 1.0) nNao++; else nOk++;
                    string perfilRobot; secAtual.TryGetValue(pior.Key, out perfilRobot);
                    Action<string, object> Set = (n, v) => { var p = fi.LookupParameter(n); if (p == null || p.IsReadOnly) return; if (v is double) p.Set((double)v); else p.Set(v.ToString()); };
                    Set(P_TAXA, taxa); Set(P_PERFIL, perfilRobot ?? pior.Value.Perfil); Set(P_STATUS, status); Set(P_CASO, pior.Value.Caso ?? "");
                    // perfil trocado no Robot em todos os trechos da peça -> procura o tipo equivalente na mesma família
                    string troca = "";
                    var atuais = kv.Value.Select(x => { string s; secAtual.TryGetValue(x.Key, out s); return s; }).Distinct().ToList();
                    string orig; secOrig.TryGetValue(pior.Key, out orig);
                    if (atuais.Count == 1 && atuais[0] != null && orig != null && atuais[0] != orig)
                    {
                        string alvo = Norm(atuais[0]);
                        var sym = fi.Symbol.Family.GetFamilySymbolIds().Select(id => doc.GetElement(id) as FamilySymbol)
                            .FirstOrDefault(s => s != null && (Norm(s.Name) == alvo || alvo.StartsWith(Norm(s.Name) + "A") || Norm(s.Name) == alvo.Replace("X", "X")));
                        if (sym != null && sym.Id != fi.Symbol.Id) { if (!sym.IsActive) sym.Activate(); fi.ChangeTypeId(sym.Id); nTroca++; troca = " | TIPO TROCADO para " + sym.Name; }
                        else if (sym == null) troca = " | perfil mudou no Robot para '" + atuais[0] + "', tipo não existe na família " + fi.Symbol.FamilyName;
                    }
                    if (cores && solido != null)
                    {
                        var cor = inst || taxa > 1.0 ? new Color(220, 0, 0) : taxa >= 0.7 ? new Color(230, 180, 0) : new Color(0, 170, 0);
                        var ogs = new OverrideGraphicSettings();
                        ogs.SetSurfaceForegroundPatternId(solido.Id); ogs.SetSurfaceForegroundPatternColor(cor);
                        ogs.SetCutForegroundPatternId(solido.Id); ogs.SetCutForegroundPatternColor(cor); ogs.SetProjectionLineColor(cor);
                        view.SetElementOverrides(fi.Id, ogs); nCor++;
                    }
                    linhas.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1}: taxa {2:0.000} ({3}) {4} | caso {5}{6}", fi.Id.Value, fi.Symbol.Name, taxa, kv.Value.Count, status, pior.Value.Caso, troca));
                }
                // diferenças desenhadas: peça apagada no Robot em magenta; barra que só existe no Robot como linha de modelo
                // no estilo "PAG Diferença Robot" (magenta, espessura 8). As linhas da leitura anterior são apagadas antes.
                var magenta = new Color(255, 0, 255);
                if (cores && solido != null)
                    foreach (var id in apagadasIds)
                    {
                        var ogs = new OverrideGraphicSettings();
                        ogs.SetSurfaceForegroundPatternId(solido.Id); ogs.SetSurfaceForegroundPatternColor(magenta);
                        ogs.SetCutForegroundPatternId(solido.Id); ogs.SetCutForegroundPatternColor(magenta); ogs.SetProjectionLineColor(magenta);
                        view.SetElementOverrides(id, ogs);
                    }
                var catLinhas = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
                Category estilo = null;
                foreach (Category sc in catLinhas.SubCategories) if (sc.Name == "PAG Diferença Robot") estilo = sc;
                if (estilo == null) { estilo = doc.Settings.Categories.NewSubcategory(catLinhas, "PAG Diferença Robot"); estilo.LineColor = magenta; estilo.SetLineWeight(8, GraphicsStyleType.Projection); }
                var gs = estilo.GetGraphicsStyle(GraphicsStyleType.Projection);
                var antigas = new FilteredElementCollector(doc).OfClass(typeof(CurveElement)).Cast<CurveElement>()
                    .Where(ce => ce.LineStyle != null && ce.LineStyle.Id == gs.Id).Select(ce => ce.Id).ToList();
                if (antigas.Count > 0) doc.Delete(antigas);
                int nLinhas = 0;
                var niveis = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(lv => lv.Elevation).ToList();
                foreach (var i in jaNoRevit) log.Add("Barra do Robot (" + soNoRobotSec[i] + ") já existe no Revit na mesma posição: falta Gerar analítico > Atualizar e Enviar ao Robot.");
                for (int i = 0; i < soNoRobotPts.Count; i++)
                {
                    var pr = soNoRobotPts[i];
                    if (jaNoRevit.Contains(i)) continue;
                    if (criar && criarIdx.Contains(i) && niveis.Count > 0)
                    {
                        try
                        {
                            XYZ a = pr[0] / 304.8, b = pr[1] / 304.8; if (a.Z > b.Z) { var tmp = a; a = b; b = tmp; }
                            bool vertical = Math.Abs((b - a).Normalize().Z) > 0.99;
                            var nv = niveis.LastOrDefault(lv => lv.Elevation <= a.Z + 0.01) ?? niveis[0];
                            FamilyInstance novo;
                            if (vertical)
                            {
                                var sym = tipoPilar[soNoRobotSec[i]]; if (!sym.IsActive) sym.Activate();
                                novo = doc.Create.NewFamilyInstance(new XYZ(a.X, a.Y, nv.Elevation), sym, nv, StructuralType.Column);
                                novo.get_Parameter(BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM).Set(a.Z - nv.Elevation);
                                novo.get_Parameter(BuiltInParameter.FAMILY_TOP_LEVEL_PARAM).Set(nv.Id);
                                novo.get_Parameter(BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM).Set(b.Z - nv.Elevation);
                            }
                            else
                            {
                                var sym = tipoViga[soNoRobotSec[i]]; if (!sym.IsActive) sym.Activate();
                                bool inclinada = Math.Abs(b.Z - a.Z) > 0.03;
                                novo = doc.Create.NewFamilyInstance(Line.CreateBound(pr[0] / 304.8, pr[1] / 304.8), sym, nv, inclinada ? StructuralType.Brace : StructuralType.Beam);
                                var zj = novo.get_Parameter(BuiltInParameter.Z_JUSTIFICATION); if (zj != null && !zj.IsReadOnly) zj.Set(1); // centro: eixo do Robot = eixo do perfil
                            }
                            var pc = novo.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS); if (pc != null) pc.Set("PAG criada a partir do Robot");
                            selecionar.Add(novo.Id); nCriadas++;
                            continue;
                        }
                        catch (Exception ex) { log.Add("Não criou a barra do Robot (" + soNoRobotSec[i] + "): " + ex.Message + " - desenhada como linha."); }
                    }
                    try
                    {
                        XYZ a = pr[0] / 304.8, b = pr[1] / 304.8; if (a.DistanceTo(b) < 0.01) continue;
                        var dir = (b - a).Normalize(); var aux = Math.Abs(dir.Z) < 0.9 ? XYZ.BasisZ : XYZ.BasisX;
                        var sp = SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(dir.CrossProduct(aux).Normalize(), a));
                        var mc = doc.Create.NewModelCurve(Line.CreateBound(a, b), sp);
                        mc.LineStyle = gs; nLinhas++;
                    }
                    catch (Exception ex) { log.Add("Linha de diferença: " + ex.Message); }
                }
                if (apagadasIds.Count + nLinhas + nCriadas > 0) log.Insert(0, string.Format("No modelo: {0} peça(s) em magenta (apagadas no Robot), {1} peça(s) criada(s) a partir do Robot com tipo existente (Comentário 'PAG criada a partir do Robot') e {2} linha(s) magenta 'PAG Diferença Robot' (barras sem tipo no Revit).", apagadasIds.Count, nCriadas, nLinhas));
                if (nCriadas > 0) log.Insert(1, "Peças criadas: rode Gerar analítico > Atualizar e Enviar ao Robot para o analítico e o Robot ficarem iguais ao Revit.");
                t.Commit();
            }
            Ui.Mostrar("Ler do Robot", string.Format("{0} peças verificadas: {1} OK, {2} não passam (taxa > 1,0), {3} com instabilidade/esbeltez.\n{4} tipo(s) trocado(s) | {5} peça(s) coloridas na vista '{6}' (verde < 0,70 | amarelo 0,70–1,00 | vermelho > 1,00 ou instável).\nParâmetros: {7}, {8}, {9}, {10}.\nCtrl+Z desfaz.",
                porFis.Count, nOk, nNao, nInst, nTroca, nCor, doc.ActiveView == null ? "-" : doc.ActiveView.Name, P_TAXA, P_PERFIL, P_STATUS, P_CASO)
                + (dif.Count == 0 ? "\n\nRobot e Revit iguais: nenhuma barra criada, apagada ou movida no Robot."
                   : string.Format("\n\nDIFERENÇAS ROBOT x REVIT: {0} item(ns) (lista em Ver detalhes e em {1}). A geometria não volta sozinha: o Revit é o modelo-mestre.{2}",
                       dif.Count, Path.GetFileName(Path.ChangeExtension(rtd, ".diferencas.txt")), selecionar.Count > 0 ? "\nPeças envolvidas selecionadas no modelo." : "")),
                dif.Concat(log).Concat(linhas.OrderByDescending(x => x)));
            if (selecionar.Count > 0) try { uiapp.ActiveUIDocument.Selection.SetElementIds(selecionar.ToList()); } catch { }
            return Result.Succeeded;
        }

        // parâmetros compartilhados de instância em Quadro estrutural e Pilares estruturais (arquivo próprio na pasta PAG_Gold;
        // o arquivo de parâmetros compartilhados do usuário é restaurado no fim)
        static string Parametros(Document doc, Autodesk.Revit.ApplicationServices.Application app, List<string> log)
        {
            var existentes = new HashSet<string>();
            var it = doc.ParameterBindings.ForwardIterator(); while (it.MoveNext()) existentes.Add(it.Key.Name);
            var faltam = new[] { P_TAXA, P_PERFIL, P_STATUS, P_CASO }.Where(n => !existentes.Contains(n)).ToList();
            if (faltam.Count == 0) return null;
            string arq = Path.Combine(Path.GetDirectoryName(EnviarRobotCommand.ModeloRobot), "PAG_Parametros_Compartilhados.txt");
            if (!File.Exists(arq)) File.WriteAllText(arq, "# This is a Revit shared parameter file.\r\n# Do not edit manually.\r\n*META\tVERSION\tMINVERSION\r\nMETA\t2\t1\r\n*GROUP\tID\tNAME\r\n*PARAM\tGUID\tNAME\tDATATYPE\tDATACATEGORY\tGROUP\tVISIBLE\tDESCRIPTION\tUSERMODIFIABLE\tHIDEWHENNOVALUE\r\n", Encoding.Unicode);
            string anterior = app.SharedParametersFilename;
            try
            {
                app.SharedParametersFilename = arq;
                var df = app.OpenSharedParameterFile();
                var g = df.Groups.get_Item("PAG") ?? df.Groups.Create("PAG");
                var cats = app.Create.NewCategorySet();
                cats.Insert(Category.GetCategory(doc, BuiltInCategory.OST_StructuralFraming));
                cats.Insert(Category.GetCategory(doc, BuiltInCategory.OST_StructuralColumns));
                foreach (var n in faltam)
                {
                    var def = g.Definitions.get_Item(n) ?? g.Definitions.Create(new ExternalDefinitionCreationOptions(n, n == P_TAXA ? SpecTypeId.Number : SpecTypeId.String.Text));
                    doc.ParameterBindings.Insert(def, app.Create.NewInstanceBinding(cats), GroupTypeId.Data);
                }
                log.Add("Parâmetros criados: " + string.Join(", ", faltam) + " (arquivo " + arq + ")");
            }
            finally { app.SharedParametersFilename = anterior ?? ""; }
            return arq;
        }
    }
}
