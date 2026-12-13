// =====================================================================================
// PerfilBr.cs - regras partilhadas AS RM x RVT RM (Plugins/Comum, 31/10/2026): nome nativo do AS (inglês, ponto decimal) -> descrição em
//   português do Brasil. Usuário (31/10/2026): "essa descrição tinha que ser em português e padrão BR".
//   Antes a regra existia em três cópias (RMV1_Materials.PerfilEmPortugues, Desenho.RotuloBr e cortes_tanque.desc_perfil); a revisão de código
//   do mesmo dia achou o mesmo defeito nas três (cantoneira métrica "L 50x50x5" virava polegadas). Agora há UMA cópia em C# (esta) e a do
//   Python do fluxo (cortes_tanque.py, desc_perfil), travadas pelos MESMOS casos em tests/dados/perfil-br-casos.json (test-materials.cs e
//   test-cortes-tanque.py).
//   Pipe3STD            -> TUBO 3" SCH 40     (STD = SCH 40 até 10"; XS = SCH 80 até 8"; fora disso fica STD / XS; XXS fica XXS) (ASME B36.10)
//   L1 1/2X1 1/2X3/16   -> CANTONEIRA 1.1/2" x 1.1/2" x 3/16"   SÓ quando algum dos três tamanhos tem fração: "L 50x50x5" (milímetros) não casa
//   Pl 4.8x125x120      -> CH 4,8x125x120     (uma casa decimal, vírgula)
//   RB 3/8              -> BARRA REDONDA Ø3/8"   (AISC RoundBar; 04/11/2026, alças da tampa do tanque)
// =====================================================================================
using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PAGold.Comum
{
    internal static class PerfilBr
    {
        const string Frac = @"\d+(?:[ \-]\d+/\d+|/\d+)?";
        static readonly Regex RxPipe = new Regex("^PIPE\\s*(" + Frac + ")\\s*(STD|XS|XXS)$", RegexOptions.IgnoreCase);
        static readonly Regex RxCantoneira = new Regex("^L\\s*(" + Frac + ")\\s*X\\s*(" + Frac + ")\\s*X\\s*(\\d+(?:/\\d+)?)$", RegexOptions.IgnoreCase);
        // barra redonda do AS (AISC RoundBar "RB 3/8", 04/11/2026: alças da tampa do tanque) -> BARRA REDONDA Ø3/8"
        static readonly Regex RxBarraRedonda = new Regex("^RB\\s*(" + Frac + ")$", RegexOptions.IgnoreCase);
        static readonly Regex RxChapa =new Regex(@"^Pl\s+(\d+(?:\.\d+)?)x(\d+(?:\.\d+)?)x(\d+(?:\.\d+)?)$", RegexOptions.IgnoreCase);
        static readonly Regex RxInteiro = new Regex(@"^\d+");

        /// <summary>"1 1/2" -> "1.1/2" (escrita BR de polegada fracionária).</summary>
        static string Polegadas(string v) => Regex.Replace(v.Trim(), @"[ \-](?=\d+/\d+)", ".");

        /// <summary>Tubo ou cantoneira em polegadas do AS em português; null se o nome não é um desses (inclusive cantoneira métrica).</summary>
        public static string Perfil(string nativo)
        {
            string n = (nativo ?? "").Trim();
            var p = RxPipe.Match(n);
            if (p.Success)
            {
                string d = Polegadas(p.Groups[1].Value), cl = p.Groups[2].Value.ToUpperInvariant();
                int.TryParse(RxInteiro.Match(d).Value, out int inteiro);
                string sch = cl == "STD" ? (inteiro <= 10 ? "SCH 40" : "STD") : cl == "XS" ? (inteiro <= 8 ? "SCH 80" : "XS") : "XXS";
                return "TUBO " + d + "\" " + sch;
            }
            var l = RxCantoneira.Match(n);
            if (l.Success && (l.Groups[1].Value + l.Groups[2].Value + l.Groups[3].Value).Contains("/"))
                return "CANTONEIRA " + Polegadas(l.Groups[1].Value) + "\" x " + Polegadas(l.Groups[2].Value) + "\" x " + l.Groups[3].Value + "\"";
            var rb = RxBarraRedonda.Match(n);
            if (rb.Success) return "BARRA REDONDA Ø" + Polegadas(rb.Groups[1].Value) + "\"";
            return null;
        }

        /// <summary>Rótulo de chapa do AS ("Pl 4.8x125x120") em português ("CH 4,8x125x120"); null se não for.</summary>
        public static string Chapa(string nativo)
        {
            var c = RxChapa.Match((nativo ?? "").Trim());
            return c.Success ? "CH " + Casa1(c.Groups[1].Value) + "x" + Casa1(c.Groups[2].Value) + "x" + Casa1(c.Groups[3].Value) : null;
        }

        /// <summary>Rótulo nativo sob um detalhe: perfil ou chapa; null se não é de nenhum dos dois.</summary>
        public static string Rotulo(string nativo) => Perfil(nativo) ?? Chapa(nativo);

        static string Casa1(string v) => Math.Round(double.Parse(v, CultureInfo.InvariantCulture), 1).ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',');
    }
}
