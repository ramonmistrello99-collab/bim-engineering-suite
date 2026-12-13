// PAG_Plant — PAGNOVODESENHO (06/11/2026): cria o desenho do MODELO 3D no projeto Plant aberto, sem o Project Manager
// (que pode ficar escondido/encaixado com largura zero). Faz o mesmo que "Plant 3D Drawings > New Drawing":
//   1. lê a pasta "Plant 3D Drawings" do projeto (pasta e modelo .dwt configurados no próprio projeto);
//   2. cria <pasta>\<nome>.dwg a partir do .dwt (banco lateral, sem abrir janela);
//   3. registra no projeto pela API do Plant (Project.AddPnPDrawingFile) e abre o desenho.
// Não apaga nem sobrescreve nada: se o arquivo já existir, para e avisa.

using System;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.ProcessPower.PlantInstance;
using Autodesk.ProcessPower.ProjectManager;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(PAG.Plant.Desenho))]

namespace PAG.Plant
{
    public class Desenho
    {
        [CommandMethod("PAGNOVODESENHO", CommandFlags.Session)]
        public void NovoDesenho()
        {
            var ed = AcApp.DocumentManager.MdiActiveDocument?.Editor;
            void Msg(string s) { if (ed != null) ed.WriteMessage("\n" + s); }
            try
            {
                if (PlantApplication.CurrentProject == null) { Msg("PAGNOVODESENHO: nenhum projeto Plant aberto."); return; }
                Project prj = PlantApplication.CurrentProject.ProjectParts["Piping"];
                // Ensaio 06/11/2026: no PipingProject, ProjectFiles devolve as SPECS e FindProjectFolderByPath devolve null; o desenho
                // do modelo do PRJ0001 está em PnPDrawings com PnPParentGuid = '' (raiz de "Plant 3D Drawings").
                // Então: pasta-mãe = raiz (guid vazio); pasta no disco = ProjectDwgDirectory do <parte>.xml do Piping.
                string raizProj = Path.GetDirectoryName(prj.ProjectXmlFile ?? "");
                string pastaMae = "";

                string nome = null;
                if (ed != null)
                {
                    var op = new PromptStringOptions("\nNome do desenho do modelo (sem .dwg): ") { AllowSpaces = true };
                    var r = ed.GetString(op);
                    if (r.Status != PromptStatus.OK) return;
                    nome = r.StringResult.Trim().Trim('"');
                }
                if (string.IsNullOrWhiteSpace(nome)) { Msg("PAGNOVODESENHO: nome vazio."); return; }
                if (nome.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase)) nome = nome.Substring(0, nome.Length - 4);

                string dir = Atributo(prj.ProjectXmlFile, "ProjectDwgDirectory", "directoryName");
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(Path.GetDirectoryName(dir.TrimEnd('\\'))))
                {
                    string rel = Atributo(prj.ProjectXmlFile, "ProjectDwgDirectory", "relativeDirectoryName");
                    dir = Path.Combine(raizProj, string.IsNullOrEmpty(rel) ? "Plant 3D Models" : rel);
                }
                Directory.CreateDirectory(dir);
                string arq = Path.Combine(dir, nome + ".dwg");
                if (File.Exists(arq)) { Msg("PAGNOVODESENHO: já existe " + arq + " — nada feito."); return; }

                // modelo .dwt: o da pasta; senão o do projeto (Project.xml ProjectDwtTemplateFile) procurado na pasta do
                // projeto e nas pastas de modelos/suporte do AutoCAD (FindFile)
                string dwt = null;
                foreach (var c in new[] { Atributo(prj.ProjectXmlFile, "ProjectDwtTemplateFile", "fileName"), TemplateDoProjeto(raizProj) })
                {
                    if (string.IsNullOrEmpty(c)) continue;
                    if (File.Exists(c)) { dwt = c; break; }
                    string noProj = Path.Combine(raizProj, Path.GetFileName(c));
                    if (File.Exists(noProj)) { dwt = noProj; break; }
                    try
                    {
                        string achado = HostApplicationServices.Current.FindFile(Path.GetFileName(c), HostApplicationServices.WorkingDatabase, FindFileHint.Default);
                        if (!string.IsNullOrEmpty(achado) && File.Exists(achado)) { dwt = achado; break; }
                    }
                    catch { }
                    string tpl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        @"Autodesk\Autodesk AutoCAD Plant 3D 2027\R26.0\enu\Template", Path.GetFileName(c));
                    if (File.Exists(tpl)) { dwt = tpl; break; }
                }
                if (dwt == null) { Msg("PAGNOVODESENHO: modelo .dwt do projeto não encontrado."); return; }
                Msg("PAGNOVODESENHO: pasta " + dir + " | modelo " + dwt);

                using (var db = new Database(false, true))
                {
                    db.ReadDwgFile(dwt, FileOpenMode.OpenForReadAndAllShare, true, "");
                    db.CloseInput(true);
                    db.SaveAs(arq, DwgVersion.Current);
                }

                bool jaExiste = false, xrefsIlegais = false;
                string guid = prj.AddPnPDrawingFile(arq, pastaMae, nome, ref jaExiste, ref xrefsIlegais);
                Msg("PAGNOVODESENHO: criado e registrado no projeto: " + arq + " (guid " + guid + ", já existia=" + jaExiste + ", xrefs ilegais=" + xrefsIlegais + ")");
                AcApp.DocumentManager.Open(arq, false);
            }
            catch (System.Exception ex)
            {
                Msg("PAGNOVODESENHO: ERRO " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // valor de um atributo de um elemento do XML da parte do projeto (ex.: ProjectDwgDirectory directoryName)
        static string Atributo(string xmlArq, string elemento, string atributo)
        {
            try
            {
                string xml = File.ReadAllText(xmlArq);
                var m = System.Text.RegularExpressions.Regex.Match(xml, "<" + elemento + "\\b[^>]*\\b" + atributo + "=\"([^\"]*)\"");
                return m.Success ? m.Groups[1].Value : null;
            }
            catch { return null; }
        }

        static string TemplateDoProjeto(string raizProj)
        {
            try
            {
                string xml = File.ReadAllText(Path.Combine(raizProj, "Project.xml"));
                var m = System.Text.RegularExpressions.Regex.Match(xml, "ProjectDwtTemplateFile\\s+fileName=\"([^\"]+)\"");
                return m.Success ? m.Groups[1].Value : null;
            }
            catch { return null; }
        }
    }
}
