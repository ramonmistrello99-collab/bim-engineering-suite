// PAGDADOS — grava dados de engenharia do modelo pelo banco do projeto (DataLinksManager do Plant 3D),
// sem mexer na geometria. Pede o caminho de um arquivo de trocas (UTF-8, campos separados por TAB):
//
//   LINHA <TAB> prefixo do Tag <TAB> propriedade <TAB> valor
//       ex.: LINHA  700-AUG-  Service  ÁGUA DE SERVIÇO       → todas as linhas 700-AUG-*
//   DESC <TAB> propriedade <TAB> texto atual <TAB> texto novo
//       ex.: DESC  PartFamilyLongDesc  TUBO ACO ...  TUBO AÇO ...  → peças DO DESENHO ATIVO com aquele texto
//   APAGARLINHA <TAB> prefixo do Tag
//       apaga a linha (P3dLineGroup) só se ela não tem NENHUMA peça e NENHUM desenho ligado
//
// Cada troca é relatada na linha de comando. Uma troca que o Plant recusa é relatada e as outras seguem.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.ProcessPower.DataLinks;
using Autodesk.ProcessPower.DataObjects;
using Autodesk.ProcessPower.PlantInstance;
using Autodesk.ProcessPower.PnP3dObjects;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(PAG.Plant.Dados))]

namespace PAG.Plant
{
    public class Dados
    {
        static StringCollection Col(params string[] v)
        {
            var c = new StringCollection();
            c.AddRange(v);
            return c;
        }

        [CommandMethod("PAGDADOS")]
        public void Run()
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            var ed = doc.Editor;
            var r = ed.GetString(new PromptStringOptions("\nArquivo de trocas (PAGDADOS): ") { AllowSpaces = true });
            if (r.Status != PromptStatus.OK) return;
            string arq = r.StringResult.Trim().Trim('"');
            if (!File.Exists(arq)) { ed.WriteMessage($"\nPAGDADOS: arquivo não encontrado: {arq}"); return; }

            var linhas = new List<string[]>();
            foreach (var l in File.ReadAllLines(arq, Encoding.UTF8))
                if (l.Trim().Length > 0 && !l.StartsWith("#")) linhas.Add(l.Split('\t'));

            DataLinksManager dlm = PlantApplication.CurrentProject.ProjectParts["Piping"].DataLinksManager;
            PnPDatabase pdb = dlm.GetPnPDatabase();
            int ok = 0, falha = 0;

            // 1) propriedades das linhas
            foreach (var c in linhas.Where(x => x[0] == "LINHA" && x.Length >= 4))
            {
                foreach (PnPRow row in pdb.Tables["P3dLineGroup"].Select())
                {
                    string tag = row["Tag"] as string ?? "";
                    if (!tag.StartsWith(c[1], StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        dlm.SetProperties(row.RowId, Col(c[2]), Col(c[3]));
                        ed.WriteMessage($"\n  linha {tag}: {c[2]} = {c[3]}");
                        ok++;
                    }
                    catch (System.Exception e) { ed.WriteMessage($"\n  linha {tag}: RECUSADO {e.Message}"); falha++; }
                }
            }

            // 2) descrições das peças do desenho ativo
            var trocas = linhas.Where(x => x[0] == "DESC" && x.Length >= 4)
                               .GroupBy(x => x[1]).ToDictionary(g => g.Key, g => g.ToDictionary(x => x[2], x => x[3]));
            if (trocas.Count > 0)
            {
                var props = trocas.Keys.ToArray();
                var cont = new Dictionary<string, int>();
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                {
                    var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(doc.Database), OpenMode.ForRead);
                    foreach (ObjectId id in ms)
                    {
                        if (!(tr.GetObject(id, OpenMode.ForRead) is Part)) continue;
                        int rowId = dlm.FindAcPpRowId(id);
                        if (rowId <= 0) continue;
                        var atual = dlm.GetProperties(rowId, Col(props), true);
                        var nomes = new StringCollection();
                        var valores = new StringCollection();
                        for (int i = 0; i < props.Length; i++)
                            if (atual[i] != null && trocas[props[i]].TryGetValue(atual[i], out var novo))
                            {
                                nomes.Add(props[i]);
                                valores.Add(novo);
                            }
                        if (nomes.Count == 0) continue;
                        try
                        {
                            dlm.SetProperties(rowId, nomes, valores);
                            foreach (string n in nomes) cont[n] = (cont.TryGetValue(n, out var k) ? k : 0) + 1;
                            ok += nomes.Count;
                        }
                        catch (System.Exception e) { ed.WriteMessage($"\n  peça {id.Handle}: RECUSADO {e.Message}"); falha++; }
                    }
                    tr.Commit();
                }
                foreach (var kv in cont) ed.WriteMessage($"\n  {kv.Key}: {kv.Value} peças acentuadas");
            }

            // 3) desenho de teste: tira do projeto (o arquivo .dwg fica na pasta; não pode ser o desenho ativo)
            var prj = PlantApplication.CurrentProject.ProjectParts["Piping"];
            foreach (var c in linhas.Where(x => x[0] == "REMOVERDESENHO" && x.Length >= 2))
            {
                var alvo = prj.GetPnPDrawingFiles().FirstOrDefault(d =>
                    string.Equals(Path.GetFileName(d.AbsoluteFileName), c[1], StringComparison.OrdinalIgnoreCase));
                if (alvo == null) { ed.WriteMessage($"\n  desenho {c[1]}: não está no projeto"); continue; }
                if (string.Equals(alvo.AbsoluteFileName, doc.Name, StringComparison.OrdinalIgnoreCase))
                { ed.WriteMessage($"\n  desenho {c[1]}: é o desenho ativo, não removido"); falha++; continue; }
                try
                {
                    prj.RemovePnPDrawingFile(alvo);
                    ed.WriteMessage($"\n  desenho {c[1]}: tirado do projeto (arquivo mantido em {alvo.AbsoluteFileName})");
                    ok++;
                }
                catch (System.Exception e) { ed.WriteMessage($"\n  desenho {c[1]}: RECUSADO {e.Message}"); falha++; }
            }

            // 4) linhas vazias de teste
            foreach (var c in linhas.Where(x => x[0] == "APAGARLINHA" && x.Length >= 2))
            {
                foreach (PnPRow row in pdb.Tables["P3dLineGroup"].Select())
                {
                    string tag = row["Tag"] as string ?? "";
                    if (!tag.StartsWith(c[1], StringComparison.OrdinalIgnoreCase)) continue;
                    // as tabelas de relação não são acessíveis por pdb.Tables (TableDoesNotExist, ensaiado 04/11/2026):
                    // perguntar pelo DataLinksManager
                    int pecas, dwgs;
                    try
                    {
                        pecas = dlm.GetRelatedRowIds("P3dLineGroupPartRelationship", "LineGroup", row.RowId, "Part").Count;
                        dwgs = dlm.GetRelatedRowIds("P3dDrawingLineGroupRelationship", "LineGroup", row.RowId, "Drawing").Count;
                    }
                    catch (System.Exception e) { ed.WriteMessage($"\n  linha {tag}: mantida (relações não lidas: {e.Message})"); falha++; continue; }
                    if (pecas > 0 || dwgs > 0) { ed.WriteMessage($"\n  linha {tag}: mantida ({pecas} peças, {dwgs} desenhos)"); continue; }
                    try
                    {
                        pdb.StartTransaction();
                        row.Delete();
                        pdb.CommitTransaction();
                        ed.WriteMessage($"\n  linha {tag}: apagada (vazia)");
                        ok++;
                    }
                    catch (System.Exception e) { pdb.RollbackTransaction(); ed.WriteMessage($"\n  linha {tag}: RECUSADO {e.Message}"); falha++; }
                }
            }
            // v5 (04/11/2026): Delete + CommitTransaction ficou só na memória do Plant; o banco do projeto
            // (Piping.dcf) só recebe a exclusão com AcceptChanges
            if (linhas.Any(x => x[0] == "APAGARLINHA"))
            {
                try { pdb.AcceptChanges(); ed.WriteMessage("\n  banco do projeto atualizado (AcceptChanges)"); }
                catch (System.Exception e) { ed.WriteMessage($"\n  AcceptChanges RECUSADO {e.Message}"); falha++; }
            }
            ed.WriteMessage($"\nPAGDADOS: {ok} trocas gravadas, {falha} recusadas.");
        }
    }
}
