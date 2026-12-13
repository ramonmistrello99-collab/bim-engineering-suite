// RMV1_AlcasTanque.Puras.cs - geometria pura da alça da tampa do tanque (sem tipos do AS; testada em test-materials.cs).
// 04/11/2026 (usuário): as alças vinham do Revit como PEÇA ESPECIAL (bloco "13892", peso 0, A36) e ficavam fora do quadro, da lista e das folhas.
// Decisão dele: virar BARRA REDONDA Ø3/8" curvada em U, inox (o material da chapa onde ela está). Aqui: da caixa do bloco (eixos do mundo) sai
// a linha de centro do U: duas pernas verticais que nascem na face de baixo da caixa (a tampa) e o trecho de cima, com raio de dobra nos 2 cantos.
using System;

namespace RMV1
{
    internal sealed class AlcaGeometria
    {
        public double[][] Vertices;     // 4 pontos da linha de centro (mundo, mm): pé 1, canto 1, canto 2, pé 2
        public double[] Raios;          // raio de dobra (linha de centro) em cada vértice; 0 nas pontas
        public double[] Normal;         // normal do plano do U (eixo fino da caixa)
        public double Vao, Altura, Espessura;
    }

    internal static class AlcaPura
    {
        public const double DiametroBarra = 9.525;     // RB 3/8" (AISC RoundBar)
        public const string Secao = "AISC RoundBar#@§@#RB 3/8";

        /// <summary>Linha de centro da alça em U pela caixa (min/max no mundo) do bloco; null (com o motivo) se a caixa não parece uma alça em pé:
        /// espessura 3..25 mm num eixo horizontal, vão 50..600 mm no outro, altura 20..300 mm em Z.</summary>
        public static AlcaGeometria DaCaixa(double[] min, double[] max, double d, out string motivo)
        {
            motivo = null;
            if (min == null || max == null || min.Length < 3 || max.Length < 3) { motivo = "caixa ilegível"; return null; }
            double dx = max[0] - min[0], dy = max[1] - min[1], dz = max[2] - min[2];
            int fino = dx <= dy ? 0 : 1, vaoEixo = 1 - fino;
            double esp = Math.Min(dx, dy), vao = Math.Max(dx, dy);
            if (esp < 3 || esp > 25) { motivo = "espessura " + esp.ToString("0.#") + " mm fora de 3..25"; return null; }
            if (vao < 50 || vao > 600) { motivo = "vão " + vao.ToString("0.#") + " mm fora de 50..600"; return null; }
            if (dz < 20 || dz > 300) { motivo = "altura " + dz.ToString("0.#") + " mm fora de 20..300"; return null; }
            if (vao < 3 * d || dz < 2 * d) { motivo = "alça pequena demais para a barra de " + d.ToString("0.###") + " mm"; return null; }
            double c = (min[fino] + max[fino]) / 2, u0 = min[vaoEixo] + d / 2, u1 = max[vaoEixo] - d / 2, z0 = min[2], z1 = max[2] - d / 2;
            // raio de dobra da linha de centro: 2 diâmetros, limitado pela metade da altura e do vão (as pernas e o trecho de cima continuam retos)
            double r = Math.Min(2 * d, Math.Min((z1 - z0) / 2, (u1 - u0) / 2));
            double[] P(double u, double z) { var p = new double[3]; p[fino] = c; p[vaoEixo] = u; p[2] = z; return p; }
            var n = new double[3]; n[fino] = 1;
            return new AlcaGeometria { Vertices = new[] { P(u0, z0), P(u0, z1), P(u1, z1), P(u1, z0) }, Raios = new[] { 0, r, r, 0 }, Normal = n, Vao = vao, Altura = dz, Espessura = esp };
        }

        /// <summary>Comprimento desenvolvido da linha de centro (2 pernas + topo, com os 2 arcos de 90°).</summary>
        public static double Desenvolvido(AlcaGeometria g)
        {
            double L = 0;
            for (int i = 0; i < 3; i++) { var a = g.Vertices[i]; var b = g.Vertices[i + 1]; L += Math.Sqrt(Math.Pow(b[0] - a[0], 2) + Math.Pow(b[1] - a[1], 2) + Math.Pow(b[2] - a[2], 2)); }
            double r = g.Raios[1];
            return L - 4 * r + Math.PI * r;   // cada canto de 90° troca 2r de reta por um quarto de círculo (pi*r/2)
        }
    }
}
