using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using PAGold.Comum;

namespace PAGold.RevitTools
{

    [Transaction(TransactionMode.Manual)]
    public class CmdMarinheiroFamilia : IExternalCommand
    {
        const string T = "Escada marinheiro";
        // 29/10/2026 (ensaio, item 1): CriaFamilia/LoadFamily que falhavam escapavam como "Falha de comando para comando externo"
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els)
            => Ui.Executa(T, "Confira se a pasta da família (" + Marinheiro.Rfa + ") existe e pode ser gravada (OneDrive sincronizado) e clique de novo em 'Escada marinheiro'.", () => Corpo(c));
        static Result Corpo(ExternalCommandData c)
        {
            var doc = c.Application.ActiveUIDocument?.Document;
            if (doc == null || doc.IsFamilyDocument) { Ui.Aviso(T, "Abra um projeto."); return Result.Cancelled; }
            bool criou = false; PagSemAvisos av;
            using (var t = new Transaction(doc, "PAG - carregar escada marinheiro"))
            {
                t.Start(); av = Nucleo.SemAvisos(t);
                if (!Marinheiro.RfaEmDia()) { Marinheiro.CriaFamilia(c.Application.Application); criou = true; }
                doc.LoadFamily(Marinheiro.Rfa, new OpcoesCarga(), out Family _);
                t.Commit();
            }
            Ui.Relatorio(T, "Família " + Marinheiro.FAMILIA + " carregada" + (criou ? " (criada agora em " + Marinheiro.Rfa + ")" : "") + ".",
                new[] { "Coloque a instância no piso de partida, na FACE da estrutura, no eixo da escada; a seta (Y) aponta para quem sobe.",
                        "PAG_Modelo: direta (sobe direto e sai pela frente na plataforma), lateral (o topo vira para a plataforma ao lado, PAG_Saida = dir/esq) ou descanso (a altura total é dividida em lances de até PAG_Lance_Max, alternados a PAG_Deslocamento, com plataforma de descanso entre eles - NR-12 13 f/g).",
                        "Alçapão (PAG_Alcapao): articulado, com chapa para cadeado, no começo da gaiola da 1ª escada - impede a subida de pessoa não autorizada.",
                        "Parâmetros de instância (padrão PRJ0001): " + string.Join(", ", Marinheiro.Pars.Select(p => p.nome.Substring(4) + " = " + p.padrao)),
                        "A forma aparece sozinha e acompanha os parâmetros. Depois: Exportar para o AS > no AS, aba AS RM 1.1 > Escada marinheiro." }, av.Avisos);
            return Result.Succeeded;
        }
    }

    /// <summary>Carrega a família (cria se preciso) e coloca 1 escada de cada modelo no nível mais baixo, a partir de X = 0, Y = -20 m:
    /// EM1 direta 5100, EM2 lateral 3200 (saída esq), EM3 descanso 9000 (2 lances + plataforma) - os mesmos do teste no AS.</summary>
    [Transaction(TransactionMode.Manual)]
    public class CmdMarinheiroExemplos : IExternalCommand
    {
        const string T = "Exemplos de escada marinheiro";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els)
            => Ui.Executa(T, "Clique em 'Escada marinheiro' (carrega ou recria a família) e depois em 'Exemplos de escadas' de novo.", () => Corpo(c));
        static Result Corpo(ExternalCommandData c)
        {
            var doc = c.Application.ActiveUIDocument?.Document;
            if (doc == null || doc.IsFamilyDocument) { Ui.Aviso(T, "Abra um projeto."); return Result.Cancelled; }
            var nivel = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).FirstOrDefault();
            if (nivel == null) { Ui.Aviso(T, Mensagens.SEM_NIVEL); return Result.Cancelled; }
            var log = new List<string>(); const double PE = 304.8; PagSemAvisos av;
            using (var t = new Transaction(doc, "PAG - exemplos de escada marinheiro"))
            {
                t.Start(); av = Nucleo.SemAvisos(t);
                if (!Marinheiro.RfaEmDia()) Marinheiro.CriaFamilia(c.Application.Application);
                doc.LoadFamily(Marinheiro.Rfa, new OpcoesCarga(), out Family _);
                var sym = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().First(s => s.Family.Name == Marinheiro.FAMILIA);
                if (!sym.IsActive) sym.Activate();
                var ex = new[] { ("EM1", "direta", "dir", 5100.0, 0.0), ("EM2", "lateral", "esq", 3200.0, 5000.0), ("EM3", "descanso", "dir", 9000.0, 10000.0) };
                foreach (var (marca, modelo, saida, h, x) in ex)
                {
                    var fi = doc.Create.NewFamilyInstance(nivel.GetPlaneReference(), new XYZ(x / PE, -20000 / PE, nivel.Elevation), XYZ.BasisX, sym);
                    fi.LookupParameter("PAG_Marca")?.Set(marca); fi.LookupParameter("PAG_Modelo")?.Set(modelo); fi.LookupParameter("PAG_Saida")?.Set(saida);
                    fi.LookupParameter("PAG_Altura")?.Set(h / PE);
                    doc.Regenerate();
                    log.Add(marca + " " + modelo + " " + h + " mm (id " + fi.Id + "): " + Marinheiro.Atualiza(doc, fi));
                }
                t.Commit();
            }
            Ui.Relatorio(T, "3 escadas colocadas no " + nivel.Name + " (Y = -20 m), uma de cada modelo. A seta da família aponta para quem sobe; mude PAG_* na instância e a forma acompanha.", log, av.Avisos);
            return Result.Succeeded;
        }
    }

    /// <summary>29/10/2026 (pedido do usuário): "tem lugar que vai ser parafusado somente na viga da plataforma". Escolhe a escada e as
    /// vigas; grava em PAG_Fixacao_Vigas a altura do MEIO de cada viga (acima do piso de partida) e a escada ganha uma fixação nela,
    /// além das do espaçamento normal (RegraMarinheiro/FormaMarinheiro.NiveisFixacoes, a mesma do AS).</summary>
    [Transaction(TransactionMode.Manual)]
    public class CmdMarinheiroFixarViga : IExternalCommand
    {
        const string T = "Fixar na viga";
        const double PE = 304.8;
        const string COMO = "Selecione a escada marinheiro, deixe o Revit em primeiro plano e clique de novo em 'Fixar na viga'.";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els)
            => Ui.Executa(T, "Selecione a escada marinheiro (ou clique nela quando o botão pedir), clique em 'Fixar na viga' e escolha as vigas onde ela é parafusada.", () => Corpo(c));

        sealed class SoVigas : Autodesk.Revit.UI.Selection.ISelectionFilter
        {
            public bool AllowElement(Element e) => e.Category != null && e.Category.Id == new ElementId(BuiltInCategory.OST_StructuralFraming);
            public bool AllowReference(Reference r, XYZ p) => false;
        }
        sealed class SoEscadas : Autodesk.Revit.UI.Selection.ISelectionFilter
        {
            public bool AllowElement(Element e) => Marinheiro.Eh(e);
            public bool AllowReference(Reference r, XYZ p) => false;
        }

        static Result Corpo(ExternalCommandData c)
        {
            var uidoc = c.Application.ActiveUIDocument; var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) { Ui.Aviso(T, "Abra um projeto."); return Result.Cancelled; }
            var escadas = uidoc.Selection.GetElementIds().Select(doc.GetElement).Where(Marinheiro.Eh).Cast<FamilyInstance>().ToList();
            if (escadas.Count > 1) { Ui.Aviso(T, Mensagens.FIXAR_UMA_ESCADA); return Result.Cancelled; }
            if (escadas.Count == 0)
            {
                if (Marinheiro.Todas(doc).Count == 0) { Ui.Aviso(T, Mensagens.SEM_MARINHEIRO); return Result.Cancelled; }
                try
                {
                    var r = uidoc.Selection.PickObject(Autodesk.Revit.UI.Selection.ObjectType.Element, new SoEscadas(), "Clique na escada marinheiro que será parafusada nas vigas");
                    escadas.Add((FamilyInstance)doc.GetElement(r));
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                catch (Exception ex) { Ui.Aviso(T, Mensagens.FalhaEscolha("na escada", COMO, ex.Message)); return Result.Cancelled; }
            }
            var fi = escadas[0];
            if (fi.LookupParameter("PAG_Fixacao_Vigas") == null) { Ui.Aviso(T, Mensagens.FIXAR_FAMILIA_ANTIGA); return Result.Cancelled; }
            IList<Reference> refs;
            try { refs = uidoc.Selection.PickObjects(Autodesk.Revit.UI.Selection.ObjectType.Element, new SoVigas(), "Selecione as vigas onde a escada é parafusada e clique em Concluir"); }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (Exception ex) { Ui.Aviso(T, Mensagens.FalhaEscolha("nas vigas", COMO, ex.Message)); return Result.Cancelled; }
            var e = Marinheiro.Le(fi); var o = fi.GetTotalTransform().Origin;
            var usadas = new List<double>(); var linhas = new List<string>(); int ignoradas = 0;
            foreach (var rf in refs)
            {
                var viga = doc.GetElement(rf); var bb = viga.get_BoundingBox(null); string nome = viga.Name + " (id " + viga.Id + ")";
                if (bb == null) { ignoradas++; linhas.Add("Viga " + nome + " ignorada: o Revit não deu as dimensões dela."); continue; }
                double rel = ((bb.Min.Z + bb.Max.Z) / 2 - o.Z) * PE;
                double dist = Mensagens.DistanciaPlanta(o.X * PE, o.Y * PE, bb.Min.X * PE, bb.Min.Y * PE, bb.Max.X * PE, bb.Max.Y * PE);
                string motivo = Mensagens.VigaIgnorada(rel, dist, e.h, e.falt);
                if (motivo != null) { ignoradas++; linhas.Add("Viga " + nome + " ignorada: " + motivo + "."); continue; }
                usadas.Add(rel); linhas.Add("Viga " + nome + ": fixação com o centro a " + Math.Round(rel) + " mm do piso de partida.");
            }
            if (usadas.Count == 0) { Ui.Relatorio(T, Mensagens.FIXAR_NENHUMA_VALIDA, linhas, new List<string>()); return Result.Cancelled; }
            string resultado; PagSemAvisos av;
            using (var t = new Transaction(doc, "PAG - fixar escada nas vigas"))
            {
                t.Start(); av = Nucleo.SemAvisos(t);
                fi.LookupParameter("PAG_Fixacao_Vigas").Set(Marinheiro.VigasTexto(usadas));
                doc.Regenerate();
                resultado = Marinheiro.Atualiza(doc, fi);
                t.Commit();
            }
            linhas.Add(resultado);
            foreach (var (ek, x, z) in Marinheiro.Lances(Marinheiro.Le(fi)))
                linhas.Add("Fixações" + (Marinheiro.Lances(e).Count > 1 ? " do lance a " + Math.Round(z) + " mm" : "") + " (centro, mm acima do piso de partida): "
                    + string.Join("; ", FormaMarinheiro.NiveisFixacoes(ek.h, ek.falt, ek.fesp, ek.fini, ek.vigas.Select(v => v - ek.zlance)).Select(n => Math.Round(n + z))));
            Ui.Relatorio(T, Mensagens.ResumoFixarVigas(e.marca, usadas.Count, ignoradas), linhas, av.Avisos);
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class CmdMarinheiroAtualizar : IExternalCommand
    {
        const string T = "Atualizar escadas marinheiro";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els)
            => Ui.Executa(T, "Selecione só as escadas marinheiro com problema (ou nenhuma, para todas) e clique de novo em 'Atualizar marinheiros'.", () => Corpo(c));
        static Result Corpo(ExternalCommandData c)
        {
            var uidoc = c.Application.ActiveUIDocument; var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) { Ui.Aviso(T, "Abra um projeto."); return Result.Cancelled; }
            var sel = uidoc.Selection.GetElementIds().Select(doc.GetElement).Where(Marinheiro.Eh).Cast<FamilyInstance>().ToList();
            bool selecionadas = sel.Count > 0;
            if (!selecionadas) sel = Marinheiro.Todas(doc);
            var log = new List<string>(); int orf, erros = 0; PagSemAvisos av;
            using (var t = new Transaction(doc, "PAG - atualizar escadas marinheiro"))
            {
                t.Start(); av = Nucleo.SemAvisos(t);
                foreach (var fi in sel) { try { log.Add(Marinheiro.Atualiza(doc, fi)); } catch (Exception ex) { erros++; log.Add(fi.Id + ": ERRO " + ex.Message); } }
                orf = Marinheiro.LimpaOrfas(doc);
                t.Commit();
            }
            if (orf > 0) log.Add(orf + " forma(s) sem instância apagada(s)");
            // 29/10/2026 (ensaio, item 6): sem escadas dizia só "0 escada(s)"; agora diz o que fazer
            Ui.Relatorio(T, Mensagens.ResumoMarinheiros(sel.Count, selecionadas, erros), log, av.Avisos);
            return Result.Succeeded;
        }
    }
}
