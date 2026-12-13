using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using WF = System.Windows.Forms;

namespace PAGold.RevitTools
{
    /// <summary>Faixa RVT RM 1.1 > Tubulação > "Tubulação p/ Plant 3D" (05/11/2026): lê a rede (tubos, conexões e acessórios de tubo,
    /// da seleção ou do projeto inteiro), grava o .json em Plugins\Ferramentas\Plant3D_PAG\saida\&lt;modelo&gt;\ e roda o conversor
    /// escolhido (Python), que grava um PCF por linha em ...\pcf_&lt;data&gt;\. SOMENTE LEITURA no Revit (sem Transaction).
    /// Formato do .json = o dos scripts de leitura usados no PRJ0001 e no PRJ0001 (Automação\Revit\Codigos_executados\2026-11-04_1120 e
    /// 2026-11-05_1430): 1º registro = origem {arquivo, titulo, modificado, lido}; depois um por elemento {id, cat, fam, tipo, part, tam,
    /// sis, marca, coment, desc, dn, od, len, con[{i, p[mm], d, dn, lig}]}.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class CmdTubulacaoPlant : IExternalCommand
    {
        const string T = "Tubulação p/ Plant 3D";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els) => Ui.Executa(T, "Abra o projeto da tubulação e clique de novo.", () => Corpo(c));

        static Result Corpo(ExternalCommandData c)
        {
            var uidoc = c.Application.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) { Ui.Aviso(T, Mensagens.TUBULACAO_SEM_PROJETO); return Result.Cancelled; }
            var sel = new HashSet<long>(uidoc.Selection.GetElementIds().Select(i => i.Value));
            var rede = RedeRevit.Le(doc, sel);
            int n = rede.Count - 1;
            if (n <= 0) { Ui.Aviso(T, Mensagens.TUBULACAO_VAZIA); return Result.Cancelled; }

            string ferr = TubulacaoPlant.PastaFerramentas(Nucleo.Raiz);
            string pasta = TubulacaoPlant.PastaSaida(ferr, doc.Title);
            Directory.CreateDirectory(pasta);
            string agora = DateTime.Now.ToString("yyyy-MM-dd_HHmm");
            string json = Path.Combine(pasta, "rede_revit_" + agora + ".json");
            File.WriteAllText(json, JsonSerializer.Serialize(rede), new UTF8Encoding(false));

            var conv = TubulacaoPlant.Conversores(ferr);
            var ids = new[] { TaskDialogCommandLinkId.CommandLink1, TaskDialogCommandLinkId.CommandLink2, TaskDialogCommandLinkId.CommandLink3 };
            var td = new TaskDialog(Mensagens.Titulo(T))
            {
                MainInstruction = Mensagens.TubulacaoLida(n, sel.Count > 0, doc.IsModified, json),
                MainContent = Mensagens.TUBULACAO_ESCOLHA,
                CommonButtons = TaskDialogCommonButtons.Cancel
            };
            for (int i = 0; i < Math.Min(conv.Count, ids.Length); i++) td.AddCommandLink(ids[i], conv[i].Nome, conv[i].Descricao);
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, Mensagens.TUBULACAO_SO_JSON, Mensagens.TUBULACAO_SO_JSON_DICA);
            var r = td.Show();
            int k = r == TaskDialogResult.CommandLink1 ? 0 : r == TaskDialogResult.CommandLink2 ? 1 : r == TaskDialogResult.CommandLink3 ? 2 : -1;
            if (k < 0 || k >= conv.Count) { AbrePasta(pasta); return Result.Succeeded; }

            string prefixo = PedeTexto(Mensagens.TUBULACAO_PREFIXO, Lembra("prefixo", "700-AUG"));
            if (prefixo == null) return Result.Succeeded;
            prefixo = prefixo.Trim().ToUpperInvariant();
            if (!TubulacaoPlant.PrefixoValido(prefixo)) { Ui.Aviso(T, Mensagens.TUBULACAO_PREFIXO_INVALIDO); return Result.Succeeded; }
            Lembra("prefixo", prefixo, gravar: true);

            string pcf = Path.Combine(pasta, "pcf_" + agora);
            var psi = new ProcessStartInfo(TubulacaoPlant.Python(Nucleo.Raiz), TubulacaoPlant.Argumentos(conv[k].Script, json, pcf, prefixo))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = ferr
            };
            psi.Environment["PYTHONIOENCODING"] = "utf-8";
            string saida, erro;
            int codigo;
            using (var p = Process.Start(psi))
            {
                var tOut = p.StandardOutput.ReadToEndAsync();
                var tErr = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(300000)) { try { p.Kill(); } catch { } }
                saida = tOut.Result; erro = tErr.Result;
                codigo = p.HasExited ? p.ExitCode : -1;
            }
            if (codigo != 0) { Ui.Aviso(T, Mensagens.TubulacaoConversorFalhou(codigo, erro + "\n" + saida)); AbrePasta(pasta); return Result.Succeeded; }
            int nPcf = Directory.Exists(pcf) ? Directory.GetFiles(pcf, "*.pcf").Length : 0;
            string rel = TubulacaoPlant.Relatorio(pcf);
            var linhas = rel != null ? TubulacaoPlant.ResumoRelatorio(File.ReadAllText(rel, Encoding.UTF8)) : new List<string> { saida };
            Ui.Relatorio(T, Mensagens.TubulacaoConvertida(nPcf, pcf), linhas);
            AbrePasta(pcf);
            return Result.Succeeded;
        }

        static void AbrePasta(string pasta) { try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + pasta + "\"") { UseShellExecute = true }); } catch { } }

        /// <summary>Último valor usado (ex.: prefixo das linhas), em %LOCALAPPDATA%\RVT RM\tubulacao_plant_&lt;chave&gt;.txt.</summary>
        static string Lembra(string chave, string valor, bool gravar = false)
        {
            string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RVT RM", "tubulacao_plant_" + chave + ".txt");
            try
            {
                if (gravar) { Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, valor); return valor; }
                if (File.Exists(f)) { string t = File.ReadAllText(f).Trim(); if (t.Length > 0) return t; }
            }
            catch { }
            return valor;
        }

        /// <summary>Caixa de texto simples (o Revit não tem): devolve null se cancelar.</summary>
        static string PedeTexto(string rotulo, string padrao)
        {
            using (var f = new WF.Form { Text = Mensagens.TituloJanela(T), Width = 520, Height = 170, FormBorderStyle = WF.FormBorderStyle.FixedDialog, StartPosition = WF.FormStartPosition.CenterScreen, MinimizeBox = false, MaximizeBox = false })
            {
                var l = new WF.Label { Text = rotulo, Left = 12, Top = 12, Width = 480, Height = 34 };
                var tb = new WF.TextBox { Text = padrao, Left = 12, Top = 50, Width = 480 };
                var ok = new WF.Button { Text = "OK", Left = 316, Top = 84, Width = 84, DialogResult = WF.DialogResult.OK };
                var ca = new WF.Button { Text = "Cancelar", Left = 408, Top = 84, Width = 84, DialogResult = WF.DialogResult.Cancel };
                f.Controls.AddRange(new WF.Control[] { l, tb, ok, ca });
                f.AcceptButton = ok; f.CancelButton = ca;
                return f.ShowDialog() == WF.DialogResult.OK ? tb.Text : null;
            }
        }
    }

    /// <summary>Leitura da rede de tubulação (somente leitura). Mesmo formato dos scripts de leitura do PRJ0001/PRJ0001.</summary>
    static class RedeRevit
    {
        const double FT = 304.8; // pés -> mm

        public static List<Dictionary<string, object>> Le(Document doc, HashSet<long> soEstes)
        {
            var saida = new List<Dictionary<string, object>>
            {
                new Dictionary<string, object>
                {
                    ["arquivo"] = doc.PathName, ["titulo"] = doc.Title, ["modificado"] = doc.IsModified,
                    ["lido"] = DateTime.Now.ToString("dd/MM/yyyy HH:mm"), ["selecao"] = soEstes != null && soEstes.Count > 0
                }
            };
            var cats = new[] { BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_PipeAccessory };
            foreach (var bic in cats)
            {
                foreach (Element e in new FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType())
                {
                    if (soEstes != null && soEstes.Count > 0 && !soEstes.Contains(e.Id.Value)) continue;
                    ConnectorSet cs = null;
                    string partType = null, familia = null;
                    if (e is MEPCurve mc) cs = mc.ConnectorManager?.Connectors;
                    else if (e is FamilyInstance fi)
                    {
                        familia = fi.Symbol?.FamilyName;
                        if (fi.MEPModel != null)
                        {
                            cs = fi.MEPModel.ConnectorManager?.Connectors;
                            var ptProp = fi.MEPModel.GetType().GetProperty("PartType");
                            if (ptProp != null) partType = ptProp.GetValue(fi.MEPModel)?.ToString();
                        }
                    }
                    var tipo = doc.GetElement(e.GetTypeId());
                    var item = new Dictionary<string, object>
                    {
                        ["id"] = e.Id.Value,
                        ["cat"] = bic.ToString().Replace("OST_", ""),
                        ["fam"] = familia,
                        ["tipo"] = tipo?.Name,
                        ["part"] = partType,
                        ["tam"] = e.get_Parameter(BuiltInParameter.RBS_CALCULATED_SIZE)?.AsString(),
                        ["sis"] = e.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM)?.AsString(),
                        ["marca"] = e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString(),
                        ["coment"] = e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString(),
                        ["desc"] = e.LookupParameter("Descrição p/ Detalhe")?.AsString()
                    };
                    if (e is Autodesk.Revit.DB.Plumbing.Pipe)
                    {
                        item["dn"] = Math.Round((e.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)?.AsDouble() ?? 0) * FT, 2);
                        item["od"] = Math.Round((e.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() ?? 0) * FT, 2);
                        item["len"] = Math.Round((e.get_Parameter(BuiltInParameter.CURVE_ELEM_LENGTH)?.AsDouble() ?? 0) * FT, 1);
                    }
                    var cons = new List<Dictionary<string, object>>();
                    if (cs != null)
                    {
                        foreach (Connector co in cs)
                        {
                            if (co.ConnectorType != ConnectorType.End && co.ConnectorType != ConnectorType.Curve) continue;
                            var z = co.CoordinateSystem.BasisZ;
                            var lig = new List<long>();
                            if (co.IsConnected)
                                foreach (Connector r in co.AllRefs)
                                    if (r.Owner != null && r.Owner.Id != e.Id && (r.ConnectorType == ConnectorType.End || r.ConnectorType == ConnectorType.Curve))
                                        lig.Add(r.Owner.Id.Value);
                            cons.Add(new Dictionary<string, object>
                            {
                                ["i"] = co.Id,
                                ["p"] = new[] { Math.Round(co.Origin.X * FT, 1), Math.Round(co.Origin.Y * FT, 1), Math.Round(co.Origin.Z * FT, 1) },
                                ["d"] = new[] { Math.Round(z.X, 4), Math.Round(z.Y, 4), Math.Round(z.Z, 4) },
                                ["dn"] = co.Shape == ConnectorProfileType.Round ? Math.Round(co.Radius * 2 * FT, 2) : 0,
                                ["lig"] = lig
                            });
                        }
                    }
                    item["con"] = cons;
                    saida.Add(item);
                }
            }
            return saida;
        }
    }
}
