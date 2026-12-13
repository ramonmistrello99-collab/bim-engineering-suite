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

    /// <summary>A forma visível é um DirectShape sem parâmetros: ao selecioná-lo, troca a seleção pela instância da família
    /// (a dona dos parâmetros de instância PAG_*), assim a chapa é editada direto na paleta Propriedades.</summary>
    static class ChapasSelecao
    {
        // a troca é feita no Idling seguinte: dentro do SelectionChanged o Revit não aplica SetElementIds (teste 22/10/2026)
        static List<ElementId> pendente; static string docPendente;
        public static void AoMudar(object sender, Autodesk.Revit.UI.Events.SelectionChangedEventArgs e)
        {
            try
            {
                var d = e.GetDocument(); if (d == null || d.IsFamilyDocument) return;
                var ids = e.GetSelectedElements(); if (ids == null || ids.Count == 0) return;
                bool trocou = false; var novos = new List<ElementId>();
                foreach (var id in ids)
                {
                    var el = d.GetElement(id);
                    string ad = (el as DirectShape)?.ApplicationDataId ?? "", pref = ad.StartsWith(Chapas.PREFIXO) ? Chapas.PREFIXO : ad.StartsWith(Marinheiro.PREFIXO) ? Marinheiro.PREFIXO : null;
                    if (pref != null && d.GetElement(ad.Substring(pref.Length)) is FamilyInstance fi)
                    { if (!novos.Contains(fi.Id)) novos.Add(fi.Id); trocou = true; }
                    else if (!novos.Contains(id)) novos.Add(id);
                }
                if (!trocou) return;
                pendente = novos; docPendente = d.PathName + "|" + d.Title;
            }
            catch (Exception ex) { Log("SelectionChanged: " + ex); }
        }
        public static void AoOcioso(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs e)
        {
            if (pendente == null) return;
            var ids = pendente; pendente = null;
            try
            {
                var uid = (sender as UIApplication)?.ActiveUIDocument;
                if (uid == null) { Log("Idling: sem UIApplication (" + sender?.GetType().FullName + ")"); return; }
                var d = uid.Document; if (d.PathName + "|" + d.Title != docPendente) return;
                uid.Selection.SetElementIds(ids);
            }
            catch (Exception ex) { Log("Idling: " + ex); }
        }
        static void Log(string s) { try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "PAG_ChapasSelecao.log"), DateTime.Now.ToString("s") + " " + s + Environment.NewLine); } catch { } }
    }

    /// <summary>Refaz a chapa quando a instância da família é colocada, movida ou editada; apaga a forma se a instância some.</summary>
    public class ChapasUpdater : IUpdater
    {
        static UpdaterId Id_;
        public static void Registra(AddInId app)
        {
            Id_ = new UpdaterId(app, new Guid("C7E1A3D2-6B84-4F0E-9D15-2A7C3E9B4F61"));
            var u = new ChapasUpdater();
            if (UpdaterRegistry.IsUpdaterRegistered(u.GetUpdaterId())) return;
            UpdaterRegistry.RegisterUpdater(u, true);   // opcional: sem o plugin o projeto abre sem aviso
            var fi = new ElementClassFilter(typeof(FamilyInstance));
            UpdaterRegistry.AddTrigger(u.GetUpdaterId(), fi, Element.GetChangeTypeElementAddition());
            UpdaterRegistry.AddTrigger(u.GetUpdaterId(), fi, Element.GetChangeTypeAny());
            UpdaterRegistry.AddTrigger(u.GetUpdaterId(), new ElementCategoryFilter(BuiltInCategory.OST_GenericModel), Element.GetChangeTypeElementDeletion());
        }
        public void Execute(UpdaterData data)
        {
            var d = data.GetDocument();
            try
            {
                foreach (var id in data.GetAddedElementIds().Concat(data.GetModifiedElementIds()).Distinct())
                {
                    if (d.GetElement(id) is FamilyInstance fi && Chapas.EhChapa(fi)) { try { Chapas.Atualiza(d, fi); DiagnosticoRevit.Resolvido(d, fi); } catch (Exception ex) { DiagnosticoRevit.Falha(d, fi, "atualizar a chapa", ex); } }
                    else if (d.GetElement(id) is FamilyInstance fm && Marinheiro.Eh(fm)) { try { Marinheiro.Atualiza(d, fm); DiagnosticoRevit.Resolvido(d, fm); } catch (Exception ex) { DiagnosticoRevit.Falha(d, fm, "atualizar a escada marinheiro", ex); } }
                }
                if (data.GetDeletedElementIds().Count > 0) { Chapas.LimpaOrfas(d); Marinheiro.LimpaOrfas(d); }
            }
            catch (Exception ex) { DiagnosticoRevit.Falha(d, null, "atualizar as peças", ex); }
        }
        public UpdaterId GetUpdaterId() => Id_;
        public ChangePriority GetChangePriority() => ChangePriority.FloorsRoofsStructuralWalls;
        public string GetUpdaterName() => "PAG Chapas de caldeiraria";
        public string GetAdditionalInformation() => "Refaz a forma das chapas PAG_Chapa_* (DirectShape PAGCH) quando a instância muda.";
    }
}
