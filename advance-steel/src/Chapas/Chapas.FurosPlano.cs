using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using PAGold.Comum;

namespace PAGold.Chapas
{
    /// <summary>
    /// 28/10/2026 (decisão do usuário: "regra do AS nos dois lados"): antes de cortar, o AS revalida os furos EM SÉRIE de um plano
    /// vindo do Revit com a regra do AS (PAGold.Comum.RegraFuros): ponte entre furos >= espessura; folga >= espessura até as bordas
    /// livres, a emenda e as dobras. Antes o FuroTubo cortava o que viesse (o Revit só não deixava os furos se sobreporem).
    /// - O Revit grava a série expandida, furo a furo, na lista "furos" da chapa, junto com os furos de tubo (PAG_Furos). O furo da
    ///   série é reconhecido pela forma que o Revit grava (RM_FurosSerie.cs): eixo normal à chapa e trecho de 2 x espessura centrado
    ///   na fibra média. Furo de tubo (trecho = o tubo) fica de fora, como no Revit.
    /// - Só nas formas com série no Revit: virola ("anel") e perfil/chapa plana ("perfil"). Medidas no desenvolvimento da fibra
    ///   média (como o Revit), com os padrões do Gerador.Virola/Perfil e tolerância de 0,002 mm (o plano grava 3 casas).
    /// - Problema = FormatException com a medida e o mínimo: a lista INTEIRA é recusada (a chapa sai sem furos e o resultado diz
    ///   "furos ERRO"), como a lista inválida do FuroTubo.Parse. Nunca corta parte da série.
    /// - 28/10/2026 (decisão do usuário: "A regra mais exigente nos dois, como no marinheiro"): na virola, também o furo maior que o
    ///   raio médio e a virola pequena demais, com as mensagens do Revit (RegraFuros); a volta com 1 furo não (o plano não grava o modo
    ///   da série).
    /// Sem API do AS (testável offline).
    /// </summary>
    public static class FurosPlano
    {
        /// <summary>Tolerância das medidas (mm): o plano grava coordenadas e espessura com 3 casas.</summary>
        public const double TOL = 0.002;
        /// <summary>Tolerância para reconhecer o furo da série (mm): trecho de 2 x espessura com o centro na fibra média.</summary>
        public const double TOL_FORMA = 0.05;

        /// <summary>Revalida os furos em série da chapa (o = origem e f = eixos da peça, os mesmos do gerador). Devolve quantos furos
        /// da série foram conferidos (0 = a chapa não tem furo em série). Série fora da regra: FormatException.</summary>
        public static int Revalida(JsonElement c, V3 o, Ref3 f, IList<FuroTuboDef> furos)
        {
            if (furos == null || furos.Count == 0 || c.ValueKind != JsonValueKind.Object) return 0;
            string tipo = Txt(c, "tipo", "");
            if (tipo != "anel" && tipo != "perfil") return 0;
            double e = Num(c, "e", 6.35);                       // mesmo padrão do gerador
            if (!(e > 0)) return 0;
            string nome = Txt(c, "item", ""); if (string.IsNullOrWhiteSpace(nome)) nome = Txt(c, "id", "?");
            string chapa = "chapa " + tipo + " " + nome;
            return tipo == "anel" ? Virola(c, o, f, furos, e, chapa) : Perfil(c, o, f, furos, e, chapa);
        }

        static int Virola(JsonElement c, V3 o, Ref3 f, IList<FuroTuboDef> furos, double e, string chapa)
        {
            // mesmos padrões do Gerador.Virola; "ref" é obrigatório (PlanoChapa)
            double R = LinhaMedia.Medio(Num(c, "d", 3000), e, PlanoChapa.Ref(c)) / 2, alt = Num(c, "alt", 1500);
            double ang = Math.Min(360, Num(c, "ang", 360)), ang0 = Num(c, "ang0", 0);
            bool fechada = ang >= 359.999;
            var serie = new List<Furo2D>(); var nomes = new List<string>();
            for (int i = 0; i < furos.Count; i++)
            {
                var fu = furos[i]; V3 eixo = fu.P1 - fu.P0, q = (fu.P0 + fu.P1) * 0.5 - o;
                double z = q.Dot(f.Z); V3 rad = q - f.Z * z; double rho = rad.Len;
                // furo da série: radial, trecho de 2e, centro na fibra média; o resto (furo de tubo) não entra
                if (rho < 1e-6 || Math.Abs(eixo.Len - 2 * e) > TOL_FORMA || Math.Abs(rho - R) > TOL_FORMA || Math.Abs(eixo.Unit.Dot(rad.Unit)) < 1 - 1e-4) continue;
                double a = Math.Atan2(rad.Dot(f.Y), rad.Dot(f.X)) * 180 / Math.PI - ang0;     // graus a partir da emenda / do início
                a = (a % 360 + 360) % 360;
                if (!fechada && a > ang + (360 - ang) / 2) a -= 360;                          // antes do início do arco: negativo
                double hx = 0, hy = 0;
                if (fu.Oblongo && fu.u?.Length == 3)
                {
                    V3 w = new V3(fu.u[0], fu.u[1], fu.u[2]).Unit, tg = f.Z.Cross(rad.Unit); double h = (fu.comp - fu.d) / 2;
                    hx = h * w.Dot(tg); hy = h * w.Dot(f.Z);
                }
                serie.Add(new Furo2D(R * a * Math.PI / 180, z, hx, hy, fu.d / 2)); nomes.Add("furo " + (i + 1) + " do plano");
            }
            if (serie.Count == 0) return 0;
            // 28/10/2026 (decisão do usuário: "A regra mais exigente nos dois, como no marinheiro"): as recusas que eram só do Revit,
            // onde o plano permite (PAGold.Comum.RegraFuros, mesmas contas e mensagens; tolerância TOL do plano com 3 casas): furo maior
            // que o raio médio (o furo ao longo da volta = 2 x MeiaX) e virola pequena demais. A volta com 1 furo não se confere aqui: o
            // plano grava os furos, não o modo da série (1 furo também sai de um arco, que o Revit aceita).
            for (int i = 0; i < serie.Count; i++)
            {
                string grande = RegraFuros.FuroMaiorQueORaio(2 * serie[i].MeiaX, R, TOL);
                if (grande != null) throw Recusa(chapa, serie.Count, nomes[i] + ": " + grande, REGRA_COMUM);
            }
            string pequena = RegraFuros.VirolaPequena(R, e, TOL);
            if (pequena != null) throw Recusa(chapa, serie.Count, pequena, REGRA_COMUM);
            string[] bordas = fechada ? new[] { "a emenda", "a emenda", "a borda de baixo", "a borda de cima" }
                                      : new[] { "o início da chapa", "o fim da chapa", "a borda de baixo", "a borda de cima" };
            string erro = RegraFuros.Confere(serie, nomes, fechada ? 2 * Math.PI * R : R * ang * Math.PI / 180, alt, fechada, RegraFuros.Minima(-1, e), TOL, bordas);
            if (erro != null) throw Recusa(chapa, serie.Count, erro);
            return serie.Count;
        }

        static int Perfil(JsonElement c, V3 o, Ref3 f, IList<FuroTuboDef> furos, double e, string chapa)
        {
            // mesmos padrões do Gerador.Perfil; "ref" é obrigatório (PlanoChapa); perfil inválido o PerfilGeo já recusou
            List<double> v;
            try { v = Txt(c, "perfil", "50,90,200,90,50").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToList(); }
            catch (FormatException) { return 0; }
            if (v.Count % 2 == 0) return 0;
            double comp = Num(c, "comp", 1000);
            var pts = LinhaMedia.PontosPerfil(v, e, PlanoChapa.Ref(c)); int nl = pts.Count - 1;
            var porLado = new List<Furo2D>[nl + 1]; var nomes = new List<string>[nl + 1];
            for (int i = 0; i < furos.Count; i++)
            {
                var fu = furos[i]; V3 eixo = fu.P1 - fu.P0, q = (fu.P0 + fu.P1) * 0.5 - o;
                if (Math.Abs(eixo.Len - 2 * e) > TOL_FORMA) continue;                              // furo de tubo
                double lx = q.Dot(f.X), ly = q.Dot(f.Y), lz = q.Dot(f.Z);
                for (int k = 1; k <= nl; k++)
                {
                    double ax = pts[k - 1][0], az = pts[k - 1][1], tx = pts[k][0] - ax, tz = pts[k][1] - az, L = Math.Sqrt(tx * tx + tz * tz);
                    if (L < 1e-9) continue;
                    tx /= L; tz /= L;
                    double s = (lx - ax) * tx + (lz - az) * tz, dn = -(lx - ax) * tz + (lz - az) * tx;
                    if (Math.Abs(dn) > TOL_FORMA || s < -TOL_FORMA || s > L + TOL_FORMA) continue;
                    V3 t3 = f.X * tx + f.Z * tz, n3 = f.X * (-tz) + f.Z * tx;                        // lado e normal (globais)
                    if (Math.Abs(eixo.Unit.Dot(n3)) < 1 - 1e-4) continue;
                    double hx = 0, hy = 0;
                    if (fu.Oblongo && fu.u?.Length == 3)
                    {
                        V3 w = new V3(fu.u[0], fu.u[1], fu.u[2]).Unit; double h = (fu.comp - fu.d) / 2;
                        hx = h * w.Dot(f.Y); hy = h * w.Dot(t3);
                    }
                    (porLado[k] ??= new List<Furo2D>()).Add(new Furo2D(ly, s, hx, hy, fu.d / 2));
                    (nomes[k] ??= new List<string>()).Add("furo " + (i + 1) + " do plano");
                    break;
                }
            }
            int n = 0;
            for (int k = 1; k <= nl; k++)
            {
                if (porLado[k] == null) continue;
                n += porLado[k].Count;
                double L = Math.Sqrt((pts[k][0] - pts[k - 1][0]) * (pts[k][0] - pts[k - 1][0]) + (pts[k][1] - pts[k - 1][1]) * (pts[k][1] - pts[k - 1][1]));
                string ini = k > 1 ? "a dobra do início do lado " + k : "a borda livre (início do lado " + k + ")";
                string fim = k < nl ? "a dobra do fim do lado " + k : "a borda livre (fim do lado " + k + ")";
                string erro = RegraFuros.Confere(porLado[k], nomes[k], comp, L, false, RegraFuros.Minima(-1, e), TOL,
                    new[] { "a ponta da chapa (início do comprimento)", "a ponta da chapa (fim do comprimento)", ini, fim });
                if (erro != null) throw Recusa(chapa, porLado[k].Count, erro);
            }
            return n;
        }

        const string REGRA_PONTE_FOLGA = "regra do AS: ponte e folga >= espessura", REGRA_COMUM = "regra comum com o Revit";
        static FormatException Recusa(string chapa, int n, string erro, string regra = REGRA_PONTE_FOLGA) => new FormatException(
            chapa + ", furos em série do Revit (" + n + "): " + erro + " - " + regra + "; furos do plano não aplicados nesta chapa");

        static double Num(JsonElement c, string n, double p) => c.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : p;
        static string Txt(JsonElement c, string n, string p) => c.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : p;
    }
}
