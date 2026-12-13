using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace PAGold.RevitTools
{

    [Transaction(TransactionMode.Manual)]
    public class CmdChapasFamilia : IExternalCommand
    {
        const string T = "Família de chapas";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els)
            => Ui.Executa(T, "Confira se a pasta " + Chapas.PastaFamilias + " existe e pode ser gravada (OneDrive sincronizado) e clique de novo em 'Família de chapas'.", () => Corpo(c));
        static Result Corpo(ExternalCommandData c)
        {
            var doc = c.Application.ActiveUIDocument?.Document;
            if (doc == null || doc.IsFamilyDocument) { Ui.Aviso(T, "Abra um projeto."); return Result.Cancelled; }
            var log = new List<string>(); int criadas = 0; PagSemAvisos av;
            using (var t = new Transaction(doc, "PAG - carregar famílias de chapas"))
            {
                t.Start();
                av = Nucleo.SemAvisos(t);
                for (int k = 0; k < Chapas.Formas_.Length; k++)
                {
                    var fz = Chapas.Formas_[k]; string rfa = Chapas.RfaDe(fz.familia);
                    if (!Chapas.RfaEmDia(rfa))   // não existe ou é de versão antiga: recria
                    {
                        try { Chapas.CriaFamilia(c.Application.Application, k); criadas++; }
                        catch (Exception ex) { log.Add(fz.familia + ": ERRO ao criar - " + ex.Message); continue; }
                    }
                    // 29/10/2026 (ensaio, item 1): falha ao carregar UMA família vira linha do relatório, não exceção do comando
                    try { doc.LoadFamily(rfa, new OpcoesCargaChapas(), out Family f); }
                    catch (Exception ex) { log.Add(fz.familia + ": ERRO ao carregar " + rfa + " - " + ex.Message); continue; }
                    log.Add(fz.familia + ": " + string.Join(", ", fz.tipos.Select(tp => tp.nome)) + "  |  " + string.Join(", ", fz.pars.Select(p => p.Substring(4))));
                }
                t.Commit();
            }
            Ui.Relatorio(T, Chapas.Formas_.Length + " famílias carregadas em Modelo genérico (" + criadas + " criadas agora em " + Chapas.PastaFamilias + ")."
                + " Cada família mostra só os parâmetros da sua forma (além de Item, Material, Ref e Espessura). Coloque no plano de trabalho desejado (Z da instância = eixo da peça);"
                + " a chapa aparece sozinha e acompanha os parâmetros PAG_*. Inclinação 0 = topo reto; Abertura 360 = anel completo. Depois: Exportar para o AS > no AS, aba AS RM 1.1 > Chapas do Revit."
                + " A família antiga PAG_Chapa_Caldeiraria continua funcionando nas peças já colocadas.", log, av.Avisos);
            return Result.Succeeded;
        }
    }

    /// <summary>Coloca um exemplo de cada tipo da família (linha ao longo de X no nível mais baixo, a partir da origem + 20 m em Y).</summary>
    [Transaction(TransactionMode.Manual)]
    public class CmdChapasExemplos : IExternalCommand
    {
        const string T = "Exemplos de chapas";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els)
            => Ui.Executa(T, "Clique em 'Família de chapas' (recarrega as famílias) e depois em 'Exemplos de chapas' de novo.", () => Corpo(c));
        static Result Corpo(ExternalCommandData c)
        {
            var doc = c.Application.ActiveUIDocument?.Document;
            if (doc == null || doc.IsFamilyDocument) { Ui.Aviso(T, "Abra um projeto."); return Result.Cancelled; }
            var ordem = Chapas.Formas_.Select(fz => fz.familia).ToList();
            var syms = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().Where(s => ordem.Contains(s.Family.Name)).OrderBy(s => ordem.IndexOf(s.Family.Name)).ThenBy(s => s.Name).ToList();
            if (syms.Count == 0) { Ui.Aviso(T, "Carregue as famílias primeiro (botão Família de chapas)."); return Result.Cancelled; }
            var nivel = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).FirstOrDefault();
            if (nivel == null) { Ui.Aviso(T, Mensagens.SEM_NIVEL); return Result.Cancelled; }
            var log = new List<string>(); double x = 0, y0 = 20000 / 304.8; PagSemAvisos av;
            using (var t = new Transaction(doc, "PAG - exemplos de chapas"))
            {
                t.Start();
                av = Nucleo.SemAvisos(t);
                int i = 1;
                foreach (var s in syms)
                {
                    if (!s.IsActive) s.Activate();
                    var fi = doc.Create.NewFamilyInstance(nivel.GetPlaneReference(), new XYZ(x, y0, nivel.Elevation), XYZ.BasisX, s);
                    fi.LookupParameter("PAG_Item")?.Set("EX-" + i.ToString("00"));
                    log.Add("EX-" + i.ToString("00") + "  " + s.Name + "  (id " + fi.Id + ")");
                    x += 4000 / 304.8; i++;
                }
                t.Commit();
            }
            Ui.Relatorio(T, syms.Count + " exemplo(s) colocados no " + nivel.Name + " (Y = 20 m). Mude os parâmetros PAG_* na instância: a forma acompanha.", log, av.Avisos);
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class CmdChapasAtualizar : IExternalCommand
    {
        const string T = "Atualizar chapas";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els)
            => Ui.Executa(T, "Selecione só as chapas com problema (ou nenhuma, para todas) e clique de novo em 'Atualizar chapas'.", () => Corpo(c));
        static Result Corpo(ExternalCommandData c)
        {
            var uidoc = c.Application.ActiveUIDocument; var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) { Ui.Aviso(T, "Abra um projeto."); return Result.Cancelled; }
            var idsSelecionados = uidoc.Selection.GetElementIds();
            var sel = idsSelecionados.Select(doc.GetElement).Select(e => Chapas.ChapaDaSelecao(doc, e)).Where(fi => fi != null).GroupBy(fi => fi.UniqueId).Select(g => g.First()).ToList();
            if (idsSelecionados.Count > 0 && sel.Count == 0) { Ui.Aviso(T, "A seleção não contém chapas do plugin. Selecione as chapas desejadas ou limpe a seleção para atualizar todas. Nada foi alterado."); return Result.Cancelled; }
            bool todas = idsSelecionados.Count == 0; if (todas) sel = Chapas.Todas(doc);
            var log = new List<string>(); int orfas, atualizadas = 0; PagSemAvisos av;
            using (var t = new Transaction(doc, "PAG - atualizar chapas"))
            {
                t.Start();
                av = Nucleo.SemAvisos(t);
                foreach (var fi in sel) { try { log.Add(Chapas.Atualiza(doc, fi)); DiagnosticoRevit.Resolvido(doc, fi); atualizadas++; } catch (Exception ex) { DiagnosticoRevit.Falha(doc, fi, "atualizar a chapa", ex); log.Add(DiagnosticoRevit.Peca(fi) + ": " + ex.Message); } }
                orfas = Chapas.LimpaOrfas(doc);
                t.Commit();
            }
            if (orfas > 0) log.Add(orfas + " forma(s) sem instância apagada(s)");
            DiagnosticoRevit.Consumir(doc, sel.Select(fi => fi.Id.Value));
            // 29/10/2026 (ensaio, item 7): "ok (1/2 lisas)" virou texto explicado; a chapa com parte só em superfície sai como AVISO
            int comAviso = log.Count(Mensagens.EhAviso);
            Ui.Relatorio(T, Mensagens.ResumoChapas(atualizadas, sel.Count, todas, comAviso), log.OrderBy(l => Mensagens.EhAviso(l) ? 0 : 1).ToList(), av.Avisos);
            return Result.Succeeded;
        }
    }
}
