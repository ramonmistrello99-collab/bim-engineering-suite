using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using PAGold.Comum;

namespace PAGold.RevitTools
{
    static partial class Nucleo
    {

        // ===================== EXPORTAR PLANO PARA O AS =====================
        static string N2(double v) => Math.Round(v, 2).ToString("0.##", CI);
        static string Pt(XYZ p) => "[" + N2(p.X * PE) + ", " + N2(p.Y * PE) + ", " + N2(p.Z * PE) + "]";
        static string Js(string s) => Exportacao.Texto(s);
        static double Mm(FamilyInstance fi, string nome) { var p = fi.LookupParameter(nome); return p == null ? double.NaN : p.AsDouble() * PE; }
        // 21/10/2026: o AS lê o plano com System.Text.Json - um "NaN" (parâmetro ausente, longarina sem geometria) recusava o
        // arquivo INTEIRO. Valor que não é número vira erro com o dono e o parâmetro, e o plano não é gravado.
        static string Num(double v, string dono, string oque, List<string> erros)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) { erros.Add(dono + ": " + oque + " sem valor numérico"); return "0"; }
            return N2(v);
        }

        // Retorna null e NÃO grava quando há erros: plano parcial faria o PAGPLANO pular painéis ou apagar corrimãos de escada
        // que ficaram de fora (ele remove os PAGCE do Revit que não vieram no plano).
        public static string Exporta(Document doc, List<FamilyInstance> paineis, string arq, out int nPain, out int nEsc, out List<string> erros)
            => Exporta(doc, paineis, arq, out nPain, out nEsc, out _, out erros);
        public static string Exporta(Document doc, List<FamilyInstance> paineis, string arq, out int nPain, out int nEsc, out int nCh, out List<string> erros)
        {
            string r = Exporta(doc, paineis, arq, out nPain, out int nCorr, out int nMar, out nCh, out erros);
            nEsc = nCorr + nMar;
            return r;
        }
        /// <summary>29/10/2026 (ensaio, item 8): corrimãos de escada (nCorr) e escadas marinheiro (nMar) contados separados; antes
        /// os dois saíam juntos como "escada(s)".</summary>
        public static string Exporta(Document doc, List<FamilyInstance> paineis, string arq, out int nPain, out int nCorr, out int nMar, out int nCh, out List<string> erros)
        {
            erros = new List<string>();
            var lp = new List<string>();
            foreach (var fi in paineis)
            {
                string marca = fi.LookupParameter("PAG_Painel_Marca")?.AsString();
                string dono = "painel " + (string.IsNullOrEmpty(marca) ? "id " + fi.Id : marca);
                var lc = (fi.Location as LocationCurve).Curve;
                double off = fi.get_Parameter(BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM)?.AsDouble() ?? 0.0;
                XYZ a = lc.GetEndPoint(0) + new XYZ(0, 0, off), b = lc.GetEndPoint(1) + new XYZ(0, 0, off);
                XYZ fora = Fora(fi); fora = new XYZ(fora.X, fora.Y, 0).Normalize();
                var bal = new List<string>();
                for (int k = 1; k <= 5; k++)
                {
                    bool vis = k <= 2 || (fi.LookupParameter("PAG_Balaustre_" + k + "_Visivel")?.AsInteger() ?? 0) == 1;
                    if (vis) bal.Add(Num(Mm(fi, "PAG_Balaustre_" + k + "_X"), dono, "PAG_Balaustre_" + k + "_X", erros));
                }
                lp.Add("    { \"id\": " + Js(fi.UniqueId) + ", \"marca\": " + Js(marca) + ", \"ini\": " + Pt(a) + ", \"fim\": " + Pt(b)
                    + ", \"fora\": [" + N2(fora.X) + ", " + N2(fora.Y) + ", 0], \"tpiso\": " + Num(Mm(fi, "PAG_Piso_Espessura"), dono, "PAG_Piso_Espessura", erros) + ", \"viga\": " + Js(fi.LookupParameter("PAG_Viga_Perfil")?.AsString())
                    + ", \"ponta\": " + N2(Ponta(fi)) + ", \"ch01\": " + Num(Mm(fi, "PAG_CH01_Largura"), dono, "PAG_CH01_Largura", erros) + ", \"ch01_topo\": " + Num(Mm(fi, "PAG_CH01_Topo"), dono, "PAG_CH01_Topo", erros) + ", \"comprimento\": " + N2(a.DistanceTo(b) * PE)
                    + ", \"balaustres\": [" + string.Join(", ", bal) + "] }");
            }
            // escadas: longarinas que já têm o corrimão gerado (DirectShape "PAGCE:<UniqueId>")
            // 21/10/2026: antes a escada sem longarina/par era pulada em silêncio e o PAGPLANO apagava o corrimão dela no AS.
            var le = new List<string>();
            var todas = Longarinas(doc);
            foreach (var ds in new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Cast<DirectShape>().Where(x => (x.ApplicationDataId ?? "").StartsWith("PAGCE:")))
            {
                var lg = doc.GetElement(ds.ApplicationDataId.Substring(6)) as FamilyInstance;
                if (lg == null) { erros.Add("corrimão de escada id " + ds.Id + ": a longarina dele não existe mais - rode \"Atualizar escadas\" (passa para a longarina nova) ou apague este corrimão"); continue; }
                var ll = (lg.Location as LocationCurve)?.Curve as Line;
                if (ll == null) { erros.Add("longarina " + lg.Id + ": não é mais uma viga reta - refaça o corrimão ou apague-o"); continue; }
                XYZ fora = Fora(lg, todas);
                if (fora == null) { erros.Add("longarina " + lg.Id + ": não achei a outra longarina da escada (paralela, de 100 mm a 3 m) para saber o lado de fora - confira o modelo antes de exportar"); continue; }
                string com = ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "";
                // topo da longarina no pé (s = 0) e estações dos balaústres - para conferência/teste no AS
                XYZ e0 = ll.GetEndPoint(0), e1 = ll.GetEndPoint(1), lo = e0.Z <= e1.Z ? e0 : e1, hi = e0.Z <= e1.Z ? e1 : e0;
                XYZ Dh = new XYZ(hi.X - lo.X, hi.Y - lo.Y, 0); double Lh = Dh.GetLength() * PE; Dh = Dh.Normalize();
                double th = Math.Atan2((hi.Z - lo.Z) * PE, Lh), ct = Math.Cos(th);
                XYZ upP = (Dh * -Math.Sin(th) + XYZ.BasisZ * ct).Normalize();
                var pts = Solidos(lg).SelectMany(s => s.Edges.Cast<Edge>().SelectMany(ed => ed.Tessellate())).ToList();
                double topoLo = double.NaN;
                if (pts.Count > 0) { XYZ pt = pts.OrderByDescending(p => (p - lo).DotProduct(upP)).First(); topoLo = pt.Z * PE - (pt - lo).DotProduct(Dh) * PE * Math.Tan(th); }
                var cs = CorrimaoEscada.Balaustres(Lh, ct).Select(N2);   // as estações do GeraEscada e do AS (Comum); o plano grava 2 casas
                le.Add("    { \"id\": " + Js(lg.UniqueId) + ", \"tipo\": " + Js(lg.Symbol.Name) + ", \"p1\": " + Pt(ll.GetEndPoint(0)) + ", \"p2\": " + Pt(ll.GetEndPoint(1))
                    + ", \"fora\": [" + N2(fora.X) + ", " + N2(fora.Y) + ", 0], \"modo\": " + (com.Contains("topo da longarina") ? "0" : "1")
                    + ", \"topo_lo\": " + Num(topoLo, "longarina " + lg.Id, "topo (sem geometria lida)", erros) + ", \"balaustres\": [" + string.Join(", ", cs) + "] }");
            }
            // chapas de caldeiraria (cone 070, virolas, anéis) para o botão "Chapas do Revit" do AS RM 1.1
            var lch = Chapas.Json(doc, erros);
            // escadas marinheiro (PRJ0001 + conferência NR-12) para o botão "Escada marinheiro" do AS RM 1.1
            var lem = Marinheiro.Json(doc, erros);
            nPain = lp.Count; nCorr = le.Count; nMar = lem.Count; nCh = lch.Count; int nEsc = nCorr + nMar;
            if (erros.Count > 0) return null;
            string vazio = Exportacao.ConteudoVazio(nPain, nEsc, nCh);
            if (vazio != null) { erros.Add(vazio); return null; }
            // 26/10/2026 (AS RM 1.1.1): "origem" identifica o projeto do Revit; no AS, plano de outro projeto não apaga corrimãos.
            string origem = Exportacao.Origem(doc.ProjectInformation?.UniqueId ?? "", doc.Title, doc.PathName, paineis.Count < Paineis(doc).Count);
            string json = "{\n  \"projeto\": " + Js(doc.Title) + ",\n  \"origem\": " + origem + ",\n  \"data\": " + Js(DateTime.Now.ToString("yyyy-MM-dd HH:mm")) + ",\n  \"paineis\": [\n" + string.Join(",\n", lp)
                + "\n  ],\n  \"escadas\": [\n" + string.Join(",\n", le) + "\n  ],\n  \"chapas\": [\n" + string.Join(",\n", lch) + "\n  ],\n  \"marinheiros\": [\n" + string.Join(",\n", lem) + "\n  ]\n}\n";
            Exportacao.GravaPlano(arq, json);
            return arq;
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class CmdExportarPlano : IExternalCommand
    {
        const string T = "Exportar para o AS";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els)
            => Ui.Executa(T, "Nenhum plano foi gravado; o arquivo anterior (se houver) continua como estava. Confira o projeto e exporte de novo.", () => Corpo(c));
        static Result Corpo(ExternalCommandData c)
        {
            var uidoc = c.Application.ActiveUIDocument; var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) { Ui.Aviso(T, "Abra um projeto."); return Result.Cancelled; }
            var todosPaineis = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Where(Nucleo.EhPainel).Cast<FamilyInstance>().ToList();
            var paineis = uidoc.Selection.GetElementIds().Select(doc.GetElement).Where(Nucleo.EhPainel).Cast<FamilyInstance>().ToList();
            bool soSelecionados = paineis.Count > 0;
            if (!soSelecionados) paineis = todosPaineis;
            // 29/10/2026 (ensaio, item 3): o diálogo abria em Plugins\RVT_RM\planos (pasta do código do plugin); agora abre na pasta do
            // .rvt (projeto nunca salvo: Documentos), com o nome "<Título>_plano.json"
            var dlg = new Microsoft.Win32.SaveFileDialog { Title = Mensagens.TituloJanela("Exportar plano para o AS RM 1.1"), Filter = "Plano PAG (*.json)|*.json", FileName = Mensagens.NomePlano(doc.Title),
                InitialDirectory = Mensagens.PastaInicialPlano(doc.PathName, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)) };
            if (dlg.ShowDialog() != true) return Result.Cancelled;
            try
            {
                if (Nucleo.Exporta(doc, paineis, dlg.FileName, out int np, out int ncorr, out int nmar, out int nc, out var erros) == null)
                {
                    // 29/10/2026 (ensaio, item 2): a própria janela basta; Failed com message faria o Revit repetir a mensagem
                    Ui.Relatorio(T, "Plano NÃO gravado: " + erros.Count + " problema(s). O arquivo anterior (se houver) continua como estava.", erros);
                    return Result.Cancelled;
                }
                // 29/10/2026 (ensaio, item 8): com painéis selecionados, diz que só eles foram (de quantos no projeto)
                Ui.Aviso(T, Mensagens.ResumoExportacao(np, soSelecionados, todosPaineis.Count, ncorr, nmar, nc, dlg.FileName));
            }
            catch (Exception ex)
            {
                Ui.Relatorio(T, "Plano NÃO gravado. Confira o problema antes de exportar novamente.", new[] { ex.Message });
                return Result.Cancelled;
            }
            return Result.Succeeded;
        }
    }
}
