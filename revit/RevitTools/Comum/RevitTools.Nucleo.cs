// =====================================================================================
// PAG_RevitTools.cs - plugin do Revit 2025 da BIM Engineering Suite (aba "RVT RM 1.1", painel "Guarda-corpo")
//   1. Carregar família    - carrega PAG_Guarda-corpo_Painel.rfa no projeto
//   2. Ajustar pela viga   - para os painéis selecionados (ou todos): lê a viga de borda e ajusta CH01, topo e piso
//   3. Corrimão de escada  - para as longarinas selecionadas: gera o corrimão PRJ0001 (substitui o anterior)
//   4. Atualizar escadas   - regenera os corrimãos já gerados pela longarina atual (perfil trocado, viga refeita)
//   5. Exportar para o AS  - grava o plano (painéis + escadas) para o botão Plano do Revit do AS RM 1.1 (Advance Steel)
//   6. Como usar           - resumo do fluxo
//   Painel "Caldeiraria" (PAG_ChapasRevit.cs): família de chapas (cone 070, virola, anéis) + atualizar; o Exportar leva "chapas"
// Regras e números iguais aos do gerador do Advance Steel (PAG_GuardaCorpo.cs) - 14/10/2026.
// =====================================================================================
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

namespace PAGold.RevitTools
{

    // ---------------------------------------------------------------------------------
    static partial class Nucleo
    {
        public const double PE = 304.8;
        public const string FAMILIA = "PAG_Guarda-corpo_Painel";
        public static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        public static string F(double v) => v.ToString("0.0", CI);
        /// <summary>Pasta Plugins\PAG_Revit (famílias, planos): o instalador grava o caminho em PAG_Revit.raiz.txt ao lado da DLL
        /// instalada, então a pasta Plugins pode estar em qualquer lugar/PC (23/10/2026).</summary>
        public static string Raiz
        {
            get
            {
                string dir = Path.GetDirectoryName(typeof(Nucleo).Assembly.Location) ?? "";
                try { string t = File.ReadAllText(Path.Combine(dir, "PAG_Revit.raiz.txt")).Trim(); if (Directory.Exists(t)) return t; } catch { }
                // rodando direto da pasta do plugin (bin\): sobe um nível
                string acima = Path.GetDirectoryName(dir) ?? dir;
                return Directory.Exists(Path.Combine(acima, "Familias")) ? acima : dir;
            }
        }
        public static string PastaPlanos => Path.Combine(Raiz, "planos");
        public static string RfaPadrao => Path.Combine(Raiz, "Familias", "PAG_Guarda-corpo_Painel.rfa");

        /// <summary>Tira da tela os avisos do Revit desta transação (não interrompem o comando) e devolve quem os guardou: o comando
        /// mostra a lista no relatório (Ui.Relatorio(..., av.Avisos)). 29/10/2026 (ensaio, item 10): antes eles sumiam.</summary>
        public static PagSemAvisos SemAvisos(Transaction t) { var av = new PagSemAvisos(); var fo = t.GetFailureHandlingOptions(); fo.SetFailuresPreprocessor(av); t.SetFailureHandlingOptions(fo); return av; }

        public static List<Solid> Solidos(Element e)
        {
            var lista = new List<Solid>();
            void Anda(GeometryElement ge)
            {
                if (ge == null) return;
                foreach (GeometryObject go in ge)
                {
                    if (go is Solid s && s.Volume > 1e-9) lista.Add(s);
                    else if (go is GeometryInstance gi) Anda(gi.GetInstanceGeometry());
                }
            }
            Anda(e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine }));
            // só o perfil: famílias como a "Viga U Gerdau" trazem sólidos pequenos de 1 mm na alma (letreiro/marcas) que eram lidos
            // como mesa/raio (U 6" do TTF virou "I/W" com topo CH01 99, 15/10/2026)
            if (lista.Count > 1) { double vmax = lista.Max(s => s.Volume); lista = lista.Where(s => s.Volume >= 0.05 * vmax).ToList(); }
            return lista;
        }
        public static List<XYZ> PontosFace(Face f)
        {
            var r = new List<XYZ>();
            foreach (EdgeArray ea in f.EdgeLoops) foreach (Edge ed in ea) r.AddRange(ed.Tessellate());
            return r;
        }
    }

    /// <summary>Avisos (não erros) da transação: saem da tela para não parar o comando a cada peça, mas ficam em Avisos (texto + ids)
    /// para o relatório do comando. Erros continuam com o Revit.</summary>
    public class PagSemAvisos : IFailuresPreprocessor
    {
        public readonly List<string> Avisos = new List<string>();
        public FailureProcessingResult PreprocessFailures(FailuresAccessor fa)
        {
            foreach (var m in fa.GetFailureMessages())
            {
                if (m.GetSeverity() != FailureSeverity.Warning) continue;
                try { Avisos.Add(Mensagens.AvisoRevit(m.GetDescriptionText(), m.GetFailingElementIds().Select(id => id.Value))); } catch { Avisos.Add(Mensagens.AvisoRevit(null, null)); }
                fa.DeleteWarning(m);
            }
            return FailureProcessingResult.Continue;
        }
    }

    /// <summary>Janelas dos comandos. Título = só o comando (Mensagens.Titulo): o Revit põe "RVT RM 1.1 - " na frente.</summary>
    static class Ui
    {
        public static void Relatorio(string comando, string resumo, IEnumerable<string> linhas, IEnumerable<string> avisosRevit = null)
        {
            var td = new TaskDialog(Mensagens.Titulo(comando)) { MainInstruction = resumo, MainContent = Mensagens.ConteudoRelatorio(linhas, avisosRevit) };
            td.Show();
        }
        public static void Aviso(string comando, string texto) => TaskDialog.Show(Mensagens.Titulo(comando), texto);

        /// <summary>29/10/2026 (decisão do usuário): pergunta Sim/Não antes de ALTERAR o projeto por conta própria. O padrão é Não: Enter
        /// ou fechar a janela não altera nada.</summary>
        public static bool Pergunta(string comando, string texto)
            => TaskDialog.Show(Mensagens.Titulo(comando), texto, TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No, TaskDialogResult.No) == TaskDialogResult.Yes;

        /// <summary>Corpo de TODO comando do RevitTools (29/10/2026, ensaio item 1): exceção que escapava virava "Falha de comando para
        /// comando externo"; agora vira uma janela com o que fazer e Result.Cancelled (o Revit desfaz o que o comando alterou). Esc na
        /// escolha de peça continua cancelando calado. Nunca devolve Failed com message: o Revit mostraria a mensagem de novo.</summary>
        public static Result Executa(string comando, string comoSeguir, Func<Result> corpo)
        {
            try { return corpo(); }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (Exception ex)
            {
                try
                {
                    new TaskDialog(Mensagens.Titulo(comando))
                    {
                        MainInstruction = Mensagens.FalhaComando(comando),
                        MainContent = Mensagens.FalhaComandoDetalhe(comoSeguir, ex.Message),
                        ExpandedContent = ex.ToString(),
                        CommonButtons = TaskDialogCommonButtons.Close
                    }.Show();
                }
                catch { }
                return Result.Cancelled;
            }
        }
    }
    public class OpcoesCarga : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool emUso, out bool sobrescrever) { sobrescrever = false; return true; }
        public bool OnSharedFamilyFound(Family f, bool emUso, out FamilySource origem, out bool sobrescrever) { origem = FamilySource.Family; sobrescrever = false; return true; }
    }
}
