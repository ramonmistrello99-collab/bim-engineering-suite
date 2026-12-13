// =====================================================================================
// RegraFuros.cs - regras partilhadas AS RM x RVT RM (Plugins/Comum, 28/10/2026): aceite dos furos em série.
//   Decisão do usuário (28/10/2026): "Ponte entre furos e folga da borda >= espessura também no Revit, e o AS revalida o plano
//   importado". A regra é a do AS: ponte (material) entre furos >= espessura; folga >= espessura até as bordas livres, a emenda
//   e as dobras. Antes o Revit só não deixava os furos se sobreporem nem cruzarem a emenda/borda.
//   Quem usa: RMV1.Furos.FurosSerie (AS: limites e comparações; o AS ainda aceita mínimos escolhidos na janela),
//   PAGold.RevitTools.FurosSerie (Revit) e PAGold.Chapas.FurosPlano (AS: revalida os furos do plano do Revit antes de cortar).
//   Medidas no DESENVOLVIMENTO da chapa (mm): cada furo é um "estádio" = segmento (oblongo) aumentado do raio (Furo2D).
//   Decisão do usuário (28/10/2026): "A regra mais exigente nos dois, como no marinheiro. O limite de quantidade continua de cada
//   plugin (Revit 720, AS 2000)." As recusas que eram só do Revit (RM_FurosSerie.Anel) vieram para cá com as mesmas contas e
//   mensagens: FuroMaiorQueORaio, VirolaPequena e VoltaComUmFuro. Usam: o Revit (FurosSerie.Anel), o AS interativo
//   (RMV1.Furos.FurosSerie.PlanejarVirola) e a revalidação do plano no AS (PAGold.Chapas.FurosPlano: as duas primeiras; o plano
//   grava os furos, não o modo da série, então a volta com 1 furo não se confere lá).
//   Fica em cada plugin: o limite de quantidade (720 no Revit x 2000 no AS).
// =====================================================================================
using System;
using System.Collections.Generic;
using System.Globalization;

namespace PAGold.Comum
{
    /// <summary>Furo no desenvolvimento da chapa (mm): centro (X, Y), meio segmento do oblongo (HX, HY; 0 = redondo) e raio
    /// R = Ø/2 (oblongo: largura/2). O contorno é o segmento (X - HX, Y - HY)..(X + HX, Y + HY) aumentado de R.</summary>
    internal readonly struct Furo2D
    {
        public readonly double X, Y, HX, HY, R;
        public Furo2D(double x, double y, double hx, double hy, double r) { X = x; Y = y; HX = hx; HY = hy; R = r; }
        /// <summary>Do centro até a borda do furo, em X e em Y.</summary>
        public double MeiaX => Math.Abs(HX) + R;
        public double MeiaY => Math.Abs(HY) + R;
    }

    internal static class RegraFuros
    {
        /// <summary>Tolerância das comparações (a do AS desde a 1ª versão dos furos em série).</summary>
        public const double TOL = 1e-9;

        /// <summary>Mínimo exigido (mm): o pedido (>= 0; janela do AS) ou, sem pedido (negativo), a espessura da chapa.</summary>
        public static double Minima(double pedida, double espessura) => pedida >= 0 ? pedida : Math.Max(0, espessura);

        /// <summary>A medida (ponte entre furos ou folga até a borda, mm) fica abaixo do mínimo: a série é recusada.</summary>
        public static bool Abaixo(double medida, double minima, double tol = TOL) => medida < minima - tol;

        /// <summary>Ponte (material, mm) entre dois furos no desenvolvimento; negativa = sobrepostos. periodoX > 0 = volta fechada:
        /// X repete a cada periodoX e vale a menor distância (passando ou não pela emenda).</summary>
        public static double Ponte(Furo2D a, Furo2D b, double periodoX = 0)
        {
            double dx = b.X - a.X;
            if (periodoX > 0) { dx %= periodoX; if (dx > periodoX / 2) dx -= periodoX; else if (dx < -periodoX / 2) dx += periodoX; }
            double dy = b.Y - a.Y;
            return DistSegmentos(-a.HX, -a.HY, a.HX, a.HY, dx - b.HX, dy - b.HY, dx + b.HX, dy + b.HY) - a.R - b.R;
        }

        /// <summary>Confere os furos no desenvolvimento retangular [0, largura] x [0, altura] (mm): folga até as 4 bordas e ponte
        /// entre os furos >= minima (com a tolerância tol). fechada = volta fechada: X repete a cada largura e as bordas X = 0 e
        /// X = largura são a emenda. bordas = nomes das bordas X = 0, X = largura, Y = 0 e Y = altura (ex.: "a emenda"); nomes =
        /// nome de cada furo (ex.: "furo 3 do plano"). Devolve null (aceita) ou o 1º problema, com a medida e o mínimo.</summary>
        public static string Confere(IList<Furo2D> furos, IList<string> nomes, double largura, double altura, bool fechada, double minima, double tol, IList<string> bordas)
        {
            for (int i = 0; i < furos.Count; i++)
            {
                var f = furos[i];
                double[] folgas = { f.X - f.MeiaX, largura - f.X - f.MeiaX, f.Y - f.MeiaY, altura - f.Y - f.MeiaY };
                int k = 0; for (int j = 1; j < 4; j++) if (folgas[j] < folgas[k]) k = j;
                if (Abaixo(folgas[k], minima, tol)) return nomes[i] + ": " + TextoFolga(bordas[k], folgas[k], minima);
            }
            for (int i = 0; i < furos.Count; i++)
                for (int j = i + 1; j < furos.Count; j++)
                {
                    double p = Ponte(furos[i], furos[j], fechada ? largura : 0);
                    if (Abaixo(p, minima, tol)) return nomes[i] + " e " + nomes[j] + ": " + TextoPonte(p, minima) + (p <= 0 ? " (furos sobrepostos)" : "");
                }
            return null;
        }

        // ---------------- recusas da virola (28/10/2026: eram só do Revit) ----------------
        // Decisão do usuário (28/10/2026): "A regra mais exigente nos dois, como no marinheiro." Mesmas contas e mensagens do
        // RM_FurosSerie.Anel; devolvem null (passa) ou a mensagem. tol (mm): folga para o plano gravado com 3 casas (só a revalidação
        // do plano no AS usa; com 0 a conta é a do Revit, exata).

        /// <summary>Furo maior que o raio médio da virola. extensaoNaVolta = o furo medido ao longo da volta (redondo: Ø; oblongo
        /// circunferencial: o comprimento; axial: a largura).</summary>
        public static string FuroMaiorQueORaio(double extensaoNaVolta, double raioMedio, double tol = 0)
            => extensaoNaVolta > raioMedio + tol ? "furo de " + Mm4(extensaoNaVolta) + " mm grande demais para a virola (raio médio " + Mm4(raioMedio) + " mm)" : null;

        /// <summary>Virola pequena demais para furo radial: Ø médio - e (2 x raio médio - e) menor que e + 60.</summary>
        public static string VirolaPequena(double raioMedio, double espessura, double tol = 0)
            => 2 * raioMedio - espessura < espessura + 60 - tol ? "virola pequena demais para furo radial sem atingir a parede oposta" : null;

        /// <summary>Volta completa (passo = volta / N, sem repetir o furo da emenda) com menos de 2 furos.</summary>
        public static string VoltaComUmFuro(int n) => n < 2 ? "volta completa precisa de 2 furos ou mais" : null;

        // ---------------- textos (medida x exigida) ----------------
        /// <summary>mm com até 3 casas, ponto decimal (como o plano).</summary>
        public static string Mm(double v) => (Math.Abs(v) < 5e-4 ? 0 : v).ToString("0.###", CultureInfo.InvariantCulture);
        /// <summary>mm com até 4 casas, ponto decimal: o formato das mensagens que vieram do Revit (o F do RM_FurosSerie).</summary>
        static string Mm4(double v) => Math.Round(v, 4).ToString("0.####", CultureInfo.InvariantCulture);
        public static string TextoPonte(double ponte, double minima) => "ponte entre furos " + Mm(ponte) + " mm, mínima " + Mm(minima) + " mm (espessura)";
        public static string TextoFolga(string borda, double folga, double minima) => "folga " + Mm(folga) + " mm até " + borda + ", mínima " + Mm(minima) + " mm (espessura)";

        // ---------------- geometria 2D ----------------
        static double DistSegmentos(double ax, double ay, double bx, double by, double cx, double cy, double dx, double dy)
        {
            if (Cruzam(ax, ay, bx, by, cx, cy, dx, dy)) return 0;
            return Math.Min(Math.Min(DistPontoSeg(ax, ay, cx, cy, dx, dy), DistPontoSeg(bx, by, cx, cy, dx, dy)),
                            Math.Min(DistPontoSeg(cx, cy, ax, ay, bx, by), DistPontoSeg(dx, dy, ax, ay, bx, by)));
        }
        static double DistPontoSeg(double px, double py, double ax, double ay, double bx, double by)
        {
            double vx = bx - ax, vy = by - ay, l2 = vx * vx + vy * vy;
            double t = l2 < 1e-18 ? 0 : Math.Max(0, Math.Min(1, ((px - ax) * vx + (py - ay) * vy) / l2));
            double qx = px - (ax + vx * t), qy = py - (ay + vy * t);
            return Math.Sqrt(qx * qx + qy * qy);
        }
        static double Lado(double ax, double ay, double bx, double by, double px, double py) => (bx - ax) * (py - ay) - (by - ay) * (px - ax);
        static bool Cruzam(double ax, double ay, double bx, double by, double cx, double cy, double dx, double dy)
        {
            double d1 = Lado(cx, cy, dx, dy, ax, ay), d2 = Lado(cx, cy, dx, dy, bx, by), d3 = Lado(ax, ay, bx, by, cx, cy), d4 = Lado(ax, ay, bx, by, dx, dy);
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
        }
    }
}
