using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace PAGold.RevitTools
{
    /// <summary>26/10/2026: botão "Furos em série" - edita PAG_FurosSerie de UMA chapa PAG_Chapa_Virola / PAG_Chapa_Perfil.
    /// Cancelar/fechar não grava. Só grava com todas as séries válidas para a geometria ATUAL (mesma validação usada pela
    /// geometria do Revit e pela exportação). Outras formas e famílias antigas: mensagem e nada é alterado.</summary>
    [Transaction(TransactionMode.Manual)]
    public class CmdChapasFurosSerie : IExternalCommand
    {
        const string T = "Furos em série";   // TaskDialog: o Revit põe "RVT RM 1.1 - " na frente (Mensagens.Titulo)
        const string SELECIONE = "Selecione a chapa (PAG_Chapa_Virola ou PAG_Chapa_Perfil) e clique de novo em 'Furos em série'.";
        static FamilyInstance ChapaSelecionada(Document doc, Element elemento)
        {
            return Chapas.ChapaDaSelecao(doc, elemento);
        }
        sealed class FiltroChapa : Autodesk.Revit.UI.Selection.ISelectionFilter
        {
            readonly Document doc;
            public FiltroChapa(Document d) { doc = d; }
            public bool AllowElement(Element e) => ChapaSelecionada(doc, e) != null;
            public bool AllowReference(Reference r, XYZ p) => false;
        }
        sealed class DonoRevit : WF.IWin32Window
        {
            public IntPtr Handle { get; }
            public DonoRevit(IntPtr handle) { Handle = handle; }
        }
        // 29/10/2026 (ensaio, item 1): sem seleção, a escolha na tela falhou e a exceção escapava ("Falha de comando para comando externo")
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements) => Ui.Executa(T, SELECIONE, () => Corpo(data));
        static Result Corpo(ExternalCommandData data)
        {
            var uidoc = data.Application.ActiveUIDocument;
            if (uidoc == null) { Ui.Aviso(T, "Abra um projeto e selecione uma chapa antes de criar os furos."); return Result.Cancelled; }
            var doc = uidoc.Document;
            var chapas = uidoc.Selection.GetElementIds().Select(id => ChapaSelecionada(doc, doc.GetElement(id)))
                .Where(fi => fi != null).GroupBy(fi => fi.UniqueId).Select(g => g.First()).ToList();
            if (chapas.Count == 0)
            {
                try
                {
                    var escolhido = uidoc.Selection.PickObject(Autodesk.Revit.UI.Selection.ObjectType.Element,
                        new FiltroChapa(doc), "Clique na chapa ou virola para distribuir os furos. Esc cancela.");
                    var origem = ChapaSelecionada(doc, doc.GetElement(escolhido.ElementId));
                    if (origem != null) chapas.Add(origem);
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                catch (Exception ex) { Ui.Aviso(T, Mensagens.FalhaEscolha("na chapa", SELECIONE, ex.Message)); return Result.Cancelled; }
            }
            if (chapas.Count != 1) { TaskDialog.Show(T, "Selecione UMA chapa PAG_Chapa_* (virola ou perfil/chapa plana) e clique de novo.\nNada foi alterado."); return Result.Cancelled; }
            var fi = chapas[0];
            var p = fi.LookupParameter("PAG_FurosSerie");
            if (p == null || p.StorageType != StorageType.String || p.IsReadOnly)
            { TaskDialog.Show(T, "Esta chapa usa uma família antiga, sem o parâmetro PAG_FurosSerie.\nClique em 'Família de chapas' para recarregar as famílias (versão " + Chapas.VERSAO + ") e tente de novo.\nNada foi alterado."); return Result.Cancelled; }
            var g = Chapas.GeoSerie(fi, out string motivo);
            if (g == null) { TaskDialog.Show(T, "Furos em série indisponíveis nesta chapa: " + motivo + ".\nNada foi alterado."); return Result.Cancelled; }
            string antes = (p.AsString() ?? "").Trim();
            List<FurosSerie.Serie> lista;
            try { lista = FurosSerie.Le(antes); }
            catch (FormatException ex) { TaskDialog.Show(T, ex.Message + "\nCorrija ou apague o texto de PAG_FurosSerie nas propriedades da chapa."); return Result.Cancelled; }
            string depois;
            using (var j = new JanelaFurosSerie(lista, g, fi.Symbol.FamilyName + " id " + fi.Id))
            {
                if (j.ShowDialog(new DonoRevit(data.Application.MainWindowHandle)) != WF.DialogResult.OK || j.Resultado == null) return Result.Cancelled;   // Cancelar: nada gravado
                depois = j.Resultado;
            }
            // 29/10/2026 (ensaio, item 5): "Concluir e aplicar" sem mudança fechava calado; agora diz que nada mudou
            if (depois == antes) { Ui.Aviso(T, Mensagens.FUROS_SERIE_SEM_MUDANCA); return Result.Cancelled; }
            using (var tx = new Transaction(doc, "Furos em série"))
            {
                tx.Start();
                try
                {
                    if (!p.Set(depois)) throw new InvalidOperationException("O parâmetro da chapa não aceitou a alteração.");
                    doc.Regenerate();
                    Chapas.Atualiza(doc, fi);
                }
                catch (Exception ex)
                {
                    tx.RollBack();
                    TaskDialog.Show(T, "Não foi possível concluir os furos. A alteração foi desfeita.\n" + ex.Message);
                    return Result.Cancelled;   // a janela acima basta (Failed faria o Revit repetir)
                }
                if (tx.Commit() != TransactionStatus.Committed) { TaskDialog.Show(T, "O Revit não confirmou a alteração; PAG_FurosSerie ficou como estava."); return Result.Cancelled; }
            }
            int n = 0; try { n = FurosSerie.Expande(FurosSerie.Le(depois), g, new List<string>()).Count; } catch { }
            TaskDialog.Show(T, depois == "" ? "Séries removidas desta chapa (furos de tubo de PAG_Furos não mudam)."
                : "Concluído: " + n + " furo(s). A forma da chapa foi atualizada. 'Exportar para o AS' leva estes furos no plano.\nFuros feitos só no AS não voltam para o Revit.");
            return Result.Succeeded;
        }
    }

    sealed class PreviaFurosSerie : WF.Control
    {
        FurosSerie.Geo geo; IList<FurosSerie.Serie> series; IList<FurosSerie.FuroLocal> furos;
        bool invalida; int selecionada;
        public PreviaFurosSerie() { DoubleBuffered = true; BackColor = SD.Color.White; }
        public void Atualiza(FurosSerie.Geo g, IList<FurosSerie.Serie> s, IList<FurosSerie.FuroLocal> f, bool erro, int indice)
        { geo = g; series = s; furos = f; invalida = erro; selecionada = indice; Invalidate(); }
        protected override void OnPaint(WF.PaintEventArgs e)
        {
            base.OnPaint(e);
            var gr = e.Graphics; gr.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
            gr.DrawString("PRÉVIA · centros e aberturas na fibra média", Font, SD.Brushes.DimGray, 12, 10);
            if (geo == null || series == null || series.Count == 0)
            { gr.DrawString("Clique em + Nova série para começar.", Font, SD.Brushes.DimGray, 12, 50); return; }
            if (invalida)
            { gr.DrawString("Corrija os valores indicados abaixo.\nA prévia e a aplicação estão bloqueadas.", Font, SD.Brushes.Firebrick, 12, 60); return; }
            bool anel = geo.Tipo == "anel";
            int lado = selecionada >= 0 ? series[selecionada].Lado : 1;
            double largura, altura, tx = 0, tz = 0; double[] origem = null;
            if (anel) { largura = geo.R * geo.Abertura * Math.PI / 180; altura = geo.Alt; }
            else
            {
                if (geo.Pts == null || lado < 1 || lado >= geo.Pts.Count) return;
                origem = geo.Pts[lado - 1]; var fim = geo.Pts[lado];
                tx = fim[0] - origem[0]; tz = fim[1] - origem[1]; altura = Math.Sqrt(tx * tx + tz * tz);
                if (altura <= 0) return; tx /= altura; tz /= altura; largura = geo.Comp;
            }
            if (!(largura > 0 && altura > 0)) return;
            float escala = (float)Math.Min((Width - 60) / largura, (Height - 105) / altura);
            float w = (float)largura * escala, h = (float)altura * escala;
            float x0 = (Width - w) / 2, y0 = 55 + (Height - 105 - h) / 2;
            using var borda = new SD.Pen(SD.Color.SlateGray, 1.5f);
            using var fundo = new SD.SolidBrush(SD.Color.FromArgb(235, 241, 248));
            gr.FillRectangle(fundo, x0, y0, w, h); gr.DrawRectangle(borda, x0, y0, w, h);
            foreach (var f in furos)
            {
                var s = series[f.Serie - 1]; if (!anel && s.Lado != lado) continue;
                double cx, cy;
                if (anel) { cx = geo.R * f.Pos * Math.PI / 180; cy = s.Z; }
                else
                {
                    cx = (f.P0[1] + f.P1[1]) / 2;
                    cy = ((f.P0[0] + f.P1[0]) / 2 - origem[0]) * tx + ((f.P0[2] + f.P1[2]) / 2 - origem[1]) * tz;
                }
                float px = x0 + (float)cx * escala, py = y0 + h - (float)cy * escala;
                float d = Math.Max(2, (float)f.D * escala), c = Math.Max(d, (float)f.C * escala);
                bool vertical = anel ? s.Orient == "axial" : s.Orient == "transv";
                using var contorno = new SD.Pen(f.Serie - 1 == selecionada ? SD.Color.RoyalBlue : SD.Color.DarkSlateGray, 1.4f);
                if (f.C <= 0) { gr.FillEllipse(SD.Brushes.White, px - d / 2, py - d / 2, d, d); gr.DrawEllipse(contorno, px - d / 2, py - d / 2, d, d); }
                else
                {
                    var estado = gr.Save(); gr.TranslateTransform(px, py); if (vertical) gr.RotateTransform(90);
                    using var path = new SD.Drawing2D.GraphicsPath();
                    path.AddArc(-c / 2, -d / 2, d, d, 90, 180); path.AddArc(c / 2 - d, -d / 2, d, d, 270, 180); path.CloseFigure();
                    gr.FillPath(SD.Brushes.White, path); gr.DrawPath(contorno, path); gr.Restore(estado);
                }
                if (furos.Count <= 40) gr.DrawString(f.Indice.ToString(), Font, SD.Brushes.MidnightBlue, px + d / 2 + 2, py - 8);
            }
            string legenda = anel ? "Virola aberta na prévia · emenda à esquerda" : "Lado " + lado + " · comprimento → / posição no lado ↑";
            gr.DrawString(legenda, Font, SD.Brushes.DimGray, 12, Height - 42);
            gr.DrawString(largura.ToString("0.##", CultureInfo.InvariantCulture) + " × " + altura.ToString("0.##", CultureInfo.InvariantCulture) + " mm · desenho esquemático", Font, SD.Brushes.DimGray, 12, Height - 24);
        }
    }

    sealed class JanelaFurosSerie : WF.Form
    {
        readonly List<FurosSerie.Serie> lista; readonly FurosSerie.Geo geo; readonly bool anel;
        readonly WF.ListBox lb = new WF.ListBox();
        readonly Dictionary<string, WF.Control> campos = new Dictionary<string, WF.Control>();
        readonly WF.TextBox resumo = new WF.TextBox();
        readonly WF.CheckBox porTotal = new WF.CheckBox();
        readonly WF.TextBox total = new WF.TextBox();
        readonly PreviaFurosSerie previa = new PreviaFurosSerie();
        readonly WF.Button ok = new WF.Button(), nova = new WF.Button(), remover = new WF.Button(), cancelar = new WF.Button();
        bool carregando; string erroCampo;
        public string Resultado { get; private set; }
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        double LadoLen(int k) { var a = geo.Pts[k - 1]; var b = geo.Pts[k]; return Math.Sqrt((b[0] - a[0]) * (b[0] - a[0]) + (b[1] - a[1]) * (b[1] - a[1])); }

        public JanelaFurosSerie(List<FurosSerie.Serie> atuais, FurosSerie.Geo g, string chapa)
        {
            lista = atuais.Select(s => s.Copia()).ToList(); geo = g; anel = g.Tipo == "anel";
            Text = "RVT RM 1.1 - Furos em série - " + chapa;
            FormBorderStyle = WF.FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = WF.FormStartPosition.CenterParent; ClientSize = new SD.Size(1040, 680); Font = new SD.Font("Segoe UI", 9f);
            DoubleBuffered = true; AutoScaleMode = WF.AutoScaleMode.Dpi;
            BackColor = SD.Color.FromArgb(245, 247, 250);
            var defs = new List<(string k, string rot, string[] op)>
            {
                ("forma", "Forma do furo", new[] { "redondo", "oblongo" }),
                ("d", "Ø do furo / largura do oblongo (mm)", null),
                ("c", "Comprimento total do oblongo (mm)", null),
                ("orient", anel ? "Oblongo: axial / circ (circunferencial)" : "Oblongo: long (comprimento) / transv (lado)", anel ? new[] { "axial", "circ" } : new[] { "long", "transv" }),
                ("n", "Quantidade de furos", null),
                ("modo", anel ? "Distribuição: volta (360°) / arco" : "Fileira: long (comprimento) / transv (lado)", anel ? new[] { "volta", "arco" } : new[] { "long", "transv" }),
                ("passo", anel ? "Passo em graus (volta: 0 = 360/N)" : "Passo centro a centro (mm)", null),
            };
            if (anel) { defs.Add(("a0", "1º furo: ângulo a partir da emenda (graus)", null)); defs.Add(("z", "Altura do centro, da borda de baixo (mm)", null)); }
            else { defs.Add(("lado", "Lado do perfil (1 = primeiro)", null)); defs.Add(("s", "1º centro: posição no comprimento (mm)", null)); defs.Add(("v", "1º centro: posição no lado, do início do lado (mm)", null)); }
            string forma = anel
                ? "Virola: raio médio " + geo.R.ToString("0.#", CI) + " mm, altura " + geo.Alt.ToString("0.#", CI) + " mm, abertura " + geo.Abertura.ToString("0.#", CI) + "°" + (geo.Fechado ? " (fechada; emenda em PAG_Ang0)" : " (arco; ângulos a partir do início)")
                : "Perfil/chapa plana: " + (geo.Pts.Count - 1) + " lado(s) [" + string.Join(", ", Enumerable.Range(1, geo.Pts.Count - 1).Select(k => LadoLen(k).ToString("0.#", CI))) + " mm na fibra média], comprimento " + geo.Comp.ToString("0.#", CI) + " mm";
            Controls.Add(new WF.Label { Left = 12, Top = 8, Width = 1016, Height = 50, Text = forma + "\n1. Adicione uma série   →   2. Ajuste e confira a prévia   →   3. Conclua para aplicar na chapa" });
            lb.SetBounds(12, 62, 500, 105); lb.HorizontalScrollbar = true; lb.SelectedIndexChanged += (s, e) => { if (!carregando) { Carrega(); Valida(); } };
            nova.Text = "+ Nova série"; nova.SetBounds(12, 178, 145, 30); nova.Click += (s, e) => { lista.Add(Padrao()); Lista(lista.Count - 1); };
            remover.Text = "Remover série"; remover.SetBounds(167, 178, 145, 30); remover.Click += (s, e) => { int i = lb.SelectedIndex; if (i >= 0) { lista.RemoveAt(i); erroCampo = null; Lista(Math.Min(i, lista.Count - 1)); } };
            Controls.Add(lb); Controls.Add(nova); Controls.Add(remover);
            previa.SetBounds(12, 220, 500, 290); Controls.Add(previa);
            int y = 62;
            foreach (var d in defs)
            {
                Controls.Add(new WF.Label { Text = d.rot, Left = 528, Top = y + 3, Width = 330, Height = 22 });
                WF.Control c;
                if (d.op != null) { var cb = new WF.ComboBox { DropDownStyle = WF.ComboBoxStyle.DropDownList }; cb.Items.AddRange(d.op); cb.SelectedIndexChanged += (s, e) => Edita(); c = cb; }
                else { var tb = new WF.TextBox(); tb.TextChanged += (s, e) => Edita(); c = tb; }
                c.SetBounds(868, y, 160, 24); campos[d.k] = c; Controls.Add(c); y += 32;
            }
            porTotal.Text = anel ? "Definir arco entre 1º e último centro (°)" : "Definir comprimento entre 1º e último centro (mm)";
            porTotal.SetBounds(528, y, 330, 42); total.SetBounds(868, y + 5, 160, 24);
            porTotal.CheckedChanged += (s, e) => { if (!carregando) { AjustaControles(); Edita(); } };
            total.TextChanged += (s, e) => Edita(); Controls.Add(porTotal); Controls.Add(total);
            resumo.Multiline = true; resumo.ReadOnly = true; resumo.ScrollBars = WF.ScrollBars.Vertical; resumo.SetBounds(12, 524, 1016, 100);
            ok.Text = "Concluir e aplicar"; ok.SetBounds(728, 638, 160, 30);
            ok.Click += (s, e) => { Valida(); if (!ok.Enabled) return; Resultado = FurosSerie.Texto(lista); DialogResult = WF.DialogResult.OK; Close(); };
            cancelar.Text = "Cancelar"; cancelar.SetBounds(900, 638, 128, 30); cancelar.DialogResult = WF.DialogResult.Cancel;
            Controls.Add(resumo); Controls.Add(ok); Controls.Add(cancelar); CancelButton = cancelar;
            Lista(lista.Count > 0 ? 0 : -1);
        }

        FurosSerie.Serie Padrao() => anel
            ? new FurosSerie.Serie { Forma = "redondo", D = 22, C = 0, Orient = "axial", N = 20, Modo = geo.Fechado ? "volta" : "arco", Passo = geo.Fechado ? 0 : 10, A0 = geo.Fechado ? 9 : 5, Z = Math.Round(geo.Alt / 2, 1) }
            : new FurosSerie.Serie { Forma = "redondo", D = 18, C = 0, Orient = "long", N = 3, Modo = "long", Passo = 100, Lado = 1, S = 50, V = Math.Round(LadoLen(1) / 2, 1) };

        void Lista(int sel)
        {
            carregando = true;
            lb.Items.Clear(); for (int i = 0; i < lista.Count; i++) lb.Items.Add((i + 1) + ") " + FurosSerie.Resumo(lista[i], geo));
            if (sel >= 0 && sel < lb.Items.Count) lb.SelectedIndex = sel;
            carregando = false;
            Carrega(); Valida();
        }

        void Carrega()
        {
            int i = lb.SelectedIndex; carregando = true;
            var v = i >= 0 && i < lista.Count ? FurosSerie.Campos(lista[i]) : null;
            foreach (var kv in campos)
            {
                kv.Value.Enabled = v != null;
                string x = v != null && v.TryGetValue(kv.Key, out var t) ? t : "";
                if (kv.Value is WF.ComboBox cb) cb.SelectedItem = cb.Items.Contains(x) ? x : null; else kv.Value.Text = x;
            }
            total.Text = v == null ? "" : (lista[i].Passo * Math.Max(0, lista[i].N - 1)).ToString("0.########", CI);
            carregando = false; remover.Enabled = v != null; erroCampo = null; AjustaControles();
        }

        void AjustaControles()
        {
            bool tem = lb.SelectedIndex >= 0;
            bool volta = anel && campos["modo"].Text == "volta";
            porTotal.Enabled = tem && !volta;
            total.Enabled = tem && !volta && porTotal.Checked;
            campos["passo"].Enabled = tem && !volta && !porTotal.Checked;
            bool oblongo = tem && campos["forma"].Text == "oblongo";
            campos["c"].Enabled = oblongo; campos["orient"].Enabled = oblongo;
        }

        void Edita()
        {
            if (carregando) return;
            int i = lb.SelectedIndex; if (i < 0 || i >= lista.Count) return;
            var antigos = FurosSerie.Campos(lista[i]);   // campos sem controle nesta forma (ex.: a0/z no perfil) mantêm o valor
            foreach (var kv in campos) antigos[kv.Key] = ((kv.Value as WF.ComboBox)?.SelectedItem as string ?? kv.Value.Text ?? "").Trim().Replace(',', '.');
            try
            {
                AjustaControles();
                if (anel && antigos["modo"] == "volta") antigos["passo"] = "0";
                else if (porTotal.Checked)
                {
                    if (!int.TryParse(antigos["n"], out int quantidade) || !double.TryParse(total.Text.Trim().Replace(',', '.'), NumberStyles.Float, CI, out double comprimento))
                        throw new FormatException("Informe quantidade inteira e comprimento total válido.");
                    antigos["passo"] = FurosSerie.PassoPorComprimento(quantidade, comprimento).ToString("R", CI);
                }
                var s = FurosSerie.Le(FurosSerie.ESQUEMA + "|" + string.Join(",", antigos.Select(kv => kv.Key + "=" + kv.Value)))[0];
                lista[i] = s; erroCampo = null;
                carregando = true; lb.Items[i] = (i + 1) + ") " + FurosSerie.Resumo(s, geo); if (lb.SelectedIndex != i) lb.SelectedIndex = i;
                campos["passo"].Text = s.Passo.ToString("0.########", CI);
                if (!porTotal.Checked) total.Text = (s.Passo * Math.Max(0, s.N - 1)).ToString("0.########", CI);
                carregando = false;
            }
            catch (FormatException ex) { erroCampo = "série " + (i + 1) + " (campos): " + ex.Message; }
            Valida();
        }

        void Valida()
        {
            var erros = new List<string>(); if (erroCampo != null) erros.Add(erroCampo);
            var fs = FurosSerie.Expande(lista, geo, erros);
            var sb = new System.Text.StringBuilder();
            if (erros.Count > 0) { sb.AppendLine("NÃO pode gravar - corrija:"); foreach (var x in erros) sb.AppendLine("  - " + x); }
            else if (lista.Count == 0) sb.AppendLine("Sem séries: gravar remove as séries desta chapa (furos de tubo de PAG_Furos não mudam).");
            else
            {
                sb.AppendLine("OK: " + fs.Count + " furo(s) em " + lista.Count + " série(s).");
                foreach (var grp in fs.GroupBy(f => f.Serie))
                    sb.AppendLine("série " + grp.Key + (anel ? " - ângulos a partir da emenda (°): " : " - posições na fileira (mm): ") + string.Join("; ", grp.Take(24).Select(f => f.Pos.ToString("0.##", CI))) + (grp.Count() > 24 ? "; ..." : ""));
            }
            resumo.Text = sb.ToString();
            ok.Enabled = erros.Count == 0;
            // Não permitir que mudar a seleção descarte silenciosamente um campo inválido.
            lb.Enabled = erroCampo == null; nova.Enabled = erroCampo == null;
            previa.Atualiza(geo, lista, fs, erros.Count > 0, lb.SelectedIndex);
        }
    }
}
