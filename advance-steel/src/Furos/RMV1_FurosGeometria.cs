// =====================================================================================
// RMV1_FurosGeometria.cs - AS RM 1.1 "Furos em série": geometria PURA (sem Advance Steel, testável sem host).
//
// Chapa reta : N furos numa linha. Comprimento total L = distância entre o 1º e o último CENTRO; passo = L/(N-1)
//              (ou o inverso: passo informado -> L = passo x (N-1)). N = 1: um furo; L e passo não se aplicam.
// Virola     : chapa dobrada de faces planas (como o AS e o PAG_Chapas "anel" modelam a virola calandrada).
//              Volta completa: passo = perímetro/N (360/N graus), N furos SEM repetir o furo na emenda.
//              Arco escolhido: extremos incluídos, N-1 intervalos.
//              Posições no DESENVOLVIMENTO (blank plano): passo igual na chapa plana = ângulo igual na virola calandrada.
//              Cada furo é recortado por face (dobra) no desenvolvimento e levado ao plano daquela dobra: a parte de uma
//              face só existe se o furo realmente cai nela -> a parede oposta nunca é cortada.
// Não é cálculo estrutural/certificação: folga de borda e ponte mínima são limites GEOMÉTRICOS escolhidos pelo usuário.
// 28/10/2026: passo, posições e a regra de aceite (ponte e folga >= espessura, salvo o mínimo escolhido na janela) vêm de
// Plugins/Comum (PAGold.Comum.SerieFuros/RegraFuros), partilhados com o Revit; mesmas contas e mensagens de antes.
// 28/10/2026 (decisão do usuário): "O comando de furos do AS passa a medir na linha média, como o Revit e a revalidação: é o
// comprimento da chapa plana que vai para o corte." Folga, ponte e o N máximo que sai delas são medidos com o furo EXATO
// (PAGold.Comum.Furo2D/RegraFuros.Ponte; antes o polígono do contorno) e, na virola, no desenvolvimento da FIBRA MÉDIA (antes o da
// superfície de definição da chapa, a de dentro na virola do gerador). As posições (passo, ângulos, recortes por dobra) não mudam.
// 28/10/2026 (decisão do usuário): "A regra mais exigente nos dois, como no marinheiro. O limite de quantidade continua de cada
// plugin (Revit 720, AS 2000)." Na virola o AS também recusa o furo maior que o raio médio, a virola pequena demais e a volta com 1
// furo (PAGold.Comum.RegraFuros, as mesmas contas e mensagens do Revit); o limite de 2000 furos não muda.
// =====================================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using PAGold.Comum;

namespace RMV1.Furos
{
    public readonly struct P2
    {
        public readonly double X, Y;
        public P2(double x, double y) { X = x; Y = y; }
        public static P2 operator +(P2 a, P2 b) => new P2(a.X + b.X, a.Y + b.Y);
        public static P2 operator -(P2 a, P2 b) => new P2(a.X - b.X, a.Y - b.Y);
        public static P2 operator *(P2 a, double k) => new P2(a.X * k, a.Y * k);
        public double Dot(P2 b) => X * b.X + Y * b.Y;
        public double Cross(P2 b) => X * b.Y - Y * b.X;
        public double Len => Math.Sqrt(X * X + Y * Y);
        public P2 Unit => Len > 1e-12 ? this * (1 / Len) : this;
        public P2 Perp => new P2(-Y, X);
        public static P2 Dir(double rad) => new P2(Math.Cos(rad), Math.Sin(rad));
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "({0:0.###}; {1:0.###})", X, Y);
    }

    public readonly struct W3
    {
        public readonly double X, Y, Z;
        public W3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static W3 operator +(W3 a, W3 b) => new W3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static W3 operator -(W3 a, W3 b) => new W3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static W3 operator *(W3 a, double k) => new W3(a.X * k, a.Y * k, a.Z * k);
        public static W3 operator -(W3 a) => new W3(-a.X, -a.Y, -a.Z);
        public double Dot(W3 b) => X * b.X + Y * b.Y + Z * b.Z;
        public W3 Cross(W3 b) => new W3(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public double Len => Math.Sqrt(Dot(this));
        public W3 Unit => Len > 1e-12 ? this * (1 / Len) : this;
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "({0:0.###}; {1:0.###}; {2:0.###})", X, Y, Z);
    }

    public enum Alvo { ChapaReta, Virola }
    public enum Forma { Redondo, Oblongo }
    /// <summary>AoLongoDaLinha: na reta = direção da linha; na virola = circunferencial. Transversal: 90° (na virola = axial).</summary>
    public enum OrientacaoOblongo { AoLongoDaLinha, Transversal, Angulo }
    /// <summary>ComprimentoTotal: informa L (1º ao último centro) e calcula o passo. Passo: informa o passo e calcula L.</summary>
    public enum Distribuicao { ComprimentoTotal, Passo }
    public enum ModoVirola { VoltaCompleta, Arco }
    public enum ReferenciaVirola { Emenda, EixoXGlobal }
    public enum DirecaoReta { LadoMaior, LadoMenor, Angulo, Pontos }

    /// <summary>Tudo o que o usuário escolhe na janela (mm e graus).</summary>
    public sealed class Pedido
    {
        public Alvo Alvo = Alvo.ChapaReta;
        public Forma Forma = Forma.Redondo;
        /// <summary>Redondo: diâmetro. Oblongo: largura (= diâmetro dos arcos das pontas).</summary>
        public double Diametro = 18;
        /// <summary>Oblongo: comprimento total PONTA A PONTA (maior que a largura).</summary>
        public double ComprimentoOblongo = 40;
        public OrientacaoOblongo Orientacao = OrientacaoOblongo.AoLongoDaLinha;
        public double AnguloOblongo;
        public int Quantidade = 2;
        public Distribuicao Distribuicao = Distribuicao.ComprimentoTotal;
        public double ComprimentoTotal = 100;
        public double Passo = 50;
        // chapa reta
        public DirecaoReta Direcao = DirecaoReta.LadoMaior;
        public double AnguloLinha;
        public bool CentralizarComprimento = true;
        public double MargemInicial = 50;
        public bool CentralizarLargura = true;
        public double DistanciaAresta = 50;
        public P2 PontoInicial, PontoDirecao;
        // virola
        public ModoVirola ModoVirola = ModoVirola.VoltaCompleta;
        public ReferenciaVirola Referencia = ReferenciaVirola.Emenda;
        public double AnguloInicial;
        public bool SentidoInverso;
        public bool ArcoPorComprimento;
        public double ArcoGraus = 90;
        public double ArcoComprimento = 500;
        public bool CentralizarAltura = true;
        public double Altura = 100;
        // limites geométricos (negativo = usar a espessura da chapa)
        public double FolgaBorda = -1;
        public double PonteMinima = -1;
        public Pedido Copia() => (Pedido)MemberwiseClone();
    }

    /// <summary>Chapa plana lida do AS: contorno externo no sistema de definição da chapa (2D).</summary>
    public sealed class ChapaRetaInfo
    {
        public string Handle = ""; public double Espessura; public List<P2> Contorno = new List<P2>();
    }
    /// <summary>Uma dobra (face plana) da chapa dobrada, como o AS informa: sistema de definição e contorno 3D.</summary>
    public sealed class FaceInfo
    {
        public string Id = ""; public W3 Origem, Ux, Uy, Normal; public List<W3> Contorno = new List<W3>();
        /// <summary>28/10/2026: posição da fibra média (meio da espessura) em relação ao plano de definição da dobra, em mm, ao longo
        /// de Normal. Lida no AS pelas faces da dobra (UpperPlane/LowerPlane). NaN = não lida: a virola é medida na superfície de
        /// definição, como antes, com aviso.</summary>
        public double FibraMedia = double.NaN;
    }
    public sealed class VirolaInfo
    {
        public string Handle = ""; public double Espessura; public List<FaceInfo> Faces = new List<FaceInfo>();
        /// <summary>Pares de faces ligadas por relação de dobra (PlateFoldRelation Driver/Driven). Define a emenda quando não há folga visível.</summary>
        public List<(string a, string b)> Vizinhos = new List<(string a, string b)>();
        public double RaioDobraMax;
    }

    /// <summary>Recorte de um furo numa face: pontos 2D no sistema de definição da face (dobra ou chapa).</summary>
    public sealed class Recorte
    {
        public int Face = -1; public string FaceId = ""; public List<P2> Pontos2D = new List<P2>();
        public List<P2> Desenvolvido = new List<P2>(); public List<W3> Pontos3D = new List<W3>(); public double Area;
        public bool Circulo; public P2 Centro2D; public double Raio;
        public List<double> Bulges = new List<double>(); // arco de cada vértice ao próximo: tan(ângulo/4)
    }
    public sealed class FuroPlanejado
    {
        public int Indice; public P2 Centro; public double AnguloGraus = double.NaN; public double DirecaoRad;
        public List<P2> Contorno = new List<P2>(); public List<Recorte> Recortes = new List<Recorte>();
        public double FolgaBorda = double.NaN; public double PonteProximo = double.NaN; public bool Valido = true; public string Problema = "";
    }
    public sealed class Plano
    {
        public Alvo Alvo; public List<FuroPlanejado> Furos = new List<FuroPlanejado>();
        public List<string> Erros = new List<string>(); public List<string> Avisos = new List<string>();
        public double Passo, Comprimento, PassoAngularGraus = double.NaN, CordaEntreCentros = double.NaN, ExtensaoFuro, FolgaUsada, PonteUsada;
        public double Perimetro, SFim; public bool Fechada;
        /// <summary>28/10/2026: virola medida na fibra média (folga, ponte, N máximo): Ø, passo e perímetro nela (NaN = não lida).</summary>
        public double DiametroFibraMedia = double.NaN, PassoFibraMedia = double.NaN, PerimetroFibraMedia = double.NaN;
        public List<P2> ContornoDesenho = new List<P2>();           // reta: contorno da chapa
        public List<List<P2>> Faces = new List<List<P2>>();         // virola: polígono de cada face no desenvolvimento
        public P2 LinhaInicio, LinhaFim;
        public bool Ok => Erros.Count == 0 && Furos.Count > 0 && Furos.All(f => f.Valido);
        public int TotalRecortes => Furos.Sum(f => f.Recortes.Count);
        public string Resumo()
        {
            var sb = new StringBuilder(); var ci = CultureInfo.GetCultureInfo("pt-BR");
            sb.AppendLine(Alvo == Alvo.Virola ? "Virola" : "Chapa reta");
            sb.AppendLine(string.Format(ci, "{0} furo(s) | passo {1:0.###} mm | comprimento 1º–último centro {2:0.###} mm", Furos.Count, Passo, Comprimento));
            if (!double.IsNaN(PassoAngularGraus)) sb.AppendLine(string.Format(ci, "passo angular {0:0.####}° | corda entre centros {1:0.###} mm", PassoAngularGraus, CordaEntreCentros));
            if (!double.IsNaN(DiametroFibraMedia)) sb.AppendLine(string.Format(ci, "folga e ponte medidas na fibra média: Ø {0:0.###} mm | passo {1:0.###} mm | perímetro {2:0.###} mm", DiametroFibraMedia, PassoFibraMedia, PerimetroFibraMedia));
            sb.AppendLine(string.Format(ci, "folga mínima de borda exigida {0:0.##} mm | ponte mínima exigida {1:0.##} mm | {2} recorte(s) a criar", FolgaUsada, PonteUsada, TotalRecortes));
            foreach (var e in Erros) sb.AppendLine("ERRO: " + e);
            foreach (var f in Furos.Where(f => !f.Valido)) sb.AppendLine("ERRO furo " + f.Indice + ": " + f.Problema);
            foreach (var a in Avisos) sb.AppendLine("AVISO: " + a);
            return sb.ToString();
        }
        public string Tabela()
        {
            var sb = new StringBuilder(); var ci = CultureInfo.GetCultureInfo("pt-BR");
            sb.AppendLine(Alvo == Alvo.Virola ? "furo | ângulo (°) | desenvolvido S (mm) | altura z (mm) | folga borda | ponte | recortes" : "furo | x (mm) | y (mm) | folga borda | ponte");
            foreach (var f in Furos)
                sb.AppendLine(Alvo == Alvo.Virola
                    ? string.Format(ci, "{0} | {1:0.###} | {2:0.###} | {3:0.###} | {4:0.##} | {5:0.##} | {6}", f.Indice, f.AnguloGraus, f.Centro.X, f.Centro.Y, f.FolgaBorda, f.PonteProximo, f.Recortes.Count)
                    : string.Format(ci, "{0} | {1:0.###} | {2:0.###} | {3:0.##} | {4:0.##}", f.Indice, f.Centro.X, f.Centro.Y, f.FolgaBorda, f.PonteProximo));
            return sb.ToString();
        }
    }

    /// <summary>Polígonos 2D (anti-horário = área positiva).</summary>
    public static class Poli
    {
        public static double Area(IReadOnlyList<P2> p) { double a = 0; for (int i = 0; i < p.Count; i++) a += p[i].Cross(p[(i + 1) % p.Count]); return a / 2; }
        public static List<P2> Ccw(List<P2> p) { var r = new List<P2>(p); if (Area(r) < 0) r.Reverse(); return r; }
        public static P2 Centroide(IReadOnlyList<P2> p) { double x = 0, y = 0; foreach (var q in p) { x += q.X; y += q.Y; } return new P2(x / p.Count, y / p.Count); }
        /// <summary>Recorte de Sutherland-Hodgman por semiplano: mantém n·p &gt;= c.</summary>
        public static List<P2> SemiPlano(List<P2> poli, P2 n, double c)
        {
            var r = new List<P2>();
            for (int k = 0; k < poli.Count; k++)
            {
                P2 p = poli[k], q = poli[(k + 1) % poli.Count]; double lp = n.Dot(p) - c, lq = n.Dot(q) - c;
                if (lp >= 0) r.Add(p);
                if ((lp >= 0) != (lq >= 0)) { double t = lp / (lp - lq); r.Add(p + (q - p) * t); }
            }
            return r;
        }
        public static List<P2> Faixa(List<P2> poli, double x0, double x1) => SemiPlano(SemiPlano(poli, new P2(1, 0), x0), new P2(-1, 0), -x1);
        public static double DistSeg(P2 p, P2 a, P2 b)
        {
            P2 ab = b - a; double l2 = ab.Dot(ab); double t = l2 < 1e-18 ? 0 : Math.Max(0, Math.Min(1, (p - a).Dot(ab) / l2));
            return (p - (a + ab * t)).Len;
        }
        public static bool Dentro(P2 p, IReadOnlyList<P2> poli)
        {
            bool d = false;
            for (int i = 0, j = poli.Count - 1; i < poli.Count; j = i++)
                if ((poli[i].Y > p.Y) != (poli[j].Y > p.Y) && p.X < (poli[j].X - poli[i].X) * (p.Y - poli[i].Y) / (poli[j].Y - poli[i].Y) + poli[i].X) d = !d;
            return d;
        }
        public static double DistBorda(P2 p, IReadOnlyList<P2> poli) { double m = double.MaxValue; for (int i = 0; i < poli.Count; i++) m = Math.Min(m, DistSeg(p, poli[i], poli[(i + 1) % poli.Count])); return m; }
        // Folga e Ponte por polígono saíram em 28/10/2026 (MODULOS.md, "Código sem uso"): ficaram sem chamador quando a folga e
        // a ponte passaram a ser medidas com o furo exato (Furo2D/RegraFuros.Ponte do Comum, FolgaContorno, FolgaVirola).
        /// <summary>Nº de segmentos por volta para flecha (corda x arco) menor que tol (mm).</summary>
        public static int Segmentos(double r, double tol = 0.02) { if (r <= tol) return 24; int n = (int)Math.Ceiling(2 * Math.PI / (2 * Math.Acos(1 - tol / r))); n = Math.Max(24, Math.Min(720, n)); return n + (n % 2); }
        public static List<P2> Circulo(P2 c, double r, double tol = 0.02) { int n = Segmentos(r, tol); return Enumerable.Range(0, n).Select(k => c + P2.Dir(2 * Math.PI * k / n) * r).ToList(); }
        /// <summary>Oblongo: comprimento total ponta a ponta L, largura W, eixo maior no ângulo ang (rad). Anti-horário.</summary>
        public static List<P2> Oblongo(P2 c, double L, double W, double ang, double tol = 0.02)
        {
            double r = W / 2, h = (L - W) / 2; P2 u = P2.Dir(ang), v = u.Perp; int n = Segmentos(r, tol) / 2; n += n % 2; var p = new List<P2>();   // n par: a ponta (ângulo 0) é vértice
            for (int k = 0; k <= n; k++) { double a = -Math.PI / 2 + Math.PI * k / n; p.Add(c + u * (h + r * Math.Cos(a)) + v * (r * Math.Sin(a))); }
            for (int k = 0; k <= n; k++) { double a = Math.PI / 2 + Math.PI * k / n; p.Add(c + u * (-h + r * Math.Cos(a)) + v * (r * Math.Sin(a))); }
            return p;
        }
    }

    /// <summary>Virola reconhecida: eixo, raio da superfície de definição, faces em cadeia e desenvolvimento.</summary>
    public sealed class ModeloVirola
    {
        public sealed class Face
        {
            public FaceInfo Src; public int Indice; public W3 N, T, Q; public double A0, A1, S0, S1, Z0, Z1;
            public List<P2> Desenv = new List<P2>(); public bool VizinhaAntes, VizinhaDepois;
        }
        public string Handle = ""; public double Espessura; public W3 Eixo, Centro, E1, E2; public double Raio, Residuo;
        public bool Fechada; public double Perimetro, SFim, AFim, RaioDesenvolvido, AnguloInicioCadeia, Zmin, Zmax, FolgaEmenda;
        /// <summary>28/10/2026: deslocamento (mm, + para fora do eixo) da superfície de definição até a fibra média (NaN = lado da
        /// espessura não lido) e o raio desenvolvido na fibra média (= RaioDesenvolvido sem a fibra média lida).</summary>
        public double DeslocFibraMedia = double.NaN, RaioFibraMedia;
        /// <summary>Escala do desenvolvimento da superfície de definição para o da fibra média (S x k): RaioFibraMedia / RaioDesenvolvido.</summary>
        public double EscalaFibraMedia => RaioDesenvolvido > 0 && RaioFibraMedia > 0 ? RaioFibraMedia / RaioDesenvolvido : 1;
        public List<Face> Faces = new List<Face>(); public List<string> Erros = new List<string>(); public List<string> Avisos = new List<string>();
        public static double Norm2Pi(double a) { a %= 2 * Math.PI; return a < 0 ? a + 2 * Math.PI : a; }
        public double AnguloGlobal(W3 p) { var d = p - Centro; return Norm2Pi(Math.Atan2(d.Dot(E2), d.Dot(E1))); }
        /// <summary>Ângulo absoluto (rad, a partir de E1, anti-horário visto da ponta do eixo) -> S no desenvolvimento; NaN fora da chapa.</summary>
        public double SDeAngulo(double ang)
        {
            double u = Norm2Pi(ang - AnguloInicioCadeia);
            for (int i = 0; i < Faces.Count; i++)
            {
                var f = Faces[i];
                if (u >= f.A0 - 1e-12 && u <= f.A1 + 1e-12) return f.S0 + (f.S1 - f.S0) * (u - f.A0) / Math.Max(1e-15, f.A1 - f.A0);
                if (i + 1 < Faces.Count && u > f.A1 && u < Faces[i + 1].A0) return f.S1 + (Faces[i + 1].S0 - f.S1) * (u - f.A1) / (Faces[i + 1].A0 - f.A1);
            }
            return double.NaN;
        }
        public double AnguloDeS(double s)
        {
            foreach (var f in Faces) if (s >= f.S0 - 1e-9 && s <= f.S1 + 1e-9) return Norm2Pi(AnguloInicioCadeia + f.A0 + (f.A1 - f.A0) * (s - f.S0) / Math.Max(1e-15, f.S1 - f.S0));
            return Norm2Pi(AnguloInicioCadeia + s / RaioDesenvolvido);
        }
        public W3 Ponto3D(Face f, P2 sz) => f.Q + f.T * (sz.X - f.S0) + Eixo * sz.Y;
    }

    public static class FurosSerie
    {
        public const int MaxFuros = 2000;
        /// <summary>28/10/2026 (ensaio, item 16): a trava da virola era conferida DEPOIS da janela (o usuário montava a série e só então
        /// ouvia que não ia gravar). Conferida antes de abrir: devolve o aviso (janela só para prévia) ou null (pode gravar).</summary>
        public static string AvisoVirolaSoPrevia(bool virola, string variavelEnsaio) => virola && variavelEnsaio != "1"
            ? "A gravação de furos em VIROLA ainda não foi validada no Advance Steel (recurso experimental desligado).\n\nA janela abre só para PRÉVIA e tabela de coordenadas, para conferir e marcar: nada será gravado no modelo.\n(Ensaio autorizado: ROTEIRO_ENSAIO_HOST.md, RMV1_FUROS_VIROLA_ENSAIO=1.)\n\nOK = abrir a prévia; Cancelar = sair."
            : null;
        public const string SoPrevia = "Furos em série (virola): prévia conferida. Nada foi gravado (gravação em virola ainda experimental e desligada).";
        static readonly CultureInfo Ci = CultureInfo.GetCultureInfo("pt-BR");
        static string F(double v) => v.ToString("0.###", Ci);
        static bool Num(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>Passo e comprimento total (1º ao último centro). N=1: (0,0). Erro em texto claro.</summary>
        public static (double passo, double total, string erro) Distribuir(int n, Distribuicao modo, double total, double passo)
        {
            if (n < 1) return (0, 0, "Quantidade de furos deve ser pelo menos 1.");
            if (n > MaxFuros) return (0, 0, "Quantidade acima do limite de " + MaxFuros + " furos por operação.");
            if (n == 1) return (0, 0, null);
            if (modo == Distribuicao.ComprimentoTotal)
            {
                if (!Num(total) || total <= 0) return (0, 0, "Comprimento total (do 1º ao último CENTRO) deve ser maior que zero.");
                return (SerieFuros.PassoPorComprimento(n, total), total, null);
            }
            if (!Num(passo) || passo <= 0) return (0, 0, "Passo entre centros deve ser maior que zero.");
            return (passo, passo * (n - 1), null);
        }
        /// <summary>Largura do furo medida na direção da linha (angRel = ângulo do eixo maior do furo em relação à linha).</summary>
        public static double ExtensaoNaLinha(Pedido p, double angRel) => p.Forma == Forma.Redondo ? p.Diametro : p.Diametro + Math.Abs(Math.Cos(angRel)) * (p.ComprimentoOblongo - p.Diametro);
        public static List<string> ValidarFuro(Pedido p)
        {
            var e = new List<string>();
            if (!Num(p.Diametro) || p.Diametro <= 0) e.Add(p.Forma == Forma.Redondo ? "Diâmetro do furo deve ser maior que zero." : "Largura do oblongo deve ser maior que zero.");
            if (p.Forma == Forma.Oblongo && (!Num(p.ComprimentoOblongo) || p.ComprimentoOblongo <= p.Diametro + 1e-9))
                e.Add("Oblongo: o comprimento total (ponta a ponta) deve ser maior que a largura. Igual à largura é furo redondo.");
            if (p.Orientacao == OrientacaoOblongo.Angulo && !Num(p.AnguloOblongo)) e.Add("Ângulo do oblongo inválido.");
            if (!Num(p.FolgaBorda) || !Num(p.PonteMinima)) e.Add("Folga de borda/ponte mínima inválida.");
            return e;
        }
        static List<P2> Contorno(Pedido p, P2 c, double ang) => p.Forma == Forma.Redondo ? Poli.Circulo(c, p.Diametro / 2) : Poli.Oblongo(c, p.ComprimentoOblongo, p.Diametro, ang);
        static double AnguloFuro(Pedido p, double angLinha) => p.Orientacao == OrientacaoOblongo.AoLongoDaLinha ? angLinha : p.Orientacao == OrientacaoOblongo.Transversal ? angLinha + Math.PI / 2 : angLinha + p.AnguloOblongo * Math.PI / 180;
        static void Limites(Plano pl, Pedido p, double esp)
        {
            pl.FolgaUsada = RegraFuros.Minima(p.FolgaBorda, esp);
            pl.PonteUsada = RegraFuros.Minima(p.PonteMinima, esp);
        }
        /// <summary>Ponte pelo passo: passo - extensão do furo na linha >= ponte mínima. escala = do desenvolvimento das posições para o
        /// da medida (virola: fibra média; 1 = o mesmo); onde = rótulo da medida nas mensagens (ex.: " na fibra média"). disponivel já
        /// vem na escala da medida.</summary>
        static void Sobreposicao(Plano pl, Pedido p, double angRel, double disponivel, bool fechada, double escala = 1, string onde = "")
        {
            double ext = ExtensaoNaLinha(p, angRel); pl.ExtensaoFuro = ext;
            if (pl.Furos.Count < 2 || pl.Passo <= 0) return;
            double passo = pl.Passo * escala, comprimento = pl.Comprimento * escala;
            if (RegraFuros.Abaixo(passo - ext, pl.PonteUsada))
            {
                int nmax = fechada ? (int)Math.Floor(disponivel / (ext + pl.PonteUsada) + 1e-9) : (int)Math.Floor(comprimento / (ext + pl.PonteUsada) + 1e-9) + 1;
                string min = fechada ? " Na volta completa (perímetro" + onde + " " + F(disponivel) + " mm)" : " Mínimo para " + pl.Furos.Count + " furos: comprimento total" + onde + " " + F((pl.Furos.Count - 1) * (ext + pl.PonteUsada)) + " mm. Com este comprimento";
                pl.Erros.Add("Furos se sobrepõem ou ficam com ponte menor que " + F(pl.PonteUsada) + " mm: passo" + onde + " " + F(passo) + " mm e o furo ocupa " + F(ext) +
                    " mm na direção da linha (ponte " + F(passo - ext) + " mm)." + min + " cabem no máximo " + Math.Max(1, nmax) + " furo(s).");
            }
        }

        /// <summary>28/10/2026: o furo EXATO no ponto c (estádio do Comum: redondo = raio Ø/2; oblongo = segmento entre os centros das
        /// pontas, eixo maior no ângulo ang em rad, raio = largura/2), para medir folga e ponte como o Revit e a revalidação do plano
        /// (antes: o polígono do contorno, com flecha de até 0,02 mm).</summary>
        static Furo2D FuroExato(Pedido p, P2 c, double ang)
        {
            double h = p.Forma == Forma.Oblongo ? (p.ComprimentoOblongo - p.Diametro) / 2 : 0;
            return new Furo2D(c.X, c.Y, h * Math.Cos(ang), h * Math.Sin(ang), p.Diametro / 2);
        }
        /// <summary>Lado a-b como estádio de raio 0: RegraFuros.Ponte(furo, Segmento) = folga do furo exato até o lado (0 ou menos =
        /// encosta ou cruza). sx = escala de X (virola: fibra média).</summary>
        static Furo2D Segmento(P2 a, P2 b, double sx = 1) => new Furo2D((a.X + b.X) / 2 * sx, (a.Y + b.Y) / 2, (b.X - a.X) / 2 * sx, (b.Y - a.Y) / 2, 0);
        /// <summary>28/10/2026: folga do furo exato até o contorno da chapa reta (menor distância até os lados; centro dentro da chapa).</summary>
        static double FolgaContorno(Furo2D furo, IReadOnlyList<P2> ct)
        {
            double m = double.MaxValue;
            for (int i = 0; i < ct.Count; i++) m = Math.Min(m, RegraFuros.Ponte(furo, Segmento(ct[i], ct[(i + 1) % ct.Count])));
            return m;
        }

        // ------------------------------------------------------------------ chapa reta
        public static Plano PlanejarReta(Pedido p, ChapaRetaInfo c)
        {
            var pl = new Plano { Alvo = Alvo.ChapaReta }; Limites(pl, p, c.Espessura);
            pl.Erros.AddRange(ValidarFuro(p));
            if (c.Contorno == null || c.Contorno.Count < 3 || Math.Abs(Poli.Area(c.Contorno)) < 1e-6) { pl.Erros.Add("Contorno da chapa não lido (menos de 3 vértices)."); return pl; }
            var ct = Poli.Ccw(c.Contorno); pl.ContornoDesenho = ct;
            var (passo, total, erro) = Distribuir(p.Quantidade, p.Distribuicao, p.ComprimentoTotal, p.Passo);
            if (erro != null) pl.Erros.Add(erro);
            if (pl.Erros.Count > 0) return pl;
            if (p.Quantidade == 1) pl.Avisos.Add("N = 1: um único furo; comprimento total e passo não se aplicam.");
            pl.Passo = passo; pl.Comprimento = total;
            int ie = 0; double lmax = -1;
            for (int i = 0; i < ct.Count; i++) { double l = (ct[(i + 1) % ct.Count] - ct[i]).Len; if (l > lmax + 1e-9) { lmax = l; ie = i; } }
            P2 u = (ct[(ie + 1) % ct.Count] - ct[ie]).Unit, v = u.Perp;            // anti-horário: Perp aponta para dentro
            P2 d, n;
            switch (p.Direcao)
            {
                case DirecaoReta.LadoMenor: d = v; n = u; break;
                case DirecaoReta.Angulo:
                    if (!Num(p.AnguloLinha)) { pl.Erros.Add("Ângulo da linha inválido."); return pl; }
                    double a = p.AnguloLinha * Math.PI / 180; d = u * Math.Cos(a) + v * Math.Sin(a); n = d.Perp; break;
                case DirecaoReta.Pontos:
                    if ((p.PontoDirecao - p.PontoInicial).Len < 1e-6) { pl.Erros.Add("Pontos indicados coincidem: não definem direção."); return pl; }
                    d = (p.PontoDirecao - p.PontoInicial).Unit; n = d.Perp; break;
                default: d = u; n = v; break;
            }
            double tmin = ct.Min(q => q.Dot(d)), tmax = ct.Max(q => q.Dot(d)), wmin = ct.Min(q => q.Dot(n)), wmax = ct.Max(q => q.Dot(n));
            double w = p.Direcao == DirecaoReta.Pontos ? p.PontoInicial.Dot(n) : p.CentralizarLargura ? (wmin + wmax) / 2 : wmin + p.DistanciaAresta;
            double t0 = p.Direcao == DirecaoReta.Pontos ? p.PontoInicial.Dot(d) : p.CentralizarComprimento ? (tmin + tmax) / 2 - total / 2 : tmin + p.MargemInicial;
            double angLinha = Math.Atan2(d.Y, d.X), angF = AnguloFuro(p, angLinha);
            pl.LinhaInicio = d * t0 + n * w; pl.LinhaFim = d * (t0 + total) + n * w;
            var exatos = new List<Furo2D>();
            for (int k = 0; k < p.Quantidade; k++)
            {
                P2 cc = d * SerieFuros.Posicao(t0, k, passo) + n * w; var poly = Contorno(p, cc, angF);
                var f = new FuroPlanejado { Indice = k + 1, Centro = cc, DirecaoRad = angF, Contorno = poly };
                var exato = FuroExato(p, cc, angF); exatos.Add(exato);      // 28/10/2026: folga e ponte no furo exato
                f.FolgaBorda = Poli.Dentro(cc, ct) ? FolgaContorno(exato, ct) : -Poli.DistBorda(cc, ct);
                if (f.FolgaBorda < 0) { f.Valido = false; f.Problema = "sai da chapa ou corta a borda (folga " + F(f.FolgaBorda) + " mm)."; }
                else if (RegraFuros.Abaixo(f.FolgaBorda, pl.FolgaUsada)) { f.Valido = false; f.Problema = "folga até a borda " + F(f.FolgaBorda) + " mm menor que a mínima " + F(pl.FolgaUsada) + " mm."; }
                f.Recortes.Add(new Recorte { Face = 0, FaceId = c.Handle, Pontos2D = poly, Desenvolvido = poly, Area = Math.Abs(Poli.Area(poly)), Circulo = p.Forma == Forma.Redondo, Centro2D = cc, Raio = p.Diametro / 2 });
                pl.Furos.Add(f);
            }
            for (int k = 0; k + 1 < pl.Furos.Count; k++) pl.Furos[k].PonteProximo = RegraFuros.Ponte(exatos[k], exatos[k + 1]);
            Sobreposicao(pl, p, angF - angLinha, total, false);
            return pl;
        }

        // ------------------------------------------------------------------ virola
        public static ModeloVirola AnalisarVirola(VirolaInfo v)
        {
            var m = new ModeloVirola { Handle = v.Handle, Espessura = v.Espessura };
            var faces = v.Faces.Where(f => f.Contorno != null && f.Contorno.Count >= 3).ToList();
            if (faces.Count < 3) { m.Erros.Add("Virola precisa de pelo menos 3 faces planas (dobras); encontrada(s) " + faces.Count + ". Para chapa plana use \"Chapa reta\"."); return m; }
            W3 Centro3(List<W3> c) { W3 s = new W3(0, 0, 0); foreach (var q in c) s = s + q; return s * (1.0 / c.Count); }
            W3 Newell(List<W3> c) { W3 s = new W3(0, 0, 0); for (int i = 0; i < c.Count; i++) { var a = c[i]; var b = c[(i + 1) % c.Count]; s = s + new W3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y)); } return s.Unit; }
            var ns = faces.Select(f => f.Normal.Len > 1e-9 ? f.Normal.Unit : Newell(f.Contorno)).ToList();
            var ms = faces.Select(f => Centro3(f.Contorno)).ToList();
            // eixo = perpendicular comum às normais (par mais divergente)
            W3 eixo = new W3(0, 0, 0); double best = 0;
            for (int i = 0; i < ns.Count; i++) for (int j = i + 1; j < ns.Count; j++) { var cx = ns[i].Cross(ns[j]); if (cx.Len > best) { best = cx.Len; eixo = cx; } }
            if (best < Math.Sin(1 * Math.PI / 180)) { m.Erros.Add("As faces são paralelas entre si: não formam virola."); return m; }
            eixo = eixo.Unit;
            if (Math.Abs(eixo.Z) > 1e-6 ? eixo.Z < 0 : Math.Abs(eixo.X) > 1e-6 ? eixo.X < 0 : eixo.Y < 0) eixo = -eixo;
            double desvio = ns.Max(nn => Math.Abs(nn.Dot(eixo)));
            if (desvio > Math.Sin(1 * Math.PI / 180))
            { m.Erros.Add("Faces inclinadas em relação ao eixo (até " + F(Math.Asin(Math.Min(1, desvio)) * 180 / Math.PI) + "°): parece cone, transição ou tremonha. Furos em série nesta versão só para virola cilíndrica."); return m; }
            W3 e1 = new W3(1, 0, 0) - eixo * eixo.X; if (e1.Len < 0.1) e1 = new W3(0, 1, 0) - eixo * eixo.Y; e1 = e1.Unit; W3 e2 = eixo.Cross(e1);
            m.Eixo = eixo; m.E1 = e1; m.E2 = e2;
            W3 g = new W3(0, 0, 0); foreach (var q in ms) g = g + q; g = g * (1.0 / ms.Count);
            for (int i = 0; i < ns.Count; i++) if (ns[i].Dot(ms[i] - g) < 0) ns[i] = -ns[i];
            // mínimos quadrados: n·c + R = n·m  (c no plano perpendicular ao eixo, relativo a g)
            double[,] A = new double[3, 3]; double[] B = new double[3];
            for (int i = 0; i < ns.Count; i++)
            {
                double[] row = { ns[i].Dot(e1), ns[i].Dot(e2), 1 }; double di = ns[i].Dot(ms[i] - g);
                for (int r = 0; r < 3; r++) { B[r] += row[r] * di; for (int c2 = 0; c2 < 3; c2++) A[r, c2] += row[r] * row[c2]; }
            }
            var sol = Resolve3(A, B);
            if (sol == null) { m.Erros.Add("Não foi possível determinar o eixo da virola (faces insuficientes ou degeneradas)."); return m; }
            m.Centro = g + e1 * sol[0] + e2 * sol[1]; m.Raio = sol[2];
            if (!(m.Raio > 0)) { m.Erros.Add("Raio da virola não positivo: geometria não reconhecida."); return m; }
            m.Residuo = Enumerable.Range(0, ns.Count).Max(i => Math.Abs(ns[i].Dot(ms[i] - m.Centro) - m.Raio));
            double tolR = Math.Max(0.5, 0.002 * m.Raio) + v.Espessura;
            if (m.Residuo > tolR) { m.Erros.Add("Faces não tangentes a um mesmo cilindro (desvio " + F(m.Residuo) + " mm > " + F(tolR) + " mm): não é virola cilíndrica."); return m; }
            var lista = new List<ModeloVirola.Face>();
            for (int i = 0; i < faces.Count; i++)
            {
                var f = new ModeloVirola.Face { Src = faces[i], N = ns[i], T = eixo.Cross(ns[i]).Unit };
                double phi = m.AnguloGlobal(ms[i]);
                double amin = double.MaxValue, amax = double.MinValue, tmin = double.MaxValue, tmax = double.MinValue, zmin = double.MaxValue, zmax = double.MinValue;
                foreach (var q in faces[i].Contorno)
                {
                    var dq = q - m.Centro; double a = Math.Atan2(dq.Dot(e2), dq.Dot(e1)) - phi; a = Math.Atan2(Math.Sin(a), Math.Cos(a));
                    amin = Math.Min(amin, a); amax = Math.Max(amax, a);
                    double t = (q - ms[i]).Dot(f.T); tmin = Math.Min(tmin, t); tmax = Math.Max(tmax, t);
                    double z = dq.Dot(eixo); zmin = Math.Min(zmin, z); zmax = Math.Max(zmax, z);
                }
                if (amax - amin > Math.PI * 0.9) { m.Erros.Add("Face " + faces[i].Id + " cobre ângulo grande demais para uma faceta de virola."); return m; }
                f.A0 = phi + amin; f.A1 = phi + amax; f.Z0 = zmin; f.Z1 = zmax; f.S1 = tmax - tmin;      // S1 provisório = largura
                f.Q = ms[i] + f.T * tmin - eixo * (ms[i] - m.Centro).Dot(eixo);
                lista.Add(f);
            }
            lista = lista.OrderBy(f => ModeloVirola.Norm2Pi((f.A0 + f.A1) / 2)).ToList();
            int nf = lista.Count; var gaps = new double[nf];
            for (int i = 0; i < nf; i++)
            {
                var a = lista[i]; var b = lista[(i + 1) % nf];
                double gap = b.A0 - a.A1; gaps[i] = Math.Atan2(Math.Sin(gap), Math.Cos(gap));
            }
            int seam = 0; for (int i = 1; i < nf; i++) if (gaps[i] > gaps[seam]) seam = i;
            if (v.Vizinhos != null && v.Vizinhos.Count > 0)
            {   // emenda = par consecutivo SEM relação de dobra (prevalece sobre a maior folga, que é ambígua em virola fechada sem folga)
                bool Liga(string x, string y) => v.Vizinhos.Any(r => (r.a == x && r.b == y) || (r.a == y && r.b == x));
                var soltos = Enumerable.Range(0, nf).Where(i => !Liga(lista[i].Src.Id, lista[(i + 1) % nf].Src.Id)).ToList();
                if (soltos.Count == 1) seam = soltos[0];
                else if (soltos.Count > 1) { m.Erros.Add("As relações de dobra não formam uma cadeia única (" + soltos.Count + " pares vizinhos sem dobra): a chapa parece composta por partes separadas."); return m; }
                else m.Avisos.Add("Todas as faces vizinhas estão ligadas por dobra: emenda não identificada pelas relações; usada a maior folga.");
            }
            else if (gaps[seam] * m.Raio < 0.01) m.Avisos.Add("Emenda sem folga visível e sem relações de dobra: posição da emenda assumida. Confira no modelo.");
            double tolGap = Math.Max(3.0, 2 * v.Espessura);
            var cadeia = Enumerable.Range(0, nf).Select(k => lista[(seam + 1 + k) % nf]).ToList();
            var gcad = Enumerable.Range(0, nf).Select(k => gaps[(seam + 1 + k) % nf]).ToList();   // gcad[k] = folga entre cadeia[k] e cadeia[k+1]
            for (int k = 0; k + 1 < nf; k++)
            {
                if (gcad[k] * m.Raio < -tolGap) { m.Erros.Add("Faces " + cadeia[k].Src.Id + " e " + cadeia[k + 1].Src.Id + " se sobrepõem (" + F(-gcad[k] * m.Raio) + " mm)."); return m; }
                if (gcad[k] * m.Raio > tolGap) { m.Erros.Add("Lacuna de " + F(gcad[k] * m.Raio) + " mm entre as faces " + cadeia[k].Src.Id + " e " + cadeia[k + 1].Src.Id + ": as dobras não formam uma virola contínua."); return m; }
            }
            m.AnguloInicioCadeia = ModeloVirola.Norm2Pi(cadeia[0].A0);
            double s = 0, acum = 0;
            for (int k = 0; k < nf; k++)
            {
                var f = cadeia[k]; f.Indice = k; double w = f.S1, span = f.A1 - f.A0;
                if (k > 0) { s += Math.Max(0, gcad[k - 1]) * m.Raio; acum += Math.Max(0, gcad[k - 1]); }
                f.A0 = acum; f.A1 = acum + span; acum = f.A1;
                f.S0 = s; f.S1 = s + w; s = f.S1;
                f.VizinhaAntes = k > 0; f.VizinhaDepois = k + 1 < nf;
                f.Desenv = f.Src.Contorno.Select(q => new P2(f.S0 + (q - f.Q).Dot(f.T), (q - m.Centro).Dot(eixo))).ToList();
            }
            m.Faces = cadeia; m.SFim = s; m.AFim = acum;
            double gEmenda = Math.Max(0, 2 * Math.PI - m.AFim); m.FolgaEmenda = gEmenda * m.Raio;
            m.Fechada = m.FolgaEmenda <= Math.Max(5.0, 3 * v.Espessura);
            m.Perimetro = m.SFim + (m.Fechada ? m.FolgaEmenda : 0);
            m.RaioDesenvolvido = m.Fechada ? m.Perimetro / (2 * Math.PI) : m.SFim / m.AFim;
            // 28/10/2026 (decisão do usuário): folga, ponte e N máximo na FIBRA MÉDIA. O lado da espessura vem de cada dobra
            // (FaceInfo.FibraMedia, ao longo da Normal lida), levado à normal para fora (ns). Sem leitura ou com dobras discordantes:
            // mede na superfície de definição, como antes, com aviso.
            var hs = new List<double>();
            for (int i = 0; i < faces.Count && hs != null; i++)
            {
                double fm = faces[i].FibraMedia;
                if (!double.IsFinite(fm) || faces[i].Normal.Len < 1e-9 || Math.Abs(fm) > v.Espessura + 1e-6) hs = null;
                else hs.Add(fm * Math.Sign(faces[i].Normal.Unit.Dot(ns[i])));
            }
            if (hs != null && hs.Max() - hs.Min() <= Math.Max(0.01, 0.01 * v.Espessura) && m.RaioDesenvolvido + hs.Average() > 0)
            { m.DeslocFibraMedia = hs.Average(); m.RaioFibraMedia = m.RaioDesenvolvido + m.DeslocFibraMedia; }
            else
            {
                m.RaioFibraMedia = m.RaioDesenvolvido;
                m.Avisos.Add(hs == null ? "Lado da espessura não lido nas dobras: folga, ponte e N máximo medidos na superfície de definição da chapa, não na fibra média. Confira."
                    : "Fibra média diferente entre as dobras (" + F(hs.Min()) + " a " + F(hs.Max()) + " mm da superfície de definição): folga, ponte e N máximo medidos na superfície de definição. Confira.");
            }
            m.Zmin = cadeia.Min(f => f.Z0); m.Zmax = cadeia.Max(f => f.Z1);
            if (m.Fechada) m.Avisos.Add("Emenda entre as faces " + cadeia[nf - 1].Src.Id + " e " + cadeia[0].Src.Id + " (folga " + F(m.FolgaEmenda) + " mm). Ângulos medidos a partir dela.");
            if (v.RaioDobraMax > 0) m.Avisos.Add("Relações de dobra com raio " + F(v.RaioDobraMax) + " mm: confira o passo na planificação do AS (zona de dobra).");
            if (Math.Abs(v.Espessura) < 1e-9) m.Avisos.Add("Espessura não lida (0).");
            return m;
        }

        static double[] Resolve3(double[,] a, double[] b)
        {
            var m = new double[3, 4]; for (int i = 0; i < 3; i++) { for (int j = 0; j < 3; j++) m[i, j] = a[i, j]; m[i, 3] = b[i]; }
            for (int c = 0; c < 3; c++)
            {
                int p = c; for (int r = c + 1; r < 3; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[p, c])) p = r;
                if (Math.Abs(m[p, c]) < 1e-9 * Math.Max(1, Math.Abs(m[0, 0]))) return null;
                for (int j = 0; j < 4; j++) { var t = m[c, j]; m[c, j] = m[p, j]; m[p, j] = t; }
                for (int r = 0; r < 3; r++) if (r != c) { double k = m[r, c] / m[c, c]; for (int j = 0; j < 4; j++) m[r, j] -= k * m[c, j]; }
            }
            return new[] { m[0, 3] / m[0, 0], m[1, 3] / m[1, 1], m[2, 3] / m[2, 2] };
        }

        /// <summary>Recorta o furo (no desenvolvimento S,z) por face e leva cada parte ao plano da dobra. A folga de dobra só é
        /// acrescentada do lado em que o furo continua na face vizinha (cobre a zona da dobra sem criar lascas).</summary>
        public static (List<P2> pontos, List<double> bulges) CirculoNaFaixa(P2 c, double raio, double minimo, double maximo)
        {
            if (!(raio > 0) || !double.IsFinite(raio) || !double.IsFinite(c.X) || !double.IsFinite(c.Y)
                || !double.IsFinite(minimo) || !double.IsFinite(maximo) || minimo >= maximo)
                throw new ArgumentException("Círculo ou faixa inválidos.");
            var pontos = new List<P2>(); var bulges = new List<double>();
            if (maximo <= c.X - raio || minimo >= c.X + raio) return (pontos, bulges);
            var angulos = new List<double> { 0, Math.PI, 2 * Math.PI };
            foreach (double x in new[] { minimo, maximo })
            {
                double k = (x - c.X) / raio;
                if (k > -1 && k < 1) { double a = Math.Acos(k); angulos.Add(a); angulos.Add(2 * Math.PI - a); }
            }
            angulos.Sort();
            var arcos = new List<(P2 a, P2 b, double bulge)>();
            for (int i = 0; i + 1 < angulos.Count; i++)
            {
                double a = angulos[i], b = angulos[i + 1]; if (b - a < 1e-12) continue;
                double x = c.X + raio * Math.Cos((a + b) / 2);
                if (x < minimo || x > maximo) continue;
                arcos.Add((c + P2.Dir(a) * raio, c + P2.Dir(b) * raio, Math.Tan((b - a) / 4)));
            }
            for (int i = 0; i < arcos.Count; i++)
            {
                var arco = arcos[i]; pontos.Add(arco.a); bulges.Add(arco.bulge);
                // Trecho reto sobre o limite da faixa; os demais trechos continuam sendo arcos exatos.
                if ((arco.b - arcos[(i + 1) % arcos.Count].a).Len > 1e-8)
                { pontos.Add(arco.b); bulges.Add(0); }
            }
            return (pontos, bulges);
        }

        public static List<Recorte> Recortar(ModeloVirola m, List<P2> furo, double folgaDobra, P2? centroCircular = null, double raio = 0)
        {
            var r = new List<Recorte>(); var shifts = m.Fechada ? new[] { 0.0, -m.Perimetro, m.Perimetro } : new[] { 0.0 };
            foreach (double sh in shifts)
            {
                var poly = sh == 0 ? furo : furo.Select(q => new P2(q.X + sh, q.Y)).ToList();
                foreach (var f in m.Faces)
                {
                    var exato = Poli.Faixa(poly, f.S0, f.S1);
                    if (exato.Count < 3 || Math.Abs(Poli.Area(exato)) < 1e-6) continue;
                    bool esq = f.VizinhaAntes && poly.Min(q => q.X) < f.S0 - 1e-9, dir = f.VizinhaDepois && poly.Max(q => q.X) > f.S1 + 1e-9;
                    var corte = Poli.Ccw((esq || dir) ? Poli.Faixa(poly, esq ? f.S0 - folgaDobra : f.S0, dir ? f.S1 + folgaDobra : f.S1) : exato);
                    var amostrado = corte; // mantém amostras para prévia e validação das folgas, inclusive topo/base
                    var src = f.Src; W3 ux = src.Ux.Unit, uy = src.Uy.Unit;
                    var bulges = new List<double>(); bool circuloInteiro = false, invertido = false; P2 centro2 = new P2();
                    if (centroCircular.HasValue)
                    {
                        var c = centroCircular.Value + new P2(sh, 0);
                        double minimo = esq ? f.S0 - folgaDobra : f.S0, maximo = dir ? f.S1 + folgaDobra : f.S1;
                        circuloInteiro = c.X - raio >= minimo - 1e-9 && c.X + raio <= maximo + 1e-9;
                        var exatos = CirculoNaFaixa(c, raio, minimo, maximo);
                        corte = exatos.pontos; bulges = exatos.bulges;
                        W3 cp = m.Ponto3D(f, c) - src.Origem;
                        centro2 = new P2(cp.Dot(ux), cp.Dot(uy));
                        double det = f.T.Dot(ux) * m.Eixo.Dot(uy) - f.T.Dot(uy) * m.Eixo.Dot(ux);
                        if (det < 0) { bulges = bulges.Select(b => -b).ToList(); invertido = true; }
                    }
                    var p3 = corte.Select(q => m.Ponto3D(f, q)).ToList();
                    var p2 = p3.Select(q => new P2((q - src.Origem).Dot(ux), (q - src.Origem).Dot(uy))).ToList();
                    if (invertido)
                    {
                        int n = bulges.Count;
                        var anteriores = bulges;
                        bulges = Enumerable.Range(0, n).Select(i => -anteriores[(n - 2 - i + n) % n]).ToList();
                        p2.Reverse(); p3.Reverse();
                    }
                    // Círculo completo pode ter somente dois vértices (dois semicírculos).
                    // O sinal dos bulges já considera a orientação do sistema da dobra.
                    if (bulges.Count == 0 && Poli.Area(p2) < 0) p2.Reverse();
                    r.Add(new Recorte { Face = f.Indice, FaceId = src.Id, Desenvolvido = amostrado, Pontos3D = p3, Pontos2D = p2,
                        Area = Math.Abs(Poli.Area(exato)), Circulo = circuloInteiro, Centro2D = centro2, Raio = raio, Bulges = bulges });
                }
            }
            return r;
        }

        /// <summary>Folga com sinal do furo EXATO até as bordas LIVRES da virola (topo, base, emenda, extremos do arco), no
        /// desenvolvimento da fibra média (S x k; z igual); linhas de dobra entre faces vizinhas não contam. Volta fechada: o furo
        /// também é medido uma volta antes e depois (emenda). Centro fora da chapa (abertura da emenda, fora do arco, acima ou abaixo):
        /// negativa. 28/10/2026: antes, a parte do polígono do furo em cada face, no desenvolvimento da superfície de definição.</summary>
        static double FolgaVirola(ModeloVirola m, P2 centro, Furo2D furo, double k)
        {
            double tolS = Math.Max(0.05, 0.5 * m.Espessura), min = double.MaxValue;
            double[] voltas = m.Fechada ? new[] { 0.0, -m.Perimetro * k, m.Perimetro * k } : new[] { 0.0 };
            foreach (var f in m.Faces)
            {
                var poly = f.Desenv;
                for (int i = 0; i < poly.Count; i++)
                {
                    P2 a = poly[i], b = poly[(i + 1) % poly.Count];
                    bool dobraAntes = f.VizinhaAntes && Math.Abs(a.X - f.S0) < tolS && Math.Abs(b.X - f.S0) < tolS;
                    bool dobraDepois = f.VizinhaDepois && Math.Abs(a.X - f.S1) < tolS && Math.Abs(b.X - f.S1) < tolS;
                    if (dobraAntes || dobraDepois) continue;
                    var borda = Segmento(a, b, k); double s0 = Math.Min(a.X, b.X) * k, s1 = Math.Max(a.X, b.X) * k;
                    foreach (double sh in voltas)
                    {
                        double cx = furo.X + sh, longe = Math.Max(s0 - (cx + furo.MeiaX), (cx - furo.MeiaX) - s1);
                        if (longe >= min) continue;                                   // lado distante (só ao longo de S) não muda o mínimo
                        min = Math.Min(min, RegraFuros.Ponte(new Furo2D(cx, furo.Y, furo.HX, furo.HY, furo.R), borda));
                    }
                }
            }
            double s = m.Fechada ? ((centro.X % m.Perimetro) + m.Perimetro) % m.Perimetro : centro.X;
            var fc = m.Faces.FirstOrDefault(f => s >= f.S0 - 1e-9 && s <= f.S1 + 1e-9);
            bool dentro = fc != null && Poli.Dentro(new P2(Math.Min(Math.Max(s, fc.S0 + 1e-6), fc.S1 - 1e-6), centro.Y), fc.Desenv);
            return dentro ? min : -Math.Abs(min);
        }

        public static Plano PlanejarVirola(Pedido p, ModeloVirola m)
        {
            var pl = new Plano { Alvo = Alvo.Virola }; Limites(pl, p, m.Espessura);
            pl.Erros.AddRange(m.Erros); pl.Avisos.AddRange(m.Avisos); pl.Erros.AddRange(ValidarFuro(p));
            if (pl.Erros.Count > 0) return pl;
            pl.Faces = m.Faces.Select(f => f.Desenv).ToList(); pl.Perimetro = m.Perimetro; pl.SFim = m.SFim; pl.Fechada = m.Fechada;
            // 28/10/2026 (decisão do usuário: "A regra mais exigente nos dois, como no marinheiro"): as recusas que eram só do Revit
            // (PAGold.Comum.RegraFuros, mesmas contas e mensagens), com o raio da fibra média (sem o lado da espessura: o da superfície
            // de definição, com aviso) e o furo medido ao longo da volta
            string recusa = RegraFuros.FuroMaiorQueORaio(ExtensaoNaLinha(p, AnguloFuro(p, 0)), m.RaioFibraMedia) ?? RegraFuros.VirolaPequena(m.RaioFibraMedia, m.Espessura);
            if (recusa != null) { pl.Erros.Add(recusa); return pl; }
            if (p.ModoVirola == ModoVirola.VoltaCompleta && !m.Fechada)
            { pl.Erros.Add("A chapa selecionada não fecha a volta (cobre " + F(m.AFim * 180 / Math.PI) + "°, abertura de " + F(m.FolgaEmenda) + " mm). Use \"Arco escolhido\"."); return pl; }
            if (!Num(p.AnguloInicial)) { pl.Erros.Add("Ângulo inicial inválido."); return pl; }
            double rd = m.RaioDesenvolvido, sg = p.SentidoInverso ? -1 : 1;
            double sRef = 0;
            if (p.Referencia == ReferenciaVirola.EixoXGlobal)
            {
                sRef = m.SDeAngulo(0);
                if (double.IsNaN(sRef)) { pl.Erros.Add("A direção do eixo X global não cai sobre a chapa (arco aberto). Use a referência \"emenda/início da chapa\"."); return pl; }
            }
            double s0 = sRef + sg * p.AnguloInicial * Math.PI / 180 * rd;
            int n = p.Quantidade; double passo, total;
            if (p.ModoVirola == ModoVirola.VoltaCompleta)
            {
                var (_, _, e0) = Distribuir(n, Distribuicao.Passo, 0, 1); if (e0 != null) { pl.Erros.Add(e0); return pl; }
                // 28/10/2026 (decisão do usuário): volta com 1 furo recusada, como no Revit (antes aceita, com o aviso "N = 1 na volta
                // completa: um único furo."); 1 furo continua valendo no "Arco escolhido"
                string umFuro = RegraFuros.VoltaComUmFuro(n); if (umFuro != null) { pl.Erros.Add(umFuro); return pl; }
                passo = SerieFuros.PassoNaVolta(n, m.Perimetro); total = passo * (n - 1);
                pl.PassoAngularGraus = SerieFuros.PassoNaVolta(n, 360.0);
            }
            else
            {
                var (_, _, e0) = Distribuir(n, Distribuicao.Passo, 0, 1); if (e0 != null) { pl.Erros.Add(e0); return pl; }
                double arco = p.ArcoPorComprimento ? p.ArcoComprimento : p.ArcoGraus * Math.PI / 180 * rd;
                if (n >= 2 && (!Num(arco) || arco <= 0)) { pl.Erros.Add("Arco (do 1º ao último centro) deve ser maior que zero."); return pl; }
                if (n >= 2 && m.Fechada && arco >= m.Perimetro - 1e-6) { pl.Erros.Add("Arco de " + F(arco / rd * 180 / Math.PI) + "° fecha a volta: o último furo cairia sobre o primeiro. Use \"Volta completa\" (passo 360/N)."); return pl; }
                passo = n == 1 ? 0 : SerieFuros.PassoPorComprimento(n, arco); total = n == 1 ? 0 : arco;
                pl.PassoAngularGraus = n == 1 ? double.NaN : passo / rd * 180 / Math.PI;
                if (n == 1) pl.Avisos.Add("N = 1: um único furo; o arco não se aplica.");
            }
            pl.Passo = passo; pl.Comprimento = total;
            if (!double.IsNaN(pl.PassoAngularGraus)) pl.CordaEntreCentros = 2 * m.Raio * Math.Sin(pl.PassoAngularGraus * Math.PI / 360);
            // 28/10/2026 (decisão do usuário): as posições seguem no desenvolvimento da superfície de definição (como antes); folga, ponte
            // e N máximo são medidos na fibra média (S x esc, esc = RaioFibraMedia / RaioDesenvolvido), com o furo exato
            double esc = m.EscalaFibraMedia; string naFibra = double.IsNaN(m.DeslocFibraMedia) ? "" : " na fibra média";
            if (naFibra != "") { pl.DiametroFibraMedia = 2 * m.RaioFibraMedia; pl.PassoFibraMedia = passo * esc; pl.PerimetroFibraMedia = m.Perimetro * esc; }
            double z = p.CentralizarAltura ? (m.Zmin + m.Zmax) / 2 : m.Zmin + p.Altura;
            double angF = AnguloFuro(p, 0), folgaDobra = Math.Max(1.0, m.Espessura);
            var exatos = new List<Furo2D>();
            for (int k = 0; k < n; k++)
            {
                double sk = SerieFuros.Posicao(s0, k, sg * passo);      // = s0 + sg·k·passo (sg = ±1: mesmo valor)
                if (m.Fechada) { sk %= m.Perimetro; if (sk < 0) sk += m.Perimetro; }
                var c = new P2(sk, z); var poly = Contorno(p, c, angF);
                var f = new FuroPlanejado { Indice = k + 1, Centro = c, DirecaoRad = angF, Contorno = poly };
                bool sobre = m.Fechada || (sk >= 0 && sk <= m.SFim);
                f.AnguloGraus = !sobre ? double.NaN : p.Referencia == ReferenciaVirola.Emenda ? sk / rd * 180 / Math.PI : ModeloVirola.Norm2Pi(m.AnguloDeS(sk)) * 180 / Math.PI;
                f.Recortes = Recortar(m, poly, folgaDobra, p.Forma == Forma.Redondo ? (P2?)c : null, p.Diametro / 2);
                double areaTot = Math.Abs(Poli.Area(poly)), areaRec = f.Recortes.Sum(r => r.Area);
                var exato = FuroExato(p, new P2(sk * esc, z), angF); exatos.Add(exato);
                f.FolgaBorda = f.Recortes.Count == 0 ? double.NaN : FolgaVirola(m, c, exato, esc);
                if (f.Recortes.Count == 0 || areaRec < areaTot * 0.999) { f.Valido = false; f.Problema = "furo sai da chapa ou cai na abertura/emenda (" + F(100 * areaRec / Math.Max(1e-9, areaTot)) + "% sobre a chapa)."; }
                else if (f.FolgaBorda < 0) { f.Valido = false; f.Problema = "corta a borda livre ou a emenda (folga " + F(f.FolgaBorda) + " mm)."; }
                else if (RegraFuros.Abaixo(f.FolgaBorda, pl.FolgaUsada)) { f.Valido = false; f.Problema = "folga até a borda/emenda" + naFibra + " " + F(f.FolgaBorda) + " mm menor que a mínima " + F(pl.FolgaUsada) + " mm."; }
                if (f.Recortes.Count > 1 && f.Valido) pl.Avisos.Add("Furo " + f.Indice + " cruza linha de dobra: dividido em " + f.Recortes.Count + " recortes (um por face).");
                pl.Furos.Add(f);
            }
            for (int k = 0; k < pl.Furos.Count; k++)
            {
                bool ultimo = k + 1 == pl.Furos.Count;
                if (ultimo && !(p.ModoVirola == ModoVirola.VoltaCompleta && n > 2)) break;
                // fibra média e furo exato; volta fechada: a menor distância, passando ou não pela emenda (como o Revit)
                pl.Furos[k].PonteProximo = RegraFuros.Ponte(exatos[k], exatos[ultimo ? 0 : k + 1], m.Fechada ? m.Perimetro * esc : 0);
            }
            Sobreposicao(pl, p, angF, m.Perimetro * esc, p.ModoVirola == ModoVirola.VoltaCompleta, esc, naFibra);
            return pl;
        }
    }
}
