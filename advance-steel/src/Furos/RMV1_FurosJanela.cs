// =====================================================================================
// RMV1_FurosJanela.cs - AS RM 1.1 "Furos em série": janela didática (WinForms, mesmo estilo do FlowOptionsForm).
// A janela NÃO escreve no modelo: só monta o Pedido e mostra a prévia calculada pelo planejador recebido.
// Resultado: OK = aplicar; Cancel = sair sem alterar nada; Retry = indicar pontos da linha no modelo e voltar.
// =====================================================================================
using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace RMV1.Furos
{
    public sealed class JanelaFurosSerie : Form
    {
        public Pedido Pedido { get; private set; }
        public Plano Plano { get; private set; }
        readonly Func<Pedido, Plano> planejar; readonly ModeloVirola modelo; readonly bool virola;
        readonly ToolTip dicas = new ToolTip { AutoPopDelay = 15000 };
        readonly RadioButton redondo = new RadioButton { Text = "Redondo", AutoSize = true, Checked = true }, oblongo = new RadioButton { Text = "Oblongo", AutoSize = true };
        readonly NumericUpDown diametro = Num(0.1m, 5000, 18), compOblongo = Num(0.1m, 10000, 40), angOblongo = Num(-360, 360, 0), quantidade = Num(1, FurosSerie.MaxFuros, 20, 0);
        readonly ComboBox orientacao = Combo(), direcao = Combo(), referencia = Combo();
        readonly RadioButton porComprimento = new RadioButton { Text = "Informar comprimento total (1º ao último CENTRO)", AutoSize = true, Checked = true }, porPasso = new RadioButton { Text = "Informar passo entre centros", AutoSize = true };
        readonly NumericUpDown comprimento = Num(0, 100000, 1000), passo = Num(0, 100000, 100), angLinha = Num(-360, 360, 0), margem = Num(-100000, 100000, 50), distAresta = Num(-100000, 100000, 50);
        readonly CheckBox centralComp = new CheckBox { Text = "Centralizar no comprimento", AutoSize = true, Checked = true }, centralLarg = new CheckBox { Text = "Centralizar na largura", AutoSize = true, Checked = true };
        readonly RadioButton volta = new RadioButton { Text = "Volta completa (passo = 360°/N, sem repetir furo na emenda)", AutoSize = true, Checked = true }, arco = new RadioButton { Text = "Arco escolhido (extremos incluídos, N-1 intervalos)", AutoSize = true };
        readonly RadioButton arcoGraus = new RadioButton { Text = "em graus", AutoSize = true, Checked = true }, arcoMm = new RadioButton { Text = "em mm no desenvolvimento", AutoSize = true };
        readonly NumericUpDown arcoValor = Num(0, 100000, 90), angInicial = Num(-3600, 3600, 9), altura = Num(-100000, 100000, 100), folga = Num(0, 1000, 6), ponte = Num(0, 1000, 6);
        readonly CheckBox inverso = new CheckBox { Text = "Sentido inverso (horário visto da ponta do eixo)", AutoSize = true }, centralAlt = new CheckBox { Text = "Centralizar na altura", AutoSize = true, Checked = true };
        readonly Label calculado = new Label { AutoSize = true, ForeColor = Color.FromArgb(30, 90, 170), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
        readonly TextBox resumo = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = new Font("Consolas", 9f) };
        readonly Button aplicar = new Button { Text = "Aplicar furos", AutoSize = true, Enabled = false }, cancelar = new Button { Text = "Cancelar (não altera nada)", AutoSize = true, DialogResult = DialogResult.Cancel };
        readonly Button pontos = new Button { Text = "Indicar linha no modelo…", AutoSize = true }, meioPasso = new Button { Text = "Começar a meio passo da emenda", AutoSize = true }, tabela = new Button { Text = "Tabela de coordenadas", AutoSize = true };
        readonly Panel previa = new DuploBuffer { Dock = DockStyle.Fill, BackColor = Color.White };
        bool montando = true;

        sealed class DuploBuffer : Panel { public DuploBuffer() { DoubleBuffered = true; ResizeRedraw = true; } }
        static NumericUpDown Num(decimal min, decimal max, decimal v, int casas = 2) => new NumericUpDown { Minimum = min, Maximum = max, Value = v, DecimalPlaces = casas, Width = 95, ThousandsSeparator = false };
        static ComboBox Combo() => new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };

        /// <param name="descricaoAlvo">texto da chapa selecionada (handle, tipo, espessura, dimensões)</param>
        /// <param name="planejar">cálculo puro do plano (sem escrita)</param>
        public JanelaFurosSerie(string descricaoAlvo, bool ehVirola, double espessura, Func<Pedido, Plano> planejar, ModeloVirola modelo = null, Pedido inicial = null)
        {
            this.planejar = planejar; this.modelo = modelo; virola = ehVirola;
            Text = "AS RM 1.1 — Furos em série"; Width = 1280; Height = 820; StartPosition = FormStartPosition.CenterParent; Font = new Font("Segoe UI", 9f);
            MinimizeBox = false; AcceptButton = null; CancelButton = cancelar;
            orientacao.Items.AddRange(ehVirola ? new object[] { "Circunferencial (ao longo da volta)", "Axial (paralelo ao eixo)", "Ângulo livre" } : new object[] { "Ao longo da linha", "Transversal à linha", "Ângulo livre" });
            direcao.Items.AddRange(new object[] { "Paralela ao lado maior", "Paralela ao lado menor", "Ângulo em relação ao lado maior", "Pontos indicados no modelo" });
            referencia.Items.AddRange(new object[] { "Emenda (ou início do arco)", "Eixo X global (vista no sentido do eixo)" });
            orientacao.SelectedIndex = 0; direcao.SelectedIndex = 0; referencia.SelectedIndex = 0;
            decimal e = (decimal)Math.Max(0, Math.Round(espessura, 2)); folga.Value = Math.Min(folga.Maximum, e); ponte.Value = Math.Min(ponte.Maximum, e);

            var esquerda = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(8) };
            esquerda.Controls.Add(Grupo("1. Chapa selecionada", new Label { Text = descricaoAlvo, AutoSize = true, MaximumSize = new Size(470, 0) }));
            esquerda.Controls.Add(Grupo("2. Furo passante (atravessa só a espessura da chapa)",
                Linha(redondo, oblongo),
                Linha(Rot("Diâmetro / largura (mm)"), diametro),
                Linha(Rot("Oblongo: comprimento ponta a ponta (mm)"), compOblongo),
                Linha(Rot("Orientação do oblongo"), orientacao),
                Linha(Rot("Ângulo do oblongo (°)"), angOblongo)));
            if (!ehVirola)
                esquerda.Controls.Add(Grupo("3. Quantidade e espaçamento",
                    Linha(Rot("Quantidade de furos (N)"), quantidade),
                    porComprimento, Linha(Rot("Comprimento total L (mm)"), comprimento),
                    porPasso, Linha(Rot("Passo (mm)"), passo), calculado));
            else
                esquerda.Controls.Add(Grupo("3. Quantidade e distribuição na virola",
                    Linha(Rot("Quantidade de furos (N)"), quantidade), volta, arco,
                    Linha(Rot("Arco do 1º ao último centro"), arcoValor, arcoGraus, arcoMm), calculado));
            if (!ehVirola)
                esquerda.Controls.Add(Grupo("4. Posição da linha na chapa",
                    Linha(Rot("Direção da linha"), direcao), Linha(Rot("Ângulo da linha (°)"), angLinha),
                    centralComp, Linha(Rot("Margem: borda até o 1º centro (mm)"), margem),
                    centralLarg, Linha(Rot("Distância da aresta de referência à linha (mm)"), distAresta), pontos));
            else
                esquerda.Controls.Add(Grupo("4. Início, sentido e altura",
                    Linha(Rot("Referência do ângulo"), referencia), Linha(Rot("Ângulo do 1º furo (°)"), angInicial), meioPasso, inverso,
                    centralAlt, Linha(Rot("Altura do centro a partir da base (mm)"), altura)));
            esquerda.Controls.Add(Grupo("5. Limites geométricos (não é verificação estrutural)",
                Linha(Rot("Folga mínima furo–borda/emenda (mm)"), folga), Linha(Rot("Ponte mínima entre furos (mm)"), ponte)));

            var botoes = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
            botoes.Controls.AddRange(new Control[] { aplicar, cancelar, tabela });
            var direita = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 480 };
            direita.Panel1.Controls.Add(previa); direita.Panel2.Controls.Add(resumo);
            var divisao = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 500, FixedPanel = FixedPanel.Panel1 };
            divisao.Panel1.Controls.Add(esquerda); divisao.Panel2.Controls.Add(direita);
            Controls.Add(divisao); Controls.Add(botoes);
            // A posição definida antes de o formulário receber seu tamanho final pode ser
            // reduzida pelo layout/DPI do Windows. Reposicione depois que a janela abrir.
            Shown += (s, a) => {
                int disponivel = divisao.ClientSize.Width - divisao.SplitterWidth;
                if (disponivel >= divisao.Panel1MinSize + divisao.Panel2MinSize)
                    divisao.SplitterDistance = Math.Max(divisao.Panel1MinSize, Math.Min(disponivel - divisao.Panel2MinSize, disponivel / 2));
            };

            dicas.SetToolTip(comprimento, "Distância entre o CENTRO do primeiro e o CENTRO do último furo. Passo = L/(N-1).");
            dicas.SetToolTip(passo, "Distância entre centros consecutivos. L = passo × (N-1).");
            dicas.SetToolTip(volta, "N furos igualmente espaçados na volta: 20 furos = 18°. O furo N+1 seria o 1º; ele não é repetido.");
            dicas.SetToolTip(arco, "O 1º e o último furo ficam nos extremos do arco; há N-1 intervalos.");
            dicas.SetToolTip(folga, "Distância mínima entre a borda do furo e a borda da chapa ou a emenda. Padrão = espessura.");
            dicas.SetToolTip(meioPasso, "Ângulo inicial = metade do passo: nenhum furo cai sobre a solda da emenda.");

            previa.Paint += (s, a) => PreviaFuros.Desenhar(a.Graphics, previa.ClientRectangle, Plano, modelo);
            aplicar.Click += (s, a) => { if (Plano != null && Plano.Ok) { DialogResult = DialogResult.OK; Close(); } };
            pontos.Click += (s, a) => { Pedido = Ler(); Pedido.Direcao = DirecaoReta.Pontos; DialogResult = DialogResult.Retry; Close(); };
            meioPasso.Click += (s, a) => { angInicial.Value = (decimal)Math.Round(180.0 / Math.Max(1, (int)quantidade.Value), 4); };
            tabela.Click += (s, a) => { if (Plano != null) MessageBox.Show(this, Plano.Tabela(), "Coordenadas dos centros", MessageBoxButtons.OK, MessageBoxIcon.Information); };
            foreach (Control c in Todos(this))
            {
                if (c is NumericUpDown n) n.ValueChanged += (s, a) => Recalcular();
                else if (c is RadioButton r) r.CheckedChanged += (s, a) => Recalcular();
                else if (c is CheckBox k) k.CheckedChanged += (s, a) => Recalcular();
                else if (c is ComboBox b) b.SelectedIndexChanged += (s, a) => Recalcular();
            }
            if (inicial != null) Carregar(inicial);
            montando = false; Recalcular();
        }

        static System.Collections.Generic.IEnumerable<Control> Todos(Control c) { foreach (Control x in c.Controls) { yield return x; foreach (var y in Todos(x)) yield return y; } }
        static Label Rot(string t) => new Label { Text = t, AutoSize = false, Width = 250, TextAlign = ContentAlignment.MiddleLeft, Height = 24 };
        static FlowLayoutPanel Linha(params Control[] c) { var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) }; p.Controls.AddRange(c); return p; }
        static GroupBox Grupo(string titulo, params Control[] c)
        {
            var g = new GroupBox { Text = titulo, AutoSize = true, Width = 470, Padding = new Padding(8) };
            var f = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false }; f.Controls.AddRange(c); g.Controls.Add(f); return g;
        }

        void Carregar(Pedido p)
        {
            redondo.Checked = p.Forma == Forma.Redondo; oblongo.Checked = p.Forma == Forma.Oblongo;
            Set(diametro, p.Diametro); Set(compOblongo, p.ComprimentoOblongo); orientacao.SelectedIndex = (int)p.Orientacao; Set(angOblongo, p.AnguloOblongo);
            Set(quantidade, p.Quantidade); porComprimento.Checked = p.Distribuicao == Distribuicao.ComprimentoTotal; porPasso.Checked = !porComprimento.Checked;
            Set(comprimento, p.ComprimentoTotal); Set(passo, p.Passo); direcao.SelectedIndex = (int)p.Direcao; Set(angLinha, p.AnguloLinha);
            centralComp.Checked = p.CentralizarComprimento; Set(margem, p.MargemInicial); centralLarg.Checked = p.CentralizarLargura; Set(distAresta, p.DistanciaAresta);
            volta.Checked = p.ModoVirola == ModoVirola.VoltaCompleta; arco.Checked = !volta.Checked; arcoMm.Checked = p.ArcoPorComprimento; arcoGraus.Checked = !p.ArcoPorComprimento;
            Set(arcoValor, p.ArcoPorComprimento ? p.ArcoComprimento : p.ArcoGraus); referencia.SelectedIndex = (int)p.Referencia; Set(angInicial, p.AnguloInicial);
            inverso.Checked = p.SentidoInverso; centralAlt.Checked = p.CentralizarAltura; Set(altura, p.Altura);
            if (p.FolgaBorda >= 0) Set(folga, p.FolgaBorda); if (p.PonteMinima >= 0) Set(ponte, p.PonteMinima);
            Pedido = p;
        }
        static void Set(NumericUpDown n, double v) { if (!double.IsNaN(v)) n.Value = Math.Max(n.Minimum, Math.Min(n.Maximum, (decimal)v)); }

        Pedido Ler()
        {
            var p = Pedido?.Copia() ?? new Pedido();
            p.Alvo = virola ? Alvo.Virola : Alvo.ChapaReta; p.Forma = oblongo.Checked ? Forma.Oblongo : Forma.Redondo;
            p.Diametro = (double)diametro.Value; p.ComprimentoOblongo = (double)compOblongo.Value; p.Orientacao = (OrientacaoOblongo)Math.Max(0, orientacao.SelectedIndex); p.AnguloOblongo = (double)angOblongo.Value;
            p.Quantidade = (int)quantidade.Value; p.Distribuicao = porPasso.Checked ? Distribuicao.Passo : Distribuicao.ComprimentoTotal;
            p.ComprimentoTotal = (double)comprimento.Value; p.Passo = (double)passo.Value;
            if (p.Direcao != DirecaoReta.Pontos || direcao.SelectedIndex != (int)DirecaoReta.Pontos) p.Direcao = (DirecaoReta)Math.Max(0, direcao.SelectedIndex);
            p.AnguloLinha = (double)angLinha.Value; p.CentralizarComprimento = centralComp.Checked; p.MargemInicial = (double)margem.Value;
            p.CentralizarLargura = centralLarg.Checked; p.DistanciaAresta = (double)distAresta.Value;
            p.ModoVirola = arco.Checked ? ModoVirola.Arco : ModoVirola.VoltaCompleta; p.ArcoPorComprimento = arcoMm.Checked;
            if (arcoMm.Checked) p.ArcoComprimento = (double)arcoValor.Value; else p.ArcoGraus = (double)arcoValor.Value;
            p.Referencia = (ReferenciaVirola)Math.Max(0, referencia.SelectedIndex); p.AnguloInicial = (double)angInicial.Value; p.SentidoInverso = inverso.Checked;
            p.CentralizarAltura = centralAlt.Checked; p.Altura = (double)altura.Value; p.FolgaBorda = (double)folga.Value; p.PonteMinima = (double)ponte.Value;
            return p;
        }

        void Recalcular()
        {
            if (montando) return;
            bool ob = oblongo.Checked; compOblongo.Enabled = ob; orientacao.Enabled = ob; angOblongo.Enabled = ob && orientacao.SelectedIndex == 2;
            comprimento.Enabled = porComprimento.Checked; passo.Enabled = porPasso.Checked;
            angLinha.Enabled = direcao.SelectedIndex == 2; bool porPontos = direcao.SelectedIndex == 3;
            centralComp.Enabled = centralLarg.Enabled = !porPontos; margem.Enabled = !porPontos && !centralComp.Checked; distAresta.Enabled = !porPontos && !centralLarg.Checked;
            arcoValor.Enabled = arcoGraus.Enabled = arcoMm.Enabled = arco.Checked; altura.Enabled = !centralAlt.Checked;
            Pedido = Ler();
            try { Plano = planejar(Pedido); } catch (Exception ex) { Plano = new Plano { Alvo = Pedido.Alvo }; Plano.Erros.Add("Falha no cálculo: " + ex.Message); }
            var ci = CultureInfo.GetCultureInfo("pt-BR");
            calculado.Text = Pedido.Quantidade == 1 ? "N = 1: um furo (comprimento e passo não se aplicam)" :
                virola ? string.Format(ci, "Passo {0:0.###}° = {1:0.###} mm no desenvolvimento | corda {2:0.###} mm", Plano.PassoAngularGraus, Plano.Passo, Plano.CordaEntreCentros) :
                porComprimento.Checked ? string.Format(ci, "Passo calculado = L/(N-1) = {0:0.###} mm", Plano.Passo) : string.Format(ci, "Comprimento total calculado = passo×(N-1) = {0:0.###} mm", Plano.Comprimento);
            resumo.Text = Plano.Resumo();
            aplicar.Enabled = Plano.Ok; aplicar.Text = Plano.Ok ? "Aplicar " + Plano.Furos.Count + " furo(s)" : "Aplicar (corrija os erros)";
            previa.Invalidate();
        }
    }
}
