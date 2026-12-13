// =====================================================================================
// RMV1_FurosPreview.cs - AS RM 1.1 "Furos em série": desenho da prévia (System.Drawing, sem AS).
// Usado pela janela e pelos testes sem host (gera PNG). Furo verde = válido, vermelho = com problema.
// Virola: à esquerda vista no sentido do eixo (ângulos, emenda, sentido); à direita o DESENVOLVIMENTO (chapa plana),
// faces separadas por linhas de dobra tracejadas.
// =====================================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;

namespace RMV1.Furos
{
    public static class PreviaFuros
    {
        static readonly CultureInfo Ci = CultureInfo.GetCultureInfo("pt-BR");
        static string F(double v) => double.IsNaN(v) ? "-" : v.ToString("0.##", Ci);
        static readonly Color Chapa = Color.FromArgb(232, 236, 241), Linha = Color.FromArgb(60, 70, 90), Ok = Color.FromArgb(30, 140, 70), Ruim = Color.FromArgb(205, 40, 40), Cota = Color.FromArgb(30, 90, 170);

        sealed class Tela
        {
            public double S, Ox, Oy; public bool InverteY = true;
            public Tela(RectangleF area, double x0, double y0, double x1, double y1)
            {
                double w = Math.Max(1e-6, x1 - x0), h = Math.Max(1e-6, y1 - y0);
                S = Math.Min(area.Width / w, area.Height / h);
                Ox = area.X + (area.Width - w * S) / 2 - x0 * S; Oy = area.Y + (area.Height + h * S) / 2 + y0 * S;
            }
            public PointF P(P2 p) => new PointF((float)(Ox + p.X * S), (float)(Oy - p.Y * S));
            public PointF[] P(IEnumerable<P2> ps) => ps.Select(P).ToArray();
        }

        /// <summary>Desenha a prévia completa do plano na área indicada.</summary>
        public static void Desenhar(Graphics g, Rectangle area, Plano pl, ModeloVirola m = null)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.White);
            using var fonte = new Font("Segoe UI", 9f); using var negrito = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            if (pl == null) { g.DrawString("Selecione a chapa.", fonte, Brushes.DimGray, area.X + 8, area.Y + 8); return; }
            var corpo = new Rectangle(area.X + 10, area.Y + 30, area.Width - 20, area.Height - 70);
            string titulo = pl.Ok ? "Prévia: " + pl.Furos.Count + " furo(s) prontos para criar" : "Prévia com problemas: corrija antes de aplicar";
            g.DrawString(titulo, negrito, pl.Ok ? new SolidBrush(Ok) : new SolidBrush(Ruim), area.X + 8, area.Y + 6);
            if (pl.Alvo == Alvo.ChapaReta) Reta(g, corpo, pl, fonte);
            else if (m != null && m.Faces.Count > 0)
            {
                int wTopo = Math.Min(corpo.Height, corpo.Width / 3);
                Topo(g, new Rectangle(corpo.X, corpo.Y, wTopo, corpo.Height), pl, m, fonte);
                Desenvolvido(g, new Rectangle(corpo.X + wTopo + 12, corpo.Y, corpo.Width - wTopo - 12, corpo.Height), pl, m, fonte);
            }
            string rodape = pl.Furos.Count == 0 ? (pl.Erros.FirstOrDefault() ?? "") :
                "passo " + F(pl.Passo) + " mm  |  1º→último centro " + F(pl.Comprimento) + " mm" + (double.IsNaN(pl.PassoAngularGraus) ? "" : "  |  " + F(pl.PassoAngularGraus) + "°  |  corda " + F(pl.CordaEntreCentros) + " mm");
            g.DrawString(rodape, fonte, new SolidBrush(pl.Ok ? Linha : Ruim), new RectangleF(area.X + 8, area.Bottom - 36, area.Width - 16, 34));
        }

        static void Furo(Graphics g, Tela t, FuroPlanejado f, Font fonte, bool rotulo)
        {
            var cor = f.Valido ? Ok : Ruim; var pts = t.P(f.Contorno);
            if (pts.Length >= 3) { using var b = new SolidBrush(Color.FromArgb(70, cor)); g.FillPolygon(b, pts); using var p = new Pen(cor, 1.4f); g.DrawPolygon(p, pts); }
            if (pts.Length > 0 && Math.Max(pts.Max(q => q.X) - pts.Min(q => q.X), pts.Max(q => q.Y) - pts.Min(q => q.Y)) < 6) { var c0 = t.P(f.Centro); using var mk = new SolidBrush(cor); g.FillEllipse(mk, c0.X - 3, c0.Y - 3, 6, 6); }   // furo pequeno na escala: marcador visível
            if (rotulo) { var c = t.P(f.Centro); g.DrawString(f.Indice.ToString(Ci), fonte, new SolidBrush(cor), c.X + 3, c.Y + 3); }
        }

        static void Reta(Graphics g, Rectangle r, Plano pl, Font fonte)
        {
            var todos = pl.ContornoDesenho.Concat(pl.Furos.SelectMany(f => f.Contorno)).ToList(); if (todos.Count == 0) return;
            var t = new Tela(r, todos.Min(q => q.X), todos.Min(q => q.Y), todos.Max(q => q.X), todos.Max(q => q.Y));
            if (pl.ContornoDesenho.Count >= 3) { var pc = t.P(pl.ContornoDesenho); g.FillPolygon(new SolidBrush(Chapa), pc); g.DrawPolygon(new Pen(Linha, 1.6f), pc); }
            if (pl.Furos.Count > 1) { using var tr = new Pen(Cota, 1f) { DashStyle = DashStyle.DashDot }; g.DrawLine(tr, t.P(pl.LinhaInicio), t.P(pl.LinhaFim)); }
            PointF? ultimoRotulo = null;
            for (int i = 0; i < pl.Furos.Count; i++)
            {
                var centro = t.P(pl.Furos[i].Centro);
                bool afastado = !ultimoRotulo.HasValue || Math.Abs(centro.X - ultimoRotulo.Value.X) >= 24 || Math.Abs(centro.Y - ultimoRotulo.Value.Y) >= 18;
                bool rotulo = !pl.Furos[i].Valido || (pl.Furos.Count <= 40 && afastado);
                Furo(g, t, pl.Furos[i], fonte, rotulo);
                if (rotulo) ultimoRotulo = centro;
            }
            if (pl.Furos.Count > 1)
            {
                PointF a = t.P(pl.LinhaInicio), b = t.P(pl.LinhaFim);
                g.DrawString("L = " + F(pl.Comprimento) + " mm (1º ao último centro)", fonte, new SolidBrush(Cota), (a.X + b.X) / 2 - 90, (a.Y + b.Y) / 2 - 22);
            }
        }

        static void Topo(Graphics g, Rectangle r, Plano pl, ModeloVirola m, Font fonte)
        {
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, rad = Math.Min(r.Width, r.Height) / 2f - 22;
            g.DrawString("Vista no sentido do eixo", fonte, Brushes.DimGray, r.X, r.Y);
            PointF Ang(double a, float k) => new PointF(cx + (float)(Math.Cos(a) * rad * k), cy - (float)(Math.Sin(a) * rad * k));
            using (var pen = new Pen(Linha, 2.2f))
                foreach (var f in m.Faces) g.DrawLine(pen, Ang(m.AnguloInicioCadeia + f.A0, 1), Ang(m.AnguloInicioCadeia + f.A1, 1));
            double aEm = m.AnguloInicioCadeia; using (var pe = new Pen(Color.DarkOrange, 2f)) g.DrawLine(pe, Ang(aEm, 0.82f), Ang(aEm, 1.12f));
            var pE = Ang(aEm, 1.18f); g.DrawString(m.Fechada ? "emenda" : "início", fonte, Brushes.DarkOrange, pE.X - 18, pE.Y - 8);
            foreach (var f in pl.Furos)
            {
                double a = m.AnguloDeS(((f.Centro.X % Math.Max(1e-9, m.Perimetro)) + m.Perimetro) % Math.Max(1e-9, m.Perimetro));
                if (!m.Fechada) a = m.AnguloDeS(f.Centro.X);
                using var pf = new Pen(f.Valido ? Ok : Ruim, 3f); g.DrawLine(pf, Ang(a, 0.9f), Ang(a, 1.06f));
                if (pl.Furos.Count <= 36 || f.Indice == 1) { var q = Ang(a, 0.74f); g.DrawString(f.Indice.ToString(Ci), fonte, new SolidBrush(f.Valido ? Ok : Ruim), q.X - 7, q.Y - 7); }
            }
            if (pl.Furos.Count > 1)
            {
                double a0 = m.AnguloDeS(pl.Furos[0].Centro.X), a1 = m.AnguloDeS(pl.Furos[1].Centro.X);
                double da = Math.Atan2(Math.Sin(a1 - a0), Math.Cos(a1 - a0));
                using var seta = new Pen(Cota, 1.5f) { CustomEndCap = new AdjustableArrowCap(4, 5) };
                var pts = Enumerable.Range(0, 9).Select(k => Ang(a0 + da * k / 8.0, 0.55f)).ToArray(); g.DrawLines(seta, pts);
                g.DrawString("sentido", fonte, new SolidBrush(Cota), cx - 22, cy - 8);
            }
            g.DrawString("Ø def. " + F(2 * m.Raio) + " mm", fonte, Brushes.DimGray, r.X, r.Bottom - 16);
        }

        static void Desenvolvido(Graphics g, Rectangle r, Plano pl, ModeloVirola m, Font fonte)
        {
            g.DrawString("Desenvolvimento (chapa plana) - S a partir da " + (m.Fechada ? "emenda" : "borda inicial"), fonte, Brushes.DimGray, r.X, r.Y);
            var corpo = new Rectangle(r.X, r.Y + 18, r.Width, r.Height - 18);
            double s1 = Math.Max(m.SFim, m.Perimetro);
            var t = new Tela(corpo, -0.02 * s1, m.Zmin - 0.05 * (m.Zmax - m.Zmin), s1 * 1.02, m.Zmax + 0.05 * (m.Zmax - m.Zmin));
            foreach (var f in m.Faces) if (f.Desenv.Count >= 3) g.FillPolygon(new SolidBrush(Chapa), t.P(f.Desenv));
            using (var dob = new Pen(Color.Gray, 0.8f) { DashStyle = DashStyle.Dash })
                foreach (var f in m.Faces.Skip(1)) g.DrawLine(dob, t.P(new P2(f.S0, f.Z0)), t.P(new P2(f.S0, f.Z1)));
            using (var borda = new Pen(Linha, 1.5f))
            {
                g.DrawLine(borda, t.P(new P2(0, m.Faces[0].Z0)), t.P(new P2(0, m.Faces[0].Z1)));
                g.DrawLine(borda, t.P(new P2(m.SFim, m.Faces[^1].Z0)), t.P(new P2(m.SFim, m.Faces[^1].Z1)));
                foreach (var f in m.Faces) { g.DrawLine(borda, t.P(new P2(f.S0, f.Z0)), t.P(new P2(f.S1, f.Z0))); g.DrawLine(borda, t.P(new P2(f.S0, f.Z1)), t.P(new P2(f.S1, f.Z1))); }
            }
            for (int i = 0; i < pl.Furos.Count; i++)
            {
                var f = pl.Furos[i]; Furo(g, t, f, fonte, pl.Furos.Count <= 30 || i == 0 || i == pl.Furos.Count - 1 || !f.Valido);
                if (m.Fechada)
                    foreach (double sh in new[] { -m.Perimetro, m.Perimetro })
                        if (f.Contorno.Any(q => q.X + sh >= 0 && q.X + sh <= m.Perimetro))
                            Furo(g, t, new FuroPlanejado { Indice = f.Indice, Centro = new P2(f.Centro.X + sh, f.Centro.Y), Contorno = f.Contorno.Select(q => new P2(q.X + sh, q.Y)).ToList(), Valido = f.Valido }, fonte, false);
            }
            g.DrawString("perímetro desenvolvido " + F(m.Perimetro) + " mm  |  altura " + F(m.Zmax - m.Zmin) + " mm", fonte, new SolidBrush(Cota), corpo.X, corpo.Bottom - 16);
        }

        /// <summary>Gera um PNG da prévia (testes sem host / anexo do relatório). Não abre janela.</summary>
        public static void SalvarPng(string caminho, Plano pl, ModeloVirola m = null, int w = 1100, int h = 520)
        {
            using var bmp = new Bitmap(w, h); using (var g = Graphics.FromImage(bmp)) Desenhar(g, new Rectangle(0, 0, w, h), pl, m);
            bmp.Save(caminho, System.Drawing.Imaging.ImageFormat.Png);
        }
    }
}
