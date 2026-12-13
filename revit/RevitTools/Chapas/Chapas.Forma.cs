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
    static partial class Chapas
    {

        /// <summary>Refaz o DirectShape da instância (apaga o anterior com a mesma etiqueta).</summary>
        public static string Atualiza(Document d, FamilyInstance fi)
        {
            using var tx = new SubTransaction(d);
            string problema = "Não foi possível gerar a forma da chapa.";
            try
            {
                tx.Start();
                string tag = PREFIXO + fi.UniqueId;
                var velhos = Formas(d).Where(x => x.ApplicationDataId == tag).Select(x => x.Id).ToList();
                Pecas = new List<Peca>(); List<XYZ[]> faces; string motivo; List<Peca> pecas;
                try { faces = Geometria(fi, out motivo); pecas = Pecas; } finally { Pecas = null; }
                if (faces == null) { problema = "Confira os parâmetros: " + motivo + "."; throw new ArgumentException(motivo); }
                var objs = new List<GeometryObject>(); var malha = new List<XYZ[]>(); int lisas = 0;
                problema = "Confira PAG_Furos e PAG_FurosSerie (botão Furos em série): há um furo inválido ou fora da chapa.";
                var furos = Furos(fi);
                var cortadores = new List<Solid>();
                for (int i = 0; i < furos.Count; i++)
                { problema = "Não foi possível preparar o furo " + (i + 1) + ". Confira a posição e o diâmetro."; cortadores.Add(CilindroFuro(fi, furos[i])); }
                problema = "Não foi possível gerar a forma da chapa.";
                var furou = new bool[furos.Count];   // 29/10/2026: cada furo tem de tirar material de ALGUMA peça (a chapa pode ter várias)
                foreach (var p in pecas)
                {
                    Solid s = null; Exception falhaLiso = null;
                    try { s = Liso(p); }
                    catch (Exception ex) { falhaLiso = ex; if (furos.Count == 0) DiagnosticoRevit.RepresentacaoAlternativa(d, fi, ex); }
                    if (s != null && s.Volume > 1e-9)
                    {
                        for (int i = 0; i < furos.Count; i++)
                        {
                            problema = "Não foi possível abrir o furo " + (i + 1) + ". Confira a posição e o diâmetro.";
                            var corte = BooleanOperationsUtils.ExecuteBooleanOperation(s, cortadores[i], BooleanOperationsType.Difference);
                            if (corte == null || corte.Volume <= 1e-9) throw new InvalidOperationException("O corte não produziu um sólido válido.");
                            if (Mensagens.RemoveuMaterial(s.Volume, corte.Volume)) furou[i] = true;
                            s = corte;
                        }
                        objs.Add(s); lisas++;
                    }
                    else
                    {
                        if (furos.Count > 0) { problema = "Não foi possível preparar a chapa para receber os furos. Confira as dimensões."; throw new InvalidOperationException("A representação em faces não permite este corte.", falhaLiso); }
                        malha.AddRange(p.Faces);
                    }
                }
                for (int i = 0; i < furou.Length; i++)
                    if (!furou[i]) { problema = Mensagens.FuroSemMaterial(i + 1); throw new InvalidOperationException("O furo " + (i + 1) + " não removeu material de nenhuma peça."); }
                problema = "Não foi possível criar a forma da chapa.";
                if (pecas.Count == 0)
                {
                    if (furos.Count > 0) { problema = "Esta forma de chapa não permite aplicar os furos no Revit."; throw new InvalidOperationException("Furos solicitados para uma representação em faces."); }
                    malha = faces;
                }
                if (malha.Count > 0)
                {
                    var tsb = new TessellatedShapeBuilder();
                    tsb.OpenConnectedFaceSet(false);
                    foreach (var t in malha) tsb.AddFace(new TessellatedFace(t, ElementId.InvalidElementId));
                    tsb.CloseConnectedFaceSet();
                    tsb.Target = TessellatedShapeBuilderTarget.AnyGeometry; tsb.Fallback = TessellatedShapeBuilderFallback.Mesh;
                    tsb.Build();objs.AddRange(tsb.GetBuildResult().GetGeometricalObjects());
                }
                var ds = DirectShape.CreateElement(d, new ElementId(BuiltInCategory.OST_GenericModel));
                ds.ApplicationId = "PAG_Chapas"; ds.ApplicationDataId = tag;ds.SetShape(objs);
                string item = Txt(fi, "PAG_Item", "");
                try { ds.SetName("PAG Chapa " + fi.Symbol.Name + (item == "" ? "" : " " + item)); } catch { }
                try { ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set("PAG CH | instância " + fi.Id); } catch { }
                if (velhos.Count > 0) d.Delete(velhos);
                // 29/10/2026 (ensaio, item 7): antes "ok (1/2 lisas)"; agora diz o que é (parte em sólido / em superfície) e marca AVISO
                string resultado = Mensagens.ResultadoChapa(fi.Id + ": " + fi.Symbol.Name + (item == "" ? "" : " " + item), lisas, pecas.Count);
                if (tx.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("A atualização não foi confirmada.");
                return resultado;
            }
            catch (Exception ex)
            {
                bool preservada = false;
                try { var estado = tx.GetStatus();preservada = estado == TransactionStatus.Uninitialized || estado == TransactionStatus.RolledBack || estado == TransactionStatus.Started && tx.RollBack() == TransactionStatus.RolledBack; } catch { }
                throw new FalhaAtualizacaoChapa(problema, preservada, ex);
            }
        }

        /// <summary>Apaga as formas cuja instância não existe mais.</summary>
        public static int LimpaOrfas(Document d)
        {
            var orfas = Formas(d).Where(x => !(d.GetElement(x.ApplicationDataId.Substring(PREFIXO.Length)) is FamilyInstance)).Select(x => x.Id).ToList();
            if (orfas.Count > 0) d.Delete(orfas);
            return orfas.Count;
        }
    }
}
