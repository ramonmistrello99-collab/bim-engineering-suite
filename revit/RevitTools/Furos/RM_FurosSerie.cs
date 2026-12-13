using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using PAGold.Comum;

namespace PAGold.RevitTools
{
    /// <summary>26/10/2026: furos em série nas famílias de chapas PAG_Chapa_* (parâmetro de instância PAG_FurosSerie).
    /// Sem API do Revit: o MESMO código expande a série para a geometria do Revit, para a exportação ("furos" do plano, que o AS
    /// já consome por cilindro; oblongo com "comp"/"u") e para os testes offline. A série é guardada como DEFINIÇÃO, nunca como
    /// furos soltos: mover, atualizar a família, exportar e reimportar re-expandem a mesma definição - nada duplica.
    /// PAG_Furos (furos de tubo individuais) continua separado e inalterado.
    /// 28/10/2026: passo, posições e poligonal média vêm de Plugins/Comum (PAGold.Comum.SerieFuros/LinhaMedia), partilhados com o
    /// AS; e vale a regra de aceite do AS (PAGold.Comum.RegraFuros): ponte entre furos e folga até a borda, a emenda e a dobra
    /// >= espessura, no desenvolvimento da fibra média (antes só não podiam se sobrepor nem cruzar a emenda/borda).
    /// 28/10/2026 (decisão do usuário: "A regra mais exigente nos dois"): as recusas que eram só daqui (furo maior que o raio, virola
    /// pequena, volta com 1 furo) também estão no Comum (RegraFuros) e valem no AS; o limite de quantidade (MAX_FUROS) fica de cada plugin.</summary>
    public static class FurosSerie
    {
        public const string ESQUEMA = "PAGFS1";
        public const int MAX_FUROS = 720;
        // Distância entre o primeiro e o último centro, não comprimento incluindo bordas.
        public static double PassoPorComprimento(int quantidade, double comprimento)
        {
            if (quantidade < 1 || quantidade > MAX_FUROS || !double.IsFinite(comprimento) || comprimento < 0)
                throw new FormatException("Quantidade ou comprimento total inválido.");
            if (quantidade == 1)
            {
                if (comprimento != 0) throw new FormatException("Com um furo, a distância entre o primeiro e o último centro deve ser zero.");
                return 0;
            }
            if (comprimento == 0) throw new FormatException("Informe um comprimento maior que zero para distribuir vários furos.");
            return SerieFuros.PassoPorComprimento(quantidade, comprimento);
        }
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        public sealed class Serie
        {
            public string Forma = "redondo";    // redondo | oblongo
            public double D;                    // Ø (oblongo: largura), mm
            public double C;                    // oblongo: comprimento total, mm (> D)
            public string Orient = "";          // oblongo - virola: axial | circ ; perfil: long | transv
            public int N;                       // quantidade
            public string Modo = "";            // virola: volta | arco ; perfil: long | transv (direção da fileira)
            public double Passo;                // virola arco: graus ; virola volta: 0 = 360/N ; perfil: mm centro a centro
            public double A0;                   // virola: ângulo do 1º furo a partir da emenda (início da chapa), graus
            public double Z;                    // virola: altura do centro a partir da borda de baixo, mm
            public int Lado = 1;                // perfil: lado (1 = primeiro lado do PAG_Perfil)
            public double S;                    // perfil: 1º centro ao longo do comprimento (Y local), mm
            public double V;                    // perfil: 1º centro ao longo do lado, a partir do início do lado, mm
            public Serie Copia() => (Serie)MemberwiseClone();
        }

        /// <summary>Chapa nos eixos locais da instância (mm/graus). anel: R = raio da fibra média, Abertura a partir da emenda,
        /// Ang0 = PAG_Ang0 (posição da emenda). perfil: poligonal média (x, z) estendida em Y por Comp.</summary>
        public sealed class Geo
        {
            public string Tipo; public double E;
            public double R, Alt, Abertura, Ang0;
            public List<double[]> Pts; public double Comp;
            public bool Fechado => Abertura >= 359.999;
        }

        /// <summary>Furo expandido, eixos locais (mm): trecho P0-P1 do eixo (atravessa a espessura), Ø D; C > 0 = oblongo de
        /// comprimento total C na direção unitária U (perpendicular ao eixo). Desenv/Face (28/10/2026): o furo no desenvolvimento
        /// da fibra média (virola: X = arco a partir da emenda, Y = altura; perfil: X = comprimento, Y = posição no lado Face).</summary>
        public sealed class FuroLocal { public double[] P0, P1, U; public double D, C, Pos; public int Serie, Indice; internal Furo2D Desenv; internal int Face; }

        // ---------------- texto (esquema versionado) ----------------
        static readonly string[] Chaves = { "forma", "d", "c", "orient", "n", "modo", "passo", "a0", "z", "lado", "s", "v" };
        static string F(double v) => Math.Round(v, 4).ToString("0.####", CI);
        static FormatException Erro(int i, string m) => new FormatException("PAG_FurosSerie, série " + i + ": " + m + ". Nada foi alterado.");

        public static Dictionary<string, string> Campos(Serie s) => new Dictionary<string, string>
        {
            ["forma"] = s.Forma, ["d"] = F(s.D), ["c"] = F(s.C), ["orient"] = s.Orient, ["n"] = s.N.ToString(CI), ["modo"] = s.Modo,
            ["passo"] = F(s.Passo), ["a0"] = F(s.A0), ["z"] = F(s.Z), ["lado"] = s.Lado.ToString(CI), ["s"] = F(s.S), ["v"] = F(s.V)
        };

        public static string Texto(IEnumerable<Serie> lista)
        {
            var l = (lista ?? Enumerable.Empty<Serie>()).ToList();
            if (l.Count == 0) return "";
            var sb = new StringBuilder(ESQUEMA);
            foreach (var s in l) { var c = Campos(s); sb.Append('|').Append(string.Join(",", Chaves.Select(k => k + "=" + c[k]))); }
            return sb.ToString();
        }

        /// <summary>Lê PAG_FurosSerie. Vazio = sem série. Esquema desconhecido, campo desconhecido/repetido ou valor inválido =
        /// FormatException (nunca descarta em silêncio).</summary>
        public static List<Serie> Le(string texto)
        {
            var r = new List<Serie>();
            string t = (texto ?? "").Trim();
            if (t == "") return r;
            string[] partes = t.Split('|');
            if (partes[0].Trim() != ESQUEMA)
                throw new FormatException("PAG_FurosSerie: esquema '" + (partes[0].Length > 20 ? partes[0].Substring(0, 20) : partes[0]) + "' não reconhecido (esperado " + ESQUEMA + "). Atualize o plugin. Nada foi alterado.");
            for (int i = 1; i < partes.Length; i++)
            {
                if (partes[i].Trim() == "") throw Erro(i, "série vazia");
                var s = new Serie(); var vistos = new HashSet<string>();
                foreach (string campo in partes[i].Split(','))
                {
                    int k = campo.IndexOf('=');
                    string nome = k > 0 ? campo.Substring(0, k).Trim().ToLowerInvariant() : "", valor = k > 0 ? campo.Substring(k + 1).Trim() : "";
                    if (nome == "" || !vistos.Add(nome)) throw Erro(i, "campo '" + campo.Trim() + "' inválido ou repetido");
                    double Num()
                    {
                        if (!double.TryParse(valor, NumberStyles.Float, CI, out double x) || !double.IsFinite(x)) throw Erro(i, nome + " = '" + valor + "' não é número (use ponto decimal)");
                        return x;
                    }
                    int Int() { double x = Num(); if (x != Math.Floor(x) || Math.Abs(x) > 1e6) throw Erro(i, nome + " precisa ser inteiro"); return (int)x; }
                    switch (nome)
                    {
                        case "forma": s.Forma = valor.ToLowerInvariant(); break;
                        case "orient": s.Orient = valor.ToLowerInvariant(); break;
                        case "modo": s.Modo = valor.ToLowerInvariant(); break;
                        case "d": s.D = Num(); break;
                        case "c": s.C = Num(); break;
                        case "passo": s.Passo = Num(); break;
                        case "a0": s.A0 = Num(); break;
                        case "z": s.Z = Num(); break;
                        case "s": s.S = Num(); break;
                        case "v": s.V = Num(); break;
                        case "n": s.N = Int(); break;
                        case "lado": s.Lado = Int(); break;
                        default: throw Erro(i, "campo desconhecido '" + nome + "'");
                    }
                }
                if (s.Forma != "redondo" && s.Forma != "oblongo") throw Erro(i, "forma '" + s.Forma + "' (use redondo ou oblongo)");
                if (!(s.D > 0)) throw Erro(i, "Ø precisa ser maior que zero");
                if (s.Forma == "oblongo" && !(s.C > s.D)) throw Erro(i, "oblongo: comprimento total (c) precisa ser maior que a largura (d)");
                if (s.N < 1 || s.N > MAX_FUROS) throw Erro(i, "quantidade precisa estar entre 1 e " + MAX_FUROS);
                r.Add(s);
            }
            return r;
        }

        // ---------------- expansão + validação ----------------
        /// <summary>Furos de todas as séries (eixos locais, mm). Qualquer erro vai para 'erros' com o nº da série e a série
        /// inteira fica de fora: quem chama NÃO deve gravar/gerar com erros (a janela bloqueia, a geometria e a exportação falham alto).</summary>
        public static List<FuroLocal> Expande(IList<Serie> lista, Geo g, List<string> erros)
        {
            var r = new List<FuroLocal>();
            for (int i = 0; i < lista.Count; i++)
            {
                var es = new List<string>();
                var fs = g == null ? null : g.Tipo == "anel" ? Anel(lista[i], g, es) : g.Tipo == "perfil" ? Perfil(lista[i], g, es) : null;
                if (fs == null && es.Count == 0) es.Add("forma de chapa sem furos em série (suportadas: virola PAG_Chapa_Virola e perfil/chapa plana PAG_Chapa_Perfil)");
                if (es.Count > 0) { erros.AddRange(es.Select(e => "série " + (i + 1) + ": " + e)); continue; }
                foreach (var f in fs) { f.Serie = i + 1; r.Add(f); }
            }
            if (r.Count > MAX_FUROS) erros.Add("total de " + r.Count + " furos passa do limite de " + MAX_FUROS);
            // séries diferentes que se encostam (círculo envolvente, conservador) e, desde 28/10/2026 (regra do AS), com ponte menor
            // que a espessura no desenvolvimento (virola: na fibra média, pela emenda se for mais perto; perfil: no mesmo lado)
            double periodo = g != null && g.Tipo == "anel" && g.Fechado ? 2 * Math.PI * g.R : 0, minimo = g == null ? 0 : RegraFuros.Minima(-1, g.E);
            for (int a = 0; a < r.Count && erros.Count == 0; a++)
                for (int b = a + 1; b < r.Count; b++)
                {
                    if (r[a].Serie == r[b].Serie) continue;
                    bool encosta = Dist(Centro(r[a]), Centro(r[b])) < (Env(r[a]) + Env(r[b])) / 2 + 1e-6;
                    double ponte = r[a].Face == r[b].Face ? RegraFuros.Ponte(r[a].Desenv, r[b].Desenv, periodo) : double.PositiveInfinity;
                    if (encosta || RegraFuros.Abaixo(ponte, minimo))
                    { erros.Add("série " + r[a].Serie + " furo " + r[a].Indice + " encosta na série " + r[b].Serie + " furo " + r[b].Indice + (encosta ? " (possível sobreposição)" : " (" + RegraFuros.TextoPonte(ponte, minimo) + ")")); break; }
                }
            return r;
        }
        static double[] Centro(FuroLocal f) => new[] { (f.P0[0] + f.P1[0]) / 2, (f.P0[1] + f.P1[1]) / 2, (f.P0[2] + f.P1[2]) / 2 };
        static double Env(FuroLocal f) => f.C > 0 ? f.C : f.D;
        static double Dist(double[] a, double[] b) => Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]) + (a[2] - b[2]) * (a[2] - b[2]));

        static List<FuroLocal> Anel(Serie s, Geo g, List<string> err)
        {
            if (!(g.R > 0 && g.Alt > 0 && g.E > 0 && g.Abertura > 0)) { err.Add("dimensões da virola inválidas"); return null; }
            if (s.Modo != "volta" && s.Modo != "arco") { err.Add("distribuição na virola: 'volta' (360°) ou 'arco'"); return null; }
            bool obl = s.Forma == "oblongo";
            if (obl && s.Orient != "axial" && s.Orient != "circ") { err.Add("oblongo na virola: orientação 'axial' ou 'circ' (circunferencial)"); return null; }
            double circ = obl && s.Orient == "circ" ? s.C : s.D, axial = obl && s.Orient == "axial" ? s.C : s.D;
            // 28/10/2026 (decisão do usuário: "A regra mais exigente nos dois, como no marinheiro"): estas recusas foram para o Comum
            // (PAGold.Comum.RegraFuros, mesmas contas e mensagens) e valem também no AS (comando de furos e revalidação do plano)
            string recusa = RegraFuros.FuroMaiorQueORaio(circ, g.R) ?? RegraFuros.VirolaPequena(g.R, g.E);
            if (recusa != null) { err.Add(recusa); return null; }
            // 28/10/2026 - regra do AS (PAGold.Comum.RegraFuros): ponte entre furos e folga até as bordas e a emenda >= espessura,
            // medidas no desenvolvimento da fibra média (arco = raio médio x ângulo). As recusas de antes (sobrepor, cruzar) ficam.
            double minimo = RegraFuros.Minima(-1, g.E), hw = Math.Asin(circ / 2 / g.R) * 180 / Math.PI, passo;
            double Arco(double graus) => g.R * graus * Math.PI / 180;
            if (s.Modo == "volta")
            {
                if (!g.Fechado) { err.Add("volta completa só em virola fechada (PAG_Abertura = 360°); use 'arco'"); return null; }
                string umFuro = RegraFuros.VoltaComUmFuro(s.N); if (umFuro != null) { err.Add(umFuro); return null; }   // 28/10/2026: Comum (vale no AS também)
                passo = SerieFuros.PassoNaVolta(s.N, 360.0);
                if (s.Passo != 0 && Math.Abs(s.Passo - passo) > 1e-4) { err.Add("na volta completa o passo é 360/" + s.N + " = " + F(passo) + "° (informado " + F(s.Passo) + "°): deixe 0 ou corrija"); return null; }
            }
            else
            {
                passo = s.Passo;
                if (s.N > 1 && !(passo > 0)) { err.Add("passo (graus) precisa ser maior que zero"); return null; }
                if (s.N > 1 && (s.N - 1) * passo + 2 * hw > 360 - 1e-9) { err.Add("o arco passa de uma volta e o último furo encontra o primeiro: use 'volta'"); return null; }
            }
            if (s.N > 1)
            {
                double arco = Arco(passo), ponte = arco - circ;
                if (passo <= 2 * hw + 1e-6 || RegraFuros.Abaixo(ponte, minimo))
                {
                    err.Add((passo <= 2 * hw + 1e-6 ? "furos sobrepostos" : "furos perto demais") + ": passo " + F(passo) + "° = " + F(arco) + " mm na fibra média, furo de " + F(circ) + " mm - "
                        + RegraFuros.TextoPonte(ponte, minimo) + "; passo mínimo " + F(Math.Max(2 * hw, (circ + minimo) / g.R * 180 / Math.PI)) + "°" + (s.Modo == "volta" ? "; na volta cabem no máximo " + MaxNaVolta(g, circ, minimo, hw) + " furos" : ""));
                    return null;
                }
                // arco em virola fechada que passa pela emenda: entre o último furo e o primeiro (indo pela volta) também vale a ponte
                if (s.Modo == "arco" && g.Fechado && RegraFuros.Abaixo(Arco(360 - (s.N - 1) * passo) - circ, minimo))
                { err.Add("o arco quase fecha a volta: entre o último furo e o primeiro, " + RegraFuros.TextoPonte(Arco(360 - (s.N - 1) * passo) - circ, minimo) + "; diminua o passo ou use 'volta'"); return null; }
            }
            if (s.Z - axial / 2 < -1e-9 || s.Z + axial / 2 > g.Alt + 1e-9) { err.Add("altura do centro " + F(s.Z) + " mm deixa o furo (" + F(axial) + " mm) fora da virola (altura " + F(g.Alt) + " mm)"); return null; }
            double fBaixo = s.Z - axial / 2, fCima = g.Alt - s.Z - axial / 2;
            if (RegraFuros.Abaixo(Math.Min(fBaixo, fCima), minimo))
            { err.Add("altura do centro " + F(s.Z) + " mm (furo de " + F(axial) + " mm, virola de " + F(g.Alt) + " mm): " + RegraFuros.TextoFolga(fBaixo <= fCima ? "a borda de baixo" : "a borda de cima", Math.Min(fBaixo, fCima), minimo)); return null; }
            var r = new List<FuroLocal>(); double h = g.E;
            for (int k = 0; k < s.N; k++)
            {
                double a = SerieFuros.Posicao(s.A0, k, passo);
                if (g.Fechado)
                {
                    a = (a % 360 + 360) % 360; if (a > 360 - 1e-9) a = 0;
                    if (Math.Min(a, 360 - a) < hw - 1e-9) { err.Add("furo " + (k + 1) + " (" + F(a) + "° da emenda) cruza a emenda" + (s.Modo == "volta" ? ": use ângulo inicial de meio passo (" + F(passo / 2) + "°)" : "")); return null; }
                    double fe = Arco(Math.Min(a, 360 - a)) - circ / 2;
                    if (RegraFuros.Abaixo(fe, minimo))
                    {
                        err.Add("furo " + (k + 1) + " (" + F(a) + "° da emenda): " + RegraFuros.TextoFolga("a emenda", fe, minimo)
                            + (s.Modo != "volta" ? "" : Math.Abs(s.A0 - passo / 2) > 1e-6 ? "; use ângulo inicial de meio passo (" + F(passo / 2) + "°)" : "; na volta cabem no máximo " + MaxNaVolta(g, circ, minimo, hw) + " furos"));
                        return null;
                    }
                }
                else
                {
                    if (a - hw < -1e-9 || a + hw > g.Abertura + 1e-9) { err.Add("furo " + (k + 1) + " (" + F(a) + "°) fora da chapa (0 a " + F(g.Abertura) + "° a partir do início)"); return null; }
                    double fi = Arco(a) - circ / 2, ff = Arco(g.Abertura - a) - circ / 2;
                    if (RegraFuros.Abaixo(Math.Min(fi, ff), minimo)) { err.Add("furo " + (k + 1) + " (" + F(a) + "°, chapa de 0 a " + F(g.Abertura) + "°): " + RegraFuros.TextoFolga(fi <= ff ? "o início da chapa" : "o fim da chapa", Math.Min(fi, ff), minimo)); return null; }
                }
                double rad = (g.Ang0 + a) * Math.PI / 180, cx = Math.Cos(rad), cy = Math.Sin(rad);
                var f = new FuroLocal { D = s.D, C = obl ? s.C : 0, Indice = k + 1, Pos = a,
                    P0 = new[] { cx * (g.R - h), cy * (g.R - h), s.Z }, P1 = new[] { cx * (g.R + h), cy * (g.R + h), s.Z } };
                if (obl) f.U = s.Orient == "axial" ? new[] { 0.0, 0.0, 1.0 } : new[] { -cy, cx, 0.0 };
                f.Desenv = new Furo2D(Arco(a), s.Z, obl && s.Orient == "circ" ? (s.C - s.D) / 2 : 0, obl && s.Orient == "axial" ? (s.C - s.D) / 2 : 0, s.D / 2);
                r.Add(f);
            }
            return r;
        }

        /// <summary>Quantos furos cabem na volta completa com o 1º a meio passo: folga até a emenda (meio passo menos meio furo),
        /// ponte entre furos (passo menos o furo) >= mínimo, sem sobrepor.</summary>
        static int MaxNaVolta(Geo g, double circ, double minimo, double hw)
        {
            double porFolga = Math.PI * g.R / (circ / 2 + minimo), porPonte = 2 * Math.PI * g.R / (circ + minimo), porCorda = 180 / Math.Max(1e-9, hw);
            return Math.Max(0, (int)Math.Floor(Math.Min(porFolga, Math.Min(porPonte, porCorda)) - 1e-9));
        }

        static List<FuroLocal> Perfil(Serie s, Geo g, List<string> err)
        {
            if (g.Pts == null || g.Pts.Count < 2 || !(g.Comp > 0) || !(g.E > 0)) { err.Add("dimensões do perfil inválidas"); return null; }
            int nl = g.Pts.Count - 1;
            if (s.Lado < 1 || s.Lado > nl) { err.Add("lado " + s.Lado + " não existe (o perfil tem " + nl + " lado(s))"); return null; }
            if (s.Modo != "long" && s.Modo != "transv") { err.Add("fileira no perfil: 'long' (ao longo do comprimento) ou 'transv' (ao longo do lado)"); return null; }
            bool obl = s.Forma == "oblongo";
            if (obl && s.Orient != "long" && s.Orient != "transv") { err.Add("oblongo no perfil: orientação 'long' ou 'transv'"); return null; }
            double[] a = g.Pts[s.Lado - 1], b = g.Pts[s.Lado];
            double tx = b[0] - a[0], tz = b[1] - a[1], L = Math.Sqrt(tx * tx + tz * tz);
            if (L < 1e-6) { err.Add("lado de comprimento nulo"); return null; }
            tx /= L; tz /= L;
            double emY = obl && s.Orient == "long" ? s.C : s.D, emV = obl && s.Orient == "transv" ? s.C : s.D;
            double m0 = s.Lado > 1 ? g.E : 0, m1 = s.Lado < nl ? g.E : 0;          // folga de 1 espessura até cada dobra
            // 28/10/2026 - regra do AS (PAGold.Comum.RegraFuros): ponte entre furos >= espessura e folga >= espessura também até as
            // bordas livres (pontas do comprimento e do perfil); antes a borda livre aceitava folga 0 e a ponte só não podia ser < 0
            double minimo = RegraFuros.Minima(-1, g.E);
            double naFileira = s.Modo == "long" ? emY : emV;
            if (s.N > 1 && (!(s.Passo > naFileira + 1e-6) || RegraFuros.Abaixo(s.Passo - naFileira, minimo)))
            {
                err.Add((s.Passo > naFileira + 1e-6 ? "furos perto demais" : "furos sobrepostos") + ": passo " + F(s.Passo) + " mm, furo de " + F(naFileira) + " mm na direção da fileira - "
                    + RegraFuros.TextoPonte(s.Passo - naFileira, minimo) + "; passo mínimo " + F(naFileira + minimo) + " mm");
                return null;
            }
            var r = new List<FuroLocal>(); double h = g.E;
            for (int k = 0; k < s.N; k++)
            {
                // posição na fileira (PAGold.Comum.SerieFuros): a fileira anda em y (long) ou em v (transv); a outra fica no 1º centro
                double y = SerieFuros.Posicao(s.S, s.Modo == "long" ? k : 0, s.Passo), v = SerieFuros.Posicao(s.V, s.Modo == "transv" ? k : 0, s.Passo);
                if (y - emY / 2 < -1e-9 || y + emY / 2 > g.Comp + 1e-9) { err.Add("furo " + (k + 1) + " fora do comprimento (centro em " + F(y) + " mm, chapa de " + F(g.Comp) + " mm)"); return null; }
                if (v - emV / 2 < m0 - 1e-9 || v + emV / 2 > L - m1 + 1e-9) { err.Add("furo " + (k + 1) + " fora do lado " + s.Lado + " (centro a " + F(v) + " mm do início, lado de " + F(L) + " mm" + (m0 + m1 > 0 ? ", folga de " + F(g.E) + " mm até a dobra" : "") + ")"); return null; }
                double fy = Math.Min(y - emY / 2, g.Comp - y - emY / 2);
                if (RegraFuros.Abaixo(fy, minimo)) { err.Add("furo " + (k + 1) + " (centro em " + F(y) + " mm, chapa de " + F(g.Comp) + " mm): " + RegraFuros.TextoFolga("a ponta da chapa", fy, minimo)); return null; }
                double fv0 = v - emV / 2, fv1 = L - v - emV / 2;      // até o início e o fim do lado; dobra já conferida acima (m0/m1)
                if ((s.Lado == 1 && RegraFuros.Abaixo(fv0, minimo)) || (s.Lado == nl && RegraFuros.Abaixo(fv1, minimo)))
                { err.Add("furo " + (k + 1) + " (centro a " + F(v) + " mm do início do lado " + s.Lado + ", lado de " + F(L) + " mm): " + RegraFuros.TextoFolga("a borda livre do perfil", s.Lado == 1 && RegraFuros.Abaixo(fv0, minimo) ? fv0 : fv1, minimo)); return null; }
                double cx = a[0] + tx * v, cz = a[1] + tz * v, nx = -tz, nz = tx;
                var f = new FuroLocal { D = s.D, C = obl ? s.C : 0, Indice = k + 1, Pos = s.Modo == "long" ? y : v,
                    P0 = new[] { cx - nx * h, y, cz - nz * h }, P1 = new[] { cx + nx * h, y, cz + nz * h } };
                if (obl) f.U = s.Orient == "long" ? new[] { 0.0, 1.0, 0.0 } : new[] { tx, 0.0, tz };
                f.Desenv = new Furo2D(y, v, obl && s.Orient == "long" ? (s.C - s.D) / 2 : 0, obl && s.Orient == "transv" ? (s.C - s.D) / 2 : 0, s.D / 2); f.Face = s.Lado;
                r.Add(f);
            }
            return r;
        }

        // 28/10/2026: a poligonal média do perfil (antes PerfilPontos) é PAGold.Comum.LinhaMedia.PontosPerfil, a mesma do AS (PerfilGeo).

        /// <summary>Campos extras do item de "furos" no plano para oblongo (o AS 1.1.1 lê; redondo = "" e o item fica igual ao antigo).</summary>
        public static string JsonOblongo(double comp, double[] uGlobal)
            => comp > 0 && uGlobal != null ? ", \"comp\": " + comp.ToString("0.###", CI) + ", \"u\": [" + string.Join(", ", uGlobal.Select(x => Math.Round(x, 9).ToString("0.#########", CI))) + "]" : "";

        public static string Resumo(Serie s, Geo g)
        {
            string furo = s.Forma == "oblongo" ? "oblongo " + F(s.D) + "x" + F(s.C) + " " + s.Orient : "Ø" + F(s.D);
            if (g != null && g.Tipo == "anel")
            {
                double p = s.Modo == "volta" ? 360.0 / Math.Max(1, s.N) : s.Passo;
                return s.N + " x " + furo + (s.Modo == "volta" ? ", volta 360°" : ", arco") + ", passo " + F(p) + "° (" + F(g.R * p * Math.PI / 180) + " mm na fibra média), 1º a " + F(s.A0) + "° da emenda, z = " + F(s.Z) + " mm";
            }
            return s.N + " x " + furo + ", lado " + s.Lado + ", fileira " + (s.Modo == "long" ? "ao longo do comprimento" : "ao longo do lado") + ", passo " + F(s.Passo) + " mm c/c, 1º em s = " + F(s.S) + " / v = " + F(s.V) + " mm";
        }
    }
}
