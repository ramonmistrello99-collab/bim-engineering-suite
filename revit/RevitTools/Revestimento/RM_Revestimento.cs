// R-REVESTIMENTO (11/12/2026, pedido do dono na moega 100): distribuição das placas de revestimento de desgaste numa face plana.
// Sem API do Revit (testável offline: Testes\Plugins\RVT_RM\test-revestimento.ps1). Tudo em mm, no plano da face (u = horizontal,
// v = subindo a face).
// Regra do dono: placas 395x395 e 195x395 (PRJ0001, dono 11/12/2026; antes eram duas 195x195 empilhadas); fileiras desencontradas meia
// placa; nas pontas das fileiras desencontradas, a 195x395 em pé, para nenhuma junta vertical seguir reta de uma fileira para a outra ("sem caminho preferencial", inclusive na 1ª e na
// última); placas da borda recortadas no contorno da chapa. Dono 11/12/2026: recorte com menor lado útil < 100 mm não existe (a borda
// fica sem revestimento) e recortes iguais têm a mesma marca (desenho de corte).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace PAGold.RevitTools
{
    public struct P2
    {
        public double U, V;
        public P2(double u, double v) { U = u; V = v; }
        public override string ToString() => U.ToString("0.#", CultureInfo.InvariantCulture) + "," + V.ToString("0.#", CultureInfo.InvariantCulture);
    }

    public sealed class PecaRev
    {
        public bool Grande;          // 395 (true) ou 195
        public bool Inteira;         // false = recortada no contorno
        public double U0, V0;        // canto inferior esquerdo do módulo (antes do recorte)
        public int Fileira;
        public List<P2> Contorno = new List<P2>();
        public List<P2> Furos = new List<P2>();
        public double Area;
    }

    /// <summary>Valores da janela do comando (gravados em %LOCALAPPDATA%\RVT RM\revestimento.txt).</summary>
    public sealed class ConfigRev
    {
        public double Grande = 395, Pequena = 195, Espessura = 19.05, Folga = 5, Borda = 5;
        public double PassoFuro = 200, MargemFuro = 30, Parafuso = 19.05, AreaMin = 2000;
        // rosca sobrando além da porca: soma ao aperto (BindingLengthAddition). Dono 11/12/2026: comprimento normal (0); o +10 do
        // ensaio 15 deixava a ponta comprida. Campo renomeado (RoscaExtra) para o "RoscaMais=10" salvo não valer mais.
        public double RoscaExtra = 0;
        public double LarguraMin = 100;   // recorte mais estreito que isso não vira placa (0 = desliga)
        // furo como a placa original (PRJ0001, folha 19,05x395x395: furo Ø22 escareado 90°, cabeça Ø38; dono 11/12/2026); Ø22 passante na chapa
        public double Furo = 22, Cabeca = 38, Angulo = 90;
        // parafuso escareado 3/4" do banco do Revit Steel: furo escareado 78°, cabeça Ø34,9 rente à placa (ensaios 09..12, 11/12/2026);
        // montagem "MuS" = porca + arruela (o Revit mostra "NaW"; dono 11/12/2026)
        public string Norma = "ASTM A325 CSK", Classe = "10.9", Montagem = "MuS", Material = "Aço antidesgaste 400 HB";

        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        public static readonly string[] Campos = { "Grande", "Pequena", "Espessura", "Folga", "Borda", "PassoFuro", "MargemFuro", "Parafuso", "RoscaExtra", "AreaMin", "LarguraMin", "Furo", "Cabeca", "Angulo", "Norma", "Classe", "Montagem", "Material" };
        public string Le(string k)
        {
            switch (k)
            {
                case "Norma": return Norma; case "Classe": return Classe; case "Montagem": return Montagem; case "Material": return Material;
                default: return ((double)GetType().GetField(k).GetValue(this)).ToString("0.###", CI);
            }
        }
        /// <summary>Grava um campo; devolve o erro (texto para o usuário) ou null.</summary>
        public string Grava(string k, string v)
        {
            v = (v ?? "").Trim();
            switch (k)
            {
                case "Norma": Norma = v; return null; case "Classe": Classe = v; return null;
                case "Montagem": Montagem = v; return null; case "Material": Material = v; return null;
            }
            if (!double.TryParse(v.Replace(',', '.'), NumberStyles.Float, CI, out double d) || d < 0 || (d == 0 && k != "Folga" && k != "Borda" && k != "RoscaExtra" && k != "LarguraMin"))
                return k + ": \"" + v + "\" não é um número válido";
            GetType().GetField(k).SetValue(this, d);
            return null;
        }
        public string Confere()
        {
            if (Pequena >= Grande) return "A placa pequena (" + Pequena + ") tem de ser mais estreita que a grande (" + Grande + ").";
            if (PassoFuro + 2 * MargemFuro > Grande) return "Furos a " + PassoFuro + " com margem " + MargemFuro + " não cabem na placa de " + Grande + ".";
            if (Material.Length == 0) return "Informe o material.";
            return null;
        }
        public string Texto() => string.Join("\n", Campos.Select(k => k + "=" + Le(k)));
        public static ConfigRev DeTexto(string t)
        {
            var c = new ConfigRev();
            foreach (var l in (t ?? "").Split('\n'))
            {
                int i = l.IndexOf('='); if (i <= 0) continue;
                string k = l.Substring(0, i).Trim(); if (Campos.Contains(k)) c.Grava(k, l.Substring(i + 1).Trim());   // valor ruim = fica o padrão
            }
            return c;
        }
    }

    public static class Revestimento
    {
        const double EPS = 1e-6;

        public static double Area(IList<P2> p)
        {
            double a = 0; for (int i = 0; i < p.Count; i++) { var q = p[(i + 1) % p.Count]; a += p[i].U * q.V - q.U * p[i].V; }
            return a / 2;
        }

        internal static List<P2> Limpa(IEnumerable<P2> pts)
        {
            var r = new List<P2>();
            foreach (var p in pts) if (r.Count == 0 || Math.Abs(r[r.Count - 1].U - p.U) > 1e-4 || Math.Abs(r[r.Count - 1].V - p.V) > 1e-4) r.Add(p);
            if (r.Count > 1 && Math.Abs(r[0].U - r[r.Count - 1].U) < 1e-4 && Math.Abs(r[0].V - r[r.Count - 1].V) < 1e-4) r.RemoveAt(r.Count - 1);
            // tira vértices colineares
            for (int i = 0; r.Count > 3 && i < r.Count;)
            {
                var a = r[(i + r.Count - 1) % r.Count]; var b = r[i]; var c = r[(i + 1) % r.Count];
                double cr = (b.U - a.U) * (c.V - b.V) - (b.V - a.V) * (c.U - b.U);
                double la = Math.Sqrt((b.U - a.U) * (b.U - a.U) + (b.V - a.V) * (b.V - a.V)) * Math.Sqrt((c.U - b.U) * (c.U - b.U) + (c.V - b.V) * (c.V - b.V));
                if (Math.Abs(cr) <= 1e-9 * Math.Max(1, la)) r.RemoveAt(i); else i++;
            }
            return r;
        }

        /// <summary>Contorno no sentido anti-horário, recuado d para dentro em todas as bordas.
        /// shortcut: recuo por deslocamento de retas; borda maior que uma aresta curta pode inverter o canto. Bordas usadas: 0..25 mm.</summary>
        public static List<P2> Recua(IList<P2> contorno, double d)
        {
            var p = Limpa(contorno);
            if (p.Count < 3) return p;
            if (Area(p) < 0) p.Reverse();
            if (d <= 0) return p;
            int n = p.Count; var r = new List<P2>();
            for (int i = 0; i < n; i++)
            {
                var a = p[(i + n - 1) % n]; var b = p[i]; var c = p[(i + 1) % n];
                var n1 = Normal(a, b); var n2 = Normal(b, c);
                var a1 = new P2(a.U + n1.U * d, a.V + n1.V * d); var b1 = new P2(b.U + n1.U * d, b.V + n1.V * d);
                var b2 = new P2(b.U + n2.U * d, b.V + n2.V * d); var c2 = new P2(c.U + n2.U * d, c.V + n2.V * d);
                r.Add(Cruza(a1, b1, b2, c2) ?? b1);
            }
            return r;
        }
        static P2 Normal(P2 a, P2 b) { double du = b.U - a.U, dv = b.V - a.V, l = Math.Sqrt(du * du + dv * dv); return new P2(-dv / l, du / l); }   // à esquerda = para dentro (anti-horário)
        static P2? Cruza(P2 a, P2 b, P2 c, P2 d)
        {
            double r1u = b.U - a.U, r1v = b.V - a.V, r2u = d.U - c.U, r2v = d.V - c.V;
            double den = r1u * r2v - r1v * r2u; if (Math.Abs(den) < 1e-12) return null;
            double t = ((c.U - a.U) * r2v - (c.V - a.V) * r2u) / den;
            return new P2(a.U + t * r1u, a.V + t * r1v);
        }

        /// <summary>Sutherland-Hodgman: o contorno (pode ser côncavo) recortado pelo retângulo do módulo (convexo).</summary>
        public static List<P2> Recorta(IList<P2> poli, double u0, double v0, double u1, double v1)
        {
            IEnumerable<P2> r = poli;
            r = Corta(r.ToList(), p => p.U - u0, (a, b) => Em(a, b, (u0 - a.U) / (b.U - a.U)));
            r = Corta(r.ToList(), p => u1 - p.U, (a, b) => Em(a, b, (u1 - a.U) / (b.U - a.U)));
            r = Corta(r.ToList(), p => p.V - v0, (a, b) => Em(a, b, (v0 - a.V) / (b.V - a.V)));
            r = Corta(r.ToList(), p => v1 - p.V, (a, b) => Em(a, b, (v1 - a.V) / (b.V - a.V)));
            var l = Limpa(r);
            return l.Count < 3 ? new List<P2>() : l;
        }
        internal static P2 Em(P2 a, P2 b, double t) => new P2(a.U + (b.U - a.U) * t, a.V + (b.V - a.V) * t);
        internal static List<P2> Corta(List<P2> s, Func<P2, double> lado, Func<P2, P2, P2> cruza)
        {
            var o = new List<P2>(); if (s.Count == 0) return o;
            var prev = s[s.Count - 1];
            foreach (var cur in s)
            {
                bool ci = lado(cur) >= -EPS, pi = lado(prev) >= -EPS;
                if (ci) { if (!pi) o.Add(cruza(prev, cur)); o.Add(cur); }
                else if (pi) o.Add(cruza(prev, cur));
                prev = cur;
            }
            return o;
        }

        public static bool Dentro(IList<P2> p, P2 q)
        {
            bool d = false;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
                if ((p[i].V > q.V) != (p[j].V > q.V) && q.U < (p[j].U - p[i].U) * (q.V - p[i].V) / (p[j].V - p[i].V) + p[i].U) d = !d;
            return d;
        }
        public static double DistBorda(IList<P2> p, P2 q)
        {
            double m = double.MaxValue;
            for (int i = 0; i < p.Count; i++)
            {
                var a = p[i]; var b = p[(i + 1) % p.Count]; double du = b.U - a.U, dv = b.V - a.V, l2 = du * du + dv * dv;
                double t = l2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, ((q.U - a.U) * du + (q.V - a.V) * dv) / l2));
                double eu = a.U + t * du - q.U, ev = a.V + t * dv - q.V; m = Math.Min(m, Math.Sqrt(eu * eu + ev * ev));
            }
            return m;
        }
        static P2 Centroide(IList<P2> p)
        {
            double a = Area(p), cu = 0, cv = 0;
            for (int i = 0; i < p.Count; i++) { var q = p[(i + 1) % p.Count]; double k = p[i].U * q.V - q.U * p[i].V; cu += (p[i].U + q.U) * k; cv += (p[i].V + q.V) * k; }
            return Math.Abs(a) < 1e-9 ? p[0] : new P2(cu / (6 * a), cv / (6 * a));
        }

        /// <summary>Distribui as placas no contorno (mm, plano da face). Fileiras de baixo para cima a partir da borda de baixo; as
        /// pares começam com a grande no canto, as ímpares com a pequena em pé, Pequena x Grande (desencontro de meia placa; dono
        /// 11/12/2026: a placa pequena original PRJ0001 é 195x395 com 2 furos, não duas 195x195 empilhadas). Placas que
        /// sobram com menos de AreaMin são descartadas (contadas em descartadas).</summary>
        public static List<PecaRev> Distribui(IList<P2> contorno, ConfigRev c, out int descartadas)
        {
            descartadas = 0;
            var poli = Recua(contorno, c.Borda);
            var r = new List<PecaRev>();
            if (poli.Count < 3) return r;
            // dono 11/12/2026: a malha "anda para o lado" para fechar a borda; testa deslocamentos de 5 em 5 mm até uma placa e fica com o
            // que cobre mais (o início na borda só muda se ganhar mais de 0,5% da área)
            double area = Math.Abs(Area(poli)), passo = c.Grande + c.Folga;
            int melhorD = 0; double melhorA = -1; List<PecaRev> melhor = null;
            for (int d = 0; d < passo; d += 5)
            {
                int des = 0; var t = Malha(poli, c, d, ref des); double a = t.Sum(p => p.Area);
                if (melhor == null || a > melhorA + (melhorD == 0 ? 0.005 * area : 1e-6)) { melhor = t; melhorA = a; melhorD = d; descartadas = des; }
            }
            return melhor;
        }

        static List<PecaRev> Malha(List<P2> poli, ConfigRev c, double desloc, ref int descartadas)
        {
            var r = new List<PecaRev>();
            double umin = poli.Min(p => p.U) - desloc, umax = poli.Max(p => p.U), vmin = poli.Min(p => p.V), vmax = poli.Max(p => p.V);
            double passo = c.Grande + c.Folga, meio = c.Pequena + c.Folga;
            for (int k = 0; vmin + k * passo < vmax - EPS; k++)
            {
                double v0 = vmin + k * passo, u = umin;
                if (k % 2 == 1)
                {
                    Poe(r, poli, c, false, u, v0, k, ref descartadas);
                    u += meio;
                }
                for (; u < umax - EPS; u += passo) Poe(r, poli, c, true, u, v0, k, ref descartadas);
            }
            return r;
        }

        static void Poe(List<PecaRev> r, List<P2> poli, ConfigRev c, bool grande, double u0, double v0, int k, ref int descartadas)
        {
            double w = grande ? c.Grande : c.Pequena, hg = c.Grande;   // pequena = Pequena x Grande, em pé
            var pc = Recorta(poli, u0, v0, u0 + w, v0 + hg);
            if (pc.Count < 3) return;
            double a = Math.Abs(Area(pc));
            if (a < c.AreaMin) { descartadas++; return; }
            bool inteira = a > w * hg - Math.Max(w, hg);   // perdeu menos de 1 mm de largura no contorno (coordenadas do Revit têm ruído de 0,0x mm)
            if (!inteira && c.LarguraMin > 0 && Largura(pc) < c.LarguraMin - EPS) { descartadas++; return; }
            var peca = new PecaRev { Grande = grande, U0 = u0, V0 = v0, Fileira = k, Contorno = pc, Area = a, Inteira = inteira };
            double cu = u0 + w / 2, cv = v0 + hg / 2, h = c.PassoFuro / 2;
            var cand = grande ? new[] { new P2(cu - h, cv - h), new P2(cu + h, cv - h), new P2(cu - h, cv + h), new P2(cu + h, cv + h) } : new[] { new P2(cu, cv - h), new P2(cu, cv + h) };
            foreach (var f in cand) if (Dentro(pc, f) && DistBorda(pc, f) >= c.MargemFuro - EPS) peca.Furos.Add(f);
            // dono 11/12/2026: o furo é sempre na mesma distância das bordas da placa; recorte sem furo na posição padrão não existe
            if (peca.Furos.Count == 0) { descartadas++; return; }
            r.Add(peca);
        }

        /// <summary>Menor largura do polígono (menor distância entre duas retas paralelas que o envolvem, testando a direção de cada aresta).</summary>
        public static double Largura(IList<P2> pc)
        {
            double melhor = double.MaxValue;
            for (int i = 0; i < pc.Count; i++)
            {
                P2 a = pc[i], b = pc[(i + 1) % pc.Count]; double du = b.U - a.U, dv = b.V - a.V, l = Math.Sqrt(du * du + dv * dv);
                if (l < 0.5) continue;
                double nu = -dv / l, nv = du / l, lo = double.MaxValue, hi = double.MinValue;
                foreach (var p in pc) { double d = (p.U - a.U) * nu + (p.V - a.V) * nv; lo = Math.Min(lo, d); hi = Math.Max(hi, d); }
                melhor = Math.Min(melhor, hi - lo);
            }
            return melhor;
        }

        /// <summary>Marca de cada peça: RV-395/RV-195 inteiras; recortes RV-R01, RV-R02... (RV-SP01... sem parafuso), a MESMA marca para
        /// recortes iguais (mesmo contorno e furos, girado, com tolerância de 1,5 mm e 1°; espelhado conta como outra peça por causa do
        /// escareado), na ordem de aparição.</summary>
        public static List<string> Marcas(List<PecaRev> pecas, ConfigRev c)
        {
            var r = new List<string>(); var grupos = new List<(PecaRev p, string m)>(); int nR = 0, nS = 0;
            foreach (var p in pecas)
            {
                if (p.Inteira) { r.Add("RV-" + (p.Grande ? c.Grande : c.Pequena).ToString("0", CultureInfo.InvariantCulture)); continue; }
                string m = grupos.Where(g => Iguais(g.p, p)).Select(g => g.m).FirstOrDefault();
                if (m == null) { m = p.Furos.Count == 0 ? "RV-SP" + (++nS).ToString("00") : "RV-R" + (++nR).ToString("00"); grupos.Add((p, m)); }
                r.Add(m);
            }
            return r;
        }

        /// <summary>Contorno sem vértices repetidos nem colineares, anti-horário.</summary>
        internal static List<P2> Limpo(IList<P2> c)
        {
            var v = new List<P2>();
            foreach (var q in c) if (v.Count == 0 || Dist(v[v.Count - 1], q) > 0.5) v.Add(q);
            if (v.Count > 1 && Dist(v[0], v[v.Count - 1]) <= 0.5) v.RemoveAt(v.Count - 1);
            for (int i = 0; i < v.Count && v.Count > 3;)
            { P2 a = v[(i + v.Count - 1) % v.Count], b = v[i], d = v[(i + 1) % v.Count]; if (Math.Abs((b.U - a.U) * (d.V - b.V) - (b.V - a.V) * (d.U - b.U)) < 0.5 * Dist(a, d)) v.RemoveAt(i); else i++; }
            if (Area(v) < 0) v.Reverse();
            return v;
        }

        /// <summary>Mesma peça girada (não espelhada): arestas ±1,5 mm, ângulos ±1°, furos ±2 mm no sistema do vértice inicial.</summary>
        public static bool Iguais(PecaRev a, PecaRev b)
        {
            var va = Limpo(a.Contorno); var vb = Limpo(b.Contorno); int n = va.Count;
            if (n != vb.Count || a.Furos.Count != b.Furos.Count || Math.Abs(a.Area - b.Area) > 2 * (Perim(va) + 1)) return false;
            double Ang(List<P2> v, int i) { P2 p0 = v[i % n], p1 = v[(i + 1) % n], p2 = v[(i + 2) % n]; return Math.Atan2((p1.U - p0.U) * (p2.V - p1.V) - (p1.V - p0.V) * (p2.U - p1.U), (p1.U - p0.U) * (p2.U - p1.U) + (p1.V - p0.V) * (p2.V - p1.V)) * 180 / Math.PI; }
            List<P2> Locais(List<P2> v, int s, List<P2> furos) { P2 o = v[s], x1 = v[(s + 1) % n]; double l = Dist(o, x1), ux = (x1.U - o.U) / l, uy = (x1.V - o.V) / l; return furos.Select(f => new P2((f.U - o.U) * ux + (f.V - o.V) * uy, -(f.U - o.U) * uy + (f.V - o.V) * ux)).ToList(); }
            var fa = Locais(va, 0, a.Furos);
            for (int s = 0; s < n; s++)
            {
                bool ok = true;
                for (int i = 0; i < n && ok; i++)
                    ok = Math.Abs(Dist(va[i], va[(i + 1) % n]) - Dist(vb[(s + i) % n], vb[(s + i + 1) % n])) <= 1.5 && Math.Abs(Ang(va, i) - Ang(vb, s + i)) <= 1;
                if (!ok) continue;
                var fb = Locais(vb, s, b.Furos);
                if (fa.All(f => fb.Any(g => Dist(f, g) <= 2))) return true;
            }
            return false;
        }
        static double Perim(List<P2> v) { double s = 0; for (int i = 0; i < v.Count; i++) s += Dist(v[i], v[(i + 1) % v.Count]); return s; }
        static double Dist(P2 a, P2 b) => Math.Sqrt((a.U - b.U) * (a.U - b.U) + (a.V - b.V) * (a.V - b.V));

        /// <summary>Resumo do relatório do comando.</summary>
        public static string Resumo(List<PecaRev> pecas, int descartadas, ConfigRev c)
        {
            int g = pecas.Count(p => p.Grande && p.Inteira), pq = pecas.Count(p => !p.Grande && p.Inteira), rec = pecas.Count(p => !p.Inteira);
            int fu = pecas.Sum(p => p.Furos.Count), sem = pecas.Count(p => p.Furos.Count == 0);
            double kg = pecas.Sum(p => p.Area) * c.Espessura * 7.85e-6;
            var sb = new StringBuilder();
            sb.Append(pecas.Count + " placa(s): " + g + " de " + c.Grande + "x" + c.Grande + ", " + pq + " de " + c.Pequena + "x" + c.Grande + ", " + rec + " recortada(s) no contorno; " + fu + " parafuso(s); ~" + kg.ToString("0") + " kg.");
            if (sem > 0) sb.Append(" ATENÇÃO: " + sem + " placa(s) recortada(s) pequena(s) demais para um furo com margem " + c.MargemFuro + " mm: ficaram SEM parafuso (marca RV-SP).");
            if (descartadas > 0) sb.Append(" " + descartadas + " sobra(s) menor(es) que " + c.AreaMin + " mm² ou mais estreita(s) que " + c.LarguraMin + " mm não viraram placa (a borda fica sem revestimento ali).");
            int formas = Marcas(pecas, c).Where(m => m.StartsWith("RV-R") || m.StartsWith("RV-SP")).Distinct().Count();
            if (rec > 0) sb.Append(" " + rec + " recorte(s) em " + formas + " forma(s): recortes iguais têm a mesma marca.");
            return sb.ToString();
        }
    }

    /// <summary>Uma forma da folha de corte: marca, quantidade e a peça (contorno e furos com o canto da envolvente em 0,0), em mm.</summary>
    public sealed class FormaRev
    {
        public string Marca; public int Qtd; public double W, H, Kg;
        public List<P2> Contorno, Furos;
    }

    /// <summary>Números das folhas do revestimento (botão "Folhas do revestimento", 11/12/2026).</summary>
    public static class RevFolhas
    {
        public static readonly int[] Escalas = { 5, 10, 15, 20, 25, 30, 40, 50, 75, 100 };

        /// <summary>Menor escala (1:n), entre 1:min e 1:max, em que w x h mm cabem em wPapel x hPapel mm; não cabendo, 1:max
        /// (sem limites: 0 = não cabe nem a 1:100).</summary>
        public static int Escala(double w, double h, double wPapel, double hPapel, int min = 1, int max = 0)
        {
            int e = Escalas.Where(x => x >= min && (max == 0 || x <= max)).FirstOrDefault(x => w / x <= wPapel && h / x <= hPapel);
            return e != 0 || max == 0 ? e : max;
        }

        /// <summary>Formas distintas (uma por marca), inteiras primeiro, depois RV-R01, RV-R02...</summary>
        public static List<FormaRev> Formas(List<PecaRev> pecas, List<string> marcas, ConfigRev c)
        {
            return pecas.Select((p, i) => (p, m: marcas[i])).GroupBy(x => x.m)
                .OrderBy(g => g.First().p.Inteira ? 0 : 1).ThenBy(g => g.First().p.Inteira && !g.First().p.Grande ? 1 : 0).ThenBy(g => g.Key, StringComparer.Ordinal)
                .Select(g =>
                {
                    var p = g.First().p; var v = Revestimento.Limpo(p.Contorno);
                    double u0 = v.Min(q => q.U), v0 = v.Min(q => q.V);
                    return new FormaRev
                    {
                        Marca = g.Key, Qtd = g.Count(), W = v.Max(q => q.U) - u0, H = v.Max(q => q.V) - v0, Kg = p.Area * c.Espessura * 7.85e-6,
                        Contorno = v.Select(q => new P2(q.U - u0, q.V - v0)).ToList(), Furos = p.Furos.Select(q => new P2(q.U - u0, q.V - v0)).ToList()
                    };
                }).ToList();
        }

        /// <summary>Distribui vistas (largura x altura, mm de papel) em fileiras dentro de larg x alt, com folgas gx/gy, quantas folhas
        /// precisar (dono 11/12/2026: aproveitar ao máximo a folha). Saída: folha e canto de cima à esquerda (x para a direita, y para
        /// baixo a partir do topo). Vista maior que a área fica sozinha na fileira/folha.</summary>
        public static List<(int Folha, double X, double Y)> Empacota(IList<(double W, double H)> itens, double larg, double alt, double gx, double gy)
        {
            // da mais alta para a mais baixa (fileiras mais cheias; ensaio 23: CH-01 e CH-03 juntas, CH-02 embaixo); devolve na ordem de entrada
            var r = new (int, double, double)[itens.Count]; int f = 0; double x = 0, y = 0, hl = 0;
            foreach (int i in Enumerable.Range(0, itens.Count).OrderByDescending(k => itens[k].H))
            {
                var it = itens[i];
                if (x > 0 && x + it.W > larg) { x = 0; y += hl + gy; hl = 0; }
                if (y > 0 && y + it.H > alt) { f++; x = 0; y = 0; hl = 0; }
                r[i] = (f, x, y); x += it.W + gx; hl = Math.Max(hl, it.H);
            }
            return r.ToList();
        }

        /// <summary>Escala comum de várias vistas (mm reais w x h + folga de cotas/título em mm de papel): entre as que cabem, a que gasta
        /// menos folhas; no empate, a maior (dono 11/12/2026: "dá para colocar 1:20, depende do desenho").</summary>
        public static int EscalaConjunto(IList<(double W, double H)> dims, double padW, double padH, double larg, double alt, int min, int max)
        {
            int menor = dims.Count == 0 ? min : dims.Max(d => Escala(d.W + 2 * padW * min, d.H + 2 * padH * min, larg, alt, min, max));
            return Escalas.Where(s => s >= Math.Max(min, menor) && s <= max)
                .Select(s => (s, n: Empacota(dims.Select(d => (d.W / s + padW, d.H / s + padH)).ToList(), larg, alt, 30, 25).Select(p => p.Folha).DefaultIfEmpty(0).Max()))
                .OrderBy(t => t.n).ThenBy(t => t.s).Select(t => t.s).DefaultIfEmpty(max).First();
        }
        /// <summary>Escala da folha de corte: a menor em que n células cw x ch mm (desenho + cotas) cabem em wPapel x hPapel; colunas na saída.</summary>
        public static int Grade(int n, double cw, double ch, double wPapel, double hPapel, out int colunas)
        {
            foreach (var e in Escalas)
            {
                colunas = (int)Math.Floor(wPapel * e / cw); int linhas = (int)Math.Floor(hPapel * e / ch);
                if (colunas > 0 && colunas * linhas >= n) return e;
            }
            colunas = 0; return 0;
        }
    }
    /// <summary>Face revestida no espaço (mm): origem, eixos u e v do plano, normal para o lado do revestimento, contorno em (u, v) e
    /// uma chave que a identifica (a etiqueta PAGREV), usada só para desempatar.</summary>
    public sealed class FaceRev
    {
        public double[] O, U, V, N; public List<P2> Contorno; public string Chave = "";
        public double[] Mundo(P2 q, double d) => new[] { O[0] + U[0] * q.U + V[0] * q.V + N[0] * d, O[1] + U[1] * q.U + V[1] * q.V + N[1] * d, O[2] + U[2] * q.U + V[2] * q.V + N[2] * d };
        public P2 Plano(double[] p) { double x = p[0] - O[0], y = p[1] - O[1], z = p[2] - O[2]; return new P2(x * U[0] + y * U[1] + z * U[2], x * V[0] + y * V[1] + z * V[2]); }
    }

    /// <summary>Encontro de revestimentos de duas faces (dono 11/12/2026): as placas não se sobrepõem, ficam a Folga da placa da outra
    /// face, e só UMA das duas é recortada. A principal é a que, recortada, perderia revestimento onde a outra nem chega (o "dente sem
    /// precisão": parede inclinada mais alta que a chapa da ponta); empate = a que perde menos área; empate de novo = a chave maior é cortada.</summary>
    public static class Encontro
    {
        public enum Corte { Nenhum, Esta, Outra }
        static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        // em A, a placa fica onde c0 + cu*u + cv*v >= 0: distância até a face de B (pior profundidade da placa de A) >= Espessura + Folga;
        // o recuo da Borda (todas as bordas, depois) já afasta Borda*s, então o corte desconta isso
        static (double c0, double cu, double cv, double s) Lim(FaceRev a, FaceRev b, ConfigRev c)
        {
            double cu = Dot(a.U, b.N), cv = Dot(a.V, b.N), nn = Dot(a.N, b.N), s = Math.Sqrt(cu * cu + cv * cv);
            double d0 = Dot(new[] { a.O[0] - b.O[0], a.O[1] - b.O[1], a.O[2] - b.O[2] }, b.N) + (nn < 0 ? nn * c.Espessura : 0);
            return (d0 - c.Espessura - c.Folga + c.Borda * s, cu, cv, s);
        }
        /// <summary>Contorno de A recortado pela placa de B (manter = false: a faixa tirada).</summary>
        public static List<P2> Corta(List<P2> contorno, FaceRev a, FaceRev b, ConfigRev c, bool manter = true)
        {
            var (c0, cu, cv, s) = Lim(a, b, c);
            if (s < 1e-6) return manter ? contorno.ToList() : new List<P2>();   // faces paralelas: o plano de B não corta A
            double F(P2 q) => c0 + cu * q.U + cv * q.V; double sg = manter ? 1 : -1;
            var r = Revestimento.Limpa(Revestimento.Corta(contorno.ToList(), q => sg * F(q), (p, q) => Revestimento.Em(p, q, F(p) / (F(p) - F(q)))));
            return r.Count < 3 ? new List<P2>() : r;
        }
        /// <summary>Recortar A por B: área tirada e a parte dela onde B nem chega (mm²); (0, 0) = A não encosta na placa de B.</summary>
        public static (double Tirada, double Perdida) Custo(FaceRev a, FaceRev b, ConfigRev c)
        {
            var r = Corta(a.Contorno, a, b, c, false); double ar = r.Count < 3 ? 0 : Math.Abs(Revestimento.Area(r));
            if (ar < 1) return (0, 0);
            double per = 0; for (int i = 0; i < r.Count; i++) { var p = r[i]; var q = r[(i + 1) % r.Count]; per += Math.Sqrt((q.U - p.U) * (q.U - p.U) + (q.V - p.V) * (q.V - p.V)); }
            double u0 = r.Min(q => q.U), u1 = r.Max(q => q.U), v0 = r.Min(q => q.V), v1 = r.Max(q => q.V);
            double passo = Math.Max(Math.Max(1, Math.Min(10, ar / per)), Math.Sqrt((u1 - u0) * (v1 - v0) / 40000));   // faixa fina: alguns pontos na largura
            int precisa = 0, sobra = 0; double lim = c.Espessura + c.Folga;
            for (double u = u0 + passo / 2; u < u1; u += passo)
                for (double v = v0 + passo / 2; v < v1; v += passo)
                {
                    var q = new P2(u, v); if (!Revestimento.Dentro(r, q)) continue;
                    var qb = b.Plano(a.Mundo(q, c.Espessura / 2));
                    if (Revestimento.Dentro(b.Contorno, qb) || Revestimento.DistBorda(b.Contorno, qb) <= lim) precisa++; else sobra++;
                }
            return precisa == 0 ? (0, 0) : (ar, ar * sobra / (precisa + sobra));
        }
        /// <summary>Qual das duas é recortada no encontro (Esta = A, Outra = B); simétrica: Decide(b, a) dá o contrário.</summary>
        public static Corte Decide(FaceRev a, FaceRev b, ConfigRev c)
        {
            var ca = Custo(a, b, c); var cb = Custo(b, a, c);
            if (ca.Tirada == 0 && cb.Tirada == 0) return Corte.Nenhum;
            if (ca.Tirada == 0) return Corte.Outra; if (cb.Tirada == 0) return Corte.Esta;
            double tol = Math.Max(2000, 0.02 * Math.Min(ca.Tirada, cb.Tirada));
            if (Math.Abs(ca.Perdida - cb.Perdida) > tol) return ca.Perdida < cb.Perdida ? Corte.Esta : Corte.Outra;
            if (Math.Abs(ca.Tirada - cb.Tirada) > tol) return ca.Tirada < cb.Tirada ? Corte.Esta : Corte.Outra;
            return string.CompareOrdinal(a.Chave, b.Chave) > 0 ? Corte.Esta : Corte.Outra;
        }
        /// <summary>Contorno de A depois dos encontros com as outras faces revestidas; as que A obriga a recortar vão para cortarOutras.</summary>
        public static List<P2> Efetivo(FaceRev a, IEnumerable<FaceRev> outras, ConfigRev c, List<FaceRev> cortarOutras = null)
        {
            var r = a.Contorno.ToList();
            foreach (var b in outras.Where(x => x.Chave != a.Chave).OrderBy(x => x.Chave, StringComparer.Ordinal))
            {
                var d = Decide(a, b, c);
                if (d == Corte.Esta) r = Corta(r, a, b, c); else if (d == Corte.Outra) cortarOutras?.Add(b);
            }
            return r;
        }
    }
}
