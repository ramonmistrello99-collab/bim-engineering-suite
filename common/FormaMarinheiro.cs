// =====================================================================================
// FormaMarinheiro.cs - regras partilhadas AS RM x RVT RM (Plugins/Comum, 28/10/2026): estações da escada marinheiro BIM Engineering Suite
//   (PRJ0001) que o AS (joint nativo CageLadder + peças próprias, PAGold.Marinheiro.Regras.Itens/Pecas) e o Revit (DirectShape,
//   Marinheiro.Desenha) calculavam em cópias iguais bit a bit (test-regras-duplicadas.ps1): 1º degrau e passo; aros da gaiola
//   (níveis, ângulos, centro, raio); verticais da gaiola; níveis das fixações; e as constantes das peças (montante, barra dos
//   aros, raio do pescoço e, desde 28/10/2026, o raio do degrau desenhado). Cada lado continua criando as SUAS peças/sólidos com
//   estas estações.
//   Referencial local do lance: origem na face da estrutura, no eixo da escada, no piso de partida; x ao longo da parede
//   (+ = direita de quem olha a escada de frente), y da parede para fora (para quem sobe), z para cima. Mm e graus.
//   A aritmética é a das cópias, na mesma ordem. Única diferença que havia entre as cópias: o fim dos aros (o AS fazia
//   (a1 - trim) + 360, o Revit (a1 + 360) - trim; 1 ulp, ~3e-14°, em ~2% das geometrias) - ficou a do AS.
// =====================================================================================
using System;
using System.Collections.Generic;

namespace PAGold.Comum
{
    internal static class FormaMarinheiro
    {
        public const double RT = 21.082;                 // raio do montante: tubo 1.1/4" SCH40 (Ø42,164)
        public const double RD = 16.7;                   // raio do degrau desenhado: tubo 1" SCH40 Ø33,4 / 2, o padrão do AS. Decisão do usuário
                                                         // (28/10/2026): o Revit desenhava 16,705; o AS usa degrau_d/2 do plano (padrão 2 x RD = 33,4 exato em double)
        public const double TBC = 4.7625, HBC = 38.1;    // barra chata 1.1/2" x 3/16" dos aros e das verticais da gaiola: espessura e altura
        public const double RPESC = 47.625;              // raio do pescoço = curva SCH40 raio longo ANSI B16.9 (1,5 x NPS 1.1/4") - usuário 22/10/2026
        public const double SAIDA_LARG = 600;            // abertura da gaiola acima da chegada, do lado da saída (corda) - PRJ0001

        /// <summary>1º degrau acima do piso de partida: o último degrau fica no piso de chegada e o passo é fixo; o 1º fica com o
        /// resto (de 150 a 150 + passo; NR-12 13 i: até 550).</summary>
        public static double PrimeiroDegrau(double h, double passo)
        {
            double ini = h - Math.Floor(h / passo + 1e-6) * passo; if (ini < 150) ini += passo;
            return ini;
        }

        /// <summary>x do eixo do montante direito (o esquerdo fica em -x): metade do vão livre + raio do tubo.</summary>
        public static double EixoMontante(double larg) => larg / 2 + RT;

        /// <summary>Raio da linha média do aro (gaiolaD = Ø interno da gaiola).</summary>
        public static double RaioAro(double gaiolaD) => gaiolaD / 2 + TBC / 2;

        /// <summary>y do centro da gaiola: os montantes (x = ±xm, y = afast) ficam sobre a linha média do aro (raio rc).</summary>
        public static double CentroGaiola(double afast, double xm, double rc) => afast + Math.Sqrt(Math.Max(0, rc * rc - xm * xm));

        /// <summary>Níveis dos aros: do início da gaiola até a chegada a cada <= aros, inclusive a chegada (gaiola com menos de 100
        /// só tem o aro da chegada), mais 2 acima da chegada: h + gaiolaTopo/2 e h + gaiolaTopo.</summary>
        public static List<double> NiveisAros(double h, double gaiolaIni, double aros, double gaiolaTopo)
        {
            var r = new List<double>();
            double z0 = gaiolaIni, z1 = h;
            if (z1 - z0 < 100) { r.Add(z1); }
            else { int n = (int)Math.Ceiling((z1 - z0) / aros - 1e-6); for (int i = 0; i <= n; i++) r.Add(z0 + (z1 - z0) * i / n); }
            r.Add(h + gaiolaTopo / 2); r.Add(h + gaiolaTopo);
            return r;
        }

        /// <summary>Níveis (centro das chapas) das fixações na estrutura: a 1ª em z0, a última logo abaixo da chegada (h - alt/2 - 60)
        /// e as do meio a cada <= espacamento; se a última ficaria a menos de 100 da 1ª, só a 1ª.</summary>
        public static List<double> NiveisFixacoes(double h, double alt, double espacamento, double z0)
        {
            double z1 = h - alt / 2 - 60;
            var niveis = new List<double> { z0 };
            if (z1 > z0 + 100) { int n = Math.Max(1, (int)Math.Ceiling((z1 - z0) / espacamento - 1e-6)); for (int i = 1; i <= n; i++) niveis.Add(z0 + (z1 - z0) * i / n); }
            return niveis;
        }

        /// <summary>Texto "1500; 3200,5" (PAG_Fixacao_Vigas do Revit) em alturas (mm acima do piso de partida). Separa por ; (ou quebra
        /// de linha/tab); vírgula ou ponto = decimal; o que não é número é ignorado aqui e acusado por ErroVigas.</summary>
        public static double[] AlturasVigas(string texto)
        {
            var r = new List<double>();
            foreach (var parte in (texto ?? "").Split(new[] { ';', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string s = parte.Trim().Replace(',', '.');
                if (s != "" && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v) && !double.IsInfinity(v)) r.Add(v);
            }
            return r.ToArray();
        }

        /// <summary>O 1º pedaço do texto de vigas que não é número (null = tudo certo ou vazio).</summary>
        public static string ErroVigas(string texto)
        {
            foreach (var parte in (texto ?? "").Split(new[] { ';', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string s = parte.Trim().Replace(',', '.'); if (s == "") continue;
                if (!(double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v) && !double.IsInfinity(v))) return parte.Trim();
            }
            return null;
        }

        /// <summary>Níveis das fixações com as VIGAS escolhidas (decisão do usuário, 29/10/2026: "vigas selecionadas + espaçamento normal"
        /// e centro da chapa no meio da altura da viga): os níveis normais (NiveisFixacoes) mais um nível por viga, em z (mm acima do piso
        /// de partida DESTE lance; fora de alt/2 .. h - alt/2 a viga não entra). Vigas a menos de uma altura de chapa uma da outra ficam
        /// só com a mais baixa (chapas não se sobrepõem); um nível normal a menos de alt + 50 de uma viga sai (a viga o substitui); depois
        /// disso, onde o vão passar do espaçamento, entram níveis iguais no meio, então o espaçamento máximo continua valendo.
        /// Sem vigas válidas = exatamente NiveisFixacoes. Ordem crescente.</summary>
        public static List<double> NiveisFixacoes(double h, double alt, double espacamento, double z0, IEnumerable<double> vigas)
        {
            var normais = NiveisFixacoes(h, alt, espacamento, z0);
            if (vigas == null) return normais;
            var v = new List<double>();
            foreach (double z in vigas)
            {
                if (double.IsNaN(z) || z < alt / 2 || z > h - alt / 2) continue;
                v.Add(z);
            }
            v.Sort();
            for (int i = v.Count - 1; i > 0; i--) if (v[i] - v[i - 1] < alt) v.RemoveAt(i);   // duas vigas coladas: fica a mais baixa
            if (v.Count == 0) return normais;
            normais.RemoveAll(n => v.Exists(b => Math.Abs(n - b) < alt + 50));
            var r = new List<double>(normais); r.AddRange(v); r.Sort();
            for (int i = r.Count - 1; i > 0; i--)                                          // vão maior que o espaçamento: níveis iguais no meio
            {
                double vao = r[i] - r[i - 1];
                if (vao <= espacamento + 1e-6) continue;
                int n = (int)Math.Ceiling(vao / espacamento - 1e-6);
                for (int k = n - 1; k >= 1; k--) r.Insert(i, r[i - 1] + vao * k / n);
            }
            return r;
        }
    }

    /// <summary>Gaiola circular (PRJ0001) de um lance: aros com os montantes sobre a linha média e verticais a no máximo 40°
    /// (vão <= 300 mm no Ø 800, NR-12 13.1 a). Ângulos em graus a partir de +x, anti-horário.</summary>
    internal sealed class GaiolaMarinheiro
    {
        public readonly double XM, RC, YC;   // eixo do montante, raio da linha média do aro, centro (y)
        public readonly double A2, A1;       // ângulo do montante direito (~ -37°) e do esquerdo (~ 217°, já somado 360)
        public readonly double Ini, Fim;     // aro entre os montantes, encostado nos tubos (raio do tubo + 1)
        public readonly double Span, Abre;   // A1 - A2; abertura da saída lateral acima da chegada (corda >= saidaLarg)
        public readonly double RV;           // linha média das verticais: encostadas por dentro dos aros
        public readonly int Sx, N;           // lado da saída (+1 dir, -1 esq, 0 frente); divisões entre os montantes (N - 1 verticais)

        public GaiolaMarinheiro(double larg, double gaiolaD, double afast, string saida, double saidaLarg)
        {
            XM = FormaMarinheiro.EixoMontante(larg); RC = FormaMarinheiro.RaioAro(gaiolaD); YC = FormaMarinheiro.CentroGaiola(afast, XM, RC);
            A2 = Math.Atan2(afast - YC, XM) * 180 / Math.PI;
            double a1 = Math.Atan2(afast - YC, -XM) * 180 / Math.PI;
            double trim = Math.Asin((FormaMarinheiro.RT + 1) / RC) * 180 / Math.PI;      // aro termina encostado no tubo
            double ini = A2 + trim, fim = a1 - trim; if (fim < ini) fim += 360;
            if (a1 < A2) a1 += 360;
            Ini = ini; Fim = fim; A1 = a1; Span = A1 - A2;
            Sx = saida == "dir" ? 1 : saida == "esq" ? -1 : 0;
            Abre = 2 * Math.Asin(Math.Min(1, saidaLarg / 2 / RC)) * 180 / Math.PI;
            N = (int)Math.Ceiling(Span / 40.0 - 1e-6);
            RV = RC - FormaMarinheiro.TBC;
        }

        /// <summary>Ângulos inicial e final do aro no nível z: entre os montantes; acima da chegada (z > h + 1), aberto do lado da
        /// saída a partir do montante.</summary>
        public (double i0, double f0) Aro(double z, double h)
        {
            double i0 = Ini, f0 = Fim; bool acima = z > h + 1;
            if (acima && Sx > 0) i0 = A2 + Abre; else if (acima && Sx < 0) f0 = A1 - Abre;
            return (i0, f0);
        }

        /// <summary>Verticais da gaiola, na ordem: N - 1 a ângulos iguais entre os montantes, do 1º aro (niveis[0]) ao último (ou até a
        /// chegada, na abertura da saída lateral); com saída lateral, + a borda da abertura, do aro da chegada ao último aro (os
        /// aros de cima não ficam com a ponta solta). Z0/Z1 = pontas da barra (altura HBC centrada nos aros).</summary>
        public List<VerticalGaiola> Verticais(IList<double> niveis, double h)
        {
            var r = new List<VerticalGaiola>();
            double zb = niveis[0] - FormaMarinheiro.HBC / 2, zt = niveis[niveis.Count - 1] + FormaMarinheiro.HBC / 2, zc = h + FormaMarinheiro.HBC / 2;
            for (int k = 1; k < N; k++)
            {
                double angG = A2 + Span * k / N;
                bool naAbertura = (Sx > 0 && angG < A2 + Abre) || (Sx < 0 && angG > A1 - Abre);
                r.Add(new VerticalGaiola(angG, RV, YC, zb, naAbertura ? zc : zt, false));
            }
            if (Sx != 0) r.Add(new VerticalGaiola(Sx > 0 ? A2 + Abre : A1 - Abre, RV, YC, h - FormaMarinheiro.HBC / 2, zt, true));
            return r;
        }
    }

    /// <summary>Vertical da gaiola: ângulo (graus e radianos), linha média (X, Y) e pontas Z0..Z1. Borda = borda da abertura da
    /// saída lateral.</summary>
    internal readonly struct VerticalGaiola
    {
        public readonly double AngGraus, Ang, X, Y, Z0, Z1;
        public readonly bool Borda;
        public VerticalGaiola(double angGraus, double rv, double yc, double z0, double z1, bool borda)
        {
            AngGraus = angGraus; Ang = angGraus * Math.PI / 180; X = rv * Math.Cos(Ang); Y = yc + rv * Math.Sin(Ang); Z0 = z0; Z1 = z1; Borda = borda;
        }
    }
}
