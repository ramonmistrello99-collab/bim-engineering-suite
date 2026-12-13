// PAG_Plant — faixa "PAG Tubulação" no AutoCAD Plant 3D 2027 (05/11/2026): o fluxo Revit -> Plant -> emissão -> pasta do
// projeto em botões, na ordem de uso. Fluxo completo e regras: Plugins\Ferramentas\Plant3D_PAG\FLUXO_REVIT_PLANT3D.md.
//   Modelo:      Novo desenho (PAGNOVODESENHO) · Importar PCF (_PLANTPCFTOPIPE) · Ligar pontas (PAGCONECTAR) · Pontas soltas (PAGPONTAS)
//   Isométricos: Gerar isométricos (_PLANTPRODUCTIONISO, estilos Final_A3 / Final_A1) · Conferir listas (PAGCONFERIR)
//   Emissão:     Emitir (PAGEMITIR) · Publicar no OneDrive (PAGPUBLICAR) · Pasta da emissão (PAGPASTA)
//   Ajuda:       Fluxo (PAGFLUXO)
// Os passos de emissão rodam os scripts da pasta Plant3D_PAG numa janela do PowerShell (fica aberta com o resultado) e leem
// o PAG_Projeto.json da pasta do projeto aberto. A pasta dos scripts vem de PAG_Plant.raiz.txt (gravado pelo instalador ao
// lado da DLL); sem ele, Documentos\Projetos\Plugins\Ferramentas\Plant3D_PAG.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Input;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.ProcessPower.PlantInstance;
using Autodesk.Windows;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: ExtensionApplication(typeof(PAG.Plant.Fluxo))]
[assembly: CommandClass(typeof(PAG.Plant.Fluxo))]

namespace PAG.Plant
{
    public class Fluxo : IExtensionApplication
    {
        const string ABA = "PLANT RM 1.1";   // família RM 1.1: AS RM 1.1 (Advance Steel), RVT RM 1.1 (Revit), PLANT RM 1.1 (Plant 3D)
        const string ABA_ID = "PLANT_RM_11";

        // ------------------------------------------------------------------ faixa
        public void Initialize()
        {
            try
            {
                if (ComponentManager.Ribbon != null) CriaFaixa();
                else ComponentManager.ItemInitialized += AoIniciar;
            }
            catch { }
        }

        public void Terminate() { }

        static void AoIniciar(object s, RibbonItemEventArgs e)
        {
            if (ComponentManager.Ribbon == null) return;
            ComponentManager.ItemInitialized -= AoIniciar;
            CriaFaixa();
        }

        static void CriaFaixa()
        {
            var rb = ComponentManager.Ribbon;
            if (rb == null || rb.Tabs.Any(t => t.Id == ABA_ID)) return;
            var tab = new RibbonTab { Title = ABA, Id = ABA_ID };
            Painel(tab, "Tubulação - 1. Modelo",
                ("Novo\ndesenho", "PAGNOVODESENHO", "Cria o desenho do modelo 3D no projeto aberto (pasta e modelo .dwt do projeto) e abre; não precisa do Project Manager. Use uma vez por projeto, antes de importar os PCF."),
                SEP,
                ("Importar\nPCF", "_PLANTPCFTOPIPE", "PCF gerados pelo Revit (RVT RM 1.1 > Tubulação p/ Plant 3D): escolha a pasta pcf_<data> e todos os .pcf; depois clique em Ligar pontas."),
                ("Ligar\npontas", "PAGCONECTAR", "Liga as pontas que o PCF to Pipe deixou soltas (cria a junta: solda/rosca). Não move nem apaga peça."),
                SEP,
                ("Pontas\nsoltas", "PAGPONTAS", "Só relata quantas pontas soltas existem e onde (o normal é sobrar só os pontos de uso e o início do sistema)."));
            Painel(tab, "Tubulação - 2. Isométricos",
                ("Gerar\nisométricos", "_PLANTPRODUCTIONISO", "Create Production Iso: estilo Final_A3 para as linhas e Final_A1 para a linha complexa (linhasA1 do PAG_Projeto.json), Overwrite if existing."),
                SEP,
                ("Conferir\nlistas", "PAGCONFERIR", "Confere se a LISTA DE CORTE de cada isométrico está completa (o IsoGen esconde linhas que não cabem). Se acusar, baixe o MaxComponents do estilo e gere de novo."));
            Painel(tab, "Tubulação - 3. Emissão",
                ("Emitir", "PAGEMITIR", "Pede revisão, descrição e finalidade e roda a emissão completa (planta, cortes, isométrico geral, isométricos, listas, notas, escopo, lista de documentos) em Entrega\\REV_<rev>, e publica na pasta do projeto no OneDrive."),
                ("Publicar\nno OneDrive", "PAGPUBLICAR", "Atualiza a pasta do projeto no OneDrive (01 modelo Plant em zip, 02 Revit, 03 emissão, 4 PDFs na raiz) com uma emissão já feita."),
                SEP,
                ("Pasta da\nemissão", "PAGPASTA", "Abre a pasta Entrega do projeto."));
            Painel(tab, "Ajuda",
                ("Fluxo", "PAGFLUXO", "Abre o passo a passo Revit -> Plant 3D -> emissão (FLUXO_REVIT_PLANT3D.md)."));
            rb.Tabs.Add(tab);
        }

        // separador vertical entre grupos de botões do mesmo painel
        static readonly (string texto, string cmd, string dica) SEP = ("|", null, null);

        static void Painel(RibbonTab tab, string titulo, params (string texto, string cmd, string dica)[] botoes)
        {
            var src = new RibbonPanelSource { Title = titulo };
            foreach (var b in botoes)
            {
                if (b.cmd == null) { src.Items.Add(new RibbonSeparator { SeparatorStyle = RibbonSeparatorStyle.Line }); continue; }
                string nome = b.cmd.Trim('_');
                src.Items.Add(new RibbonButton
                {
                    Text = b.texto, ShowText = true, ShowImage = true, Size = RibbonItemSize.Large,
                    Orientation = System.Windows.Controls.Orientation.Vertical,
                    LargeImage = Icone(nome, 32), Image = Icone(nome, 16),
                    CommandParameter = b.cmd, CommandHandler = new Comando(), ToolTip = b.dica, Id = "PAG_" + nome
                });
            }
            tab.Panels.Add(new RibbonPanel { Source = src });
        }

        // ícones PNG em <pasta da DLL>\icones\<COMANDO>_32.png / _16.png (gerados por gerar_icones.ps1; o instalador copia)
        static System.Windows.Media.ImageSource Icone(string cmd, int tam)
        {
            try
            {
                string dir = Path.GetDirectoryName(typeof(Fluxo).Assembly.Location);
                string f = Path.Combine(dir, "icones", cmd + "_" + tam + ".png");
                if (!File.Exists(f)) return null;
                var img = new System.Windows.Media.Imaging.BitmapImage();
                img.BeginInit();
                img.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;   // não trava o arquivo
                img.UriSource = new Uri(f, UriKind.Absolute);
                img.EndInit();
                img.Freeze();
                return img;
            }
            catch { return null; }
        }

        sealed class Comando : ICommand
        {
            public event EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object p) => true;
            public void Execute(object p)
            {
                var doc = AcApp.DocumentManager.MdiActiveDocument;
                string cmd = (p as RibbonButton)?.CommandParameter as string;
                if (doc != null && !string.IsNullOrEmpty(cmd)) doc.SendStringToExecute("\x1B\x1B" + cmd + " ", true, false, true);
            }
        }

        // ------------------------------------------------------------------ comandos
        static Editor Ed => AcApp.DocumentManager.MdiActiveDocument?.Editor;

        static string Ferramentas
        {
            get
            {
                string dir = Path.GetDirectoryName(typeof(Fluxo).Assembly.Location) ?? "";
                try { string t = File.ReadAllText(Path.Combine(dir, "PAG_Plant.raiz.txt")).Trim(); if (Directory.Exists(t)) return t; } catch { }
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Projetos", "Plugins", "Ferramentas", "Plant3D_PAG");
            }
        }

        static string PastaProjeto()
        {
            try { return PlantApplication.CurrentProject?.ProjectFolderPath; } catch { return null; }
        }

        static bool TemProjeto(out string proj)
        {
            proj = PastaProjeto();
            if (string.IsNullOrEmpty(proj) || !Directory.Exists(proj)) { Ed?.WriteMessage("\nPAG: nenhum projeto Plant 3D aberto."); return false; }
            if (!File.Exists(Path.Combine(proj, "PAG_Projeto.json")))
            {
                Ed?.WriteMessage("\nPAG: o projeto não tem PAG_Projeto.json. Crie com novo_projeto_plant.ps1 (ou copie modelo_projeto\\PAG_Projeto.json e preencha). Ver Fluxo.");
                return false;
            }
            return true;
        }

        static string Pede(string rotulo, string padrao)
        {
            var po = new PromptStringOptions("\n" + rotulo + " <" + padrao + ">: ") { AllowSpaces = true };
            var r = Ed.GetString(po);
            if (r.Status != PromptStatus.OK) return null;
            return string.IsNullOrWhiteSpace(r.StringResult) ? padrao : r.StringResult.Trim();
        }

        /// <summary>Roda um script da pasta Plant3D_PAG numa janela do PowerShell que fica aberta com o resultado.</summary>
        static void Script(string nome, string argumentos)
        {
            string ps1 = Path.Combine(Ferramentas, nome);
            if (!File.Exists(ps1)) { Ed?.WriteMessage("\nPAG: não achei " + ps1); return; }
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NoExit -File \"" + ps1 + "\" " + argumentos) { UseShellExecute = true, WorkingDirectory = Ferramentas };
            Process.Start(psi);
            Ed?.WriteMessage("\nPAG: " + nome + " rodando na janela do PowerShell (o Plant continua livre).");
        }

        static string A(string s) => "\"" + (s ?? "").Replace("\"", "'") + "\"";

        [CommandMethod("PAGCONFERIR")]
        public static void Conferir()
        {
            if (!TemProjeto(out string proj)) return;
            Script("emissao.ps1", "-Projeto " + A(proj) + " -SoConferir");
        }

        [CommandMethod("PAGEMITIR")]
        public static void Emitir()
        {
            if (!TemProjeto(out string proj)) return;
            Ed.WriteMessage("\nPAG: antes, gere os isométricos (Final_A3/Final_A1), salve o modelo e confira as listas.");
            string rev = Pede("Revisão (A, B, 0, 1...)", "A"); if (rev == null) return;
            bool zero = rev != "A" && rev.All(char.IsDigit);
            string desc = Pede("Descrição da revisão", zero ? "EMITIDO PARA CONSTRUÇÃO" : "EMITIDO PARA APROVAÇÃO"); if (desc == null) return;
            string fin = Pede("Finalidade", zero ? "CONSTRUÇÃO" : "APROVAÇÃO"); if (fin == null) return;
            Script("emissao.ps1", "-Projeto " + A(proj) + " -Rev " + A(rev) + " -RevDescricao " + A(desc) + " -Finalidade " + A(fin));
        }

        [CommandMethod("PAGPUBLICAR")]
        public static void Publicar()
        {
            if (!TemProjeto(out string proj)) return;
            var revs = Directory.Exists(Path.Combine(proj, "Entrega")) ? Directory.GetDirectories(Path.Combine(proj, "Entrega"), "REV_*").Select(d => Path.GetFileName(d).Substring(4)).ToArray() : new string[0];
            if (revs.Length == 0) { Ed.WriteMessage("\nPAG: nenhuma emissão em Entrega\\REV_*: clique em Emitir primeiro."); return; }
            string rev = Pede("Revisão a publicar (" + string.Join(", ", revs) + ")", revs.Last()); if (rev == null) return;
            Script("emissao.ps1", "-Projeto " + A(proj) + " -Rev " + A(rev) + " -SoPublicar");
        }

        [CommandMethod("PAGPASTA")]
        public static void Pasta()
        {
            string proj = PastaProjeto();
            if (string.IsNullOrEmpty(proj)) { Ed?.WriteMessage("\nPAG: nenhum projeto Plant 3D aberto."); return; }
            string e = Path.Combine(proj, "Entrega");
            Process.Start(new ProcessStartInfo("explorer.exe", A(Directory.Exists(e) ? e : proj)) { UseShellExecute = true });
        }

        [CommandMethod("PAGFLUXO")]
        public static void Ajuda()
        {
            string f = Path.Combine(Ferramentas, "FLUXO_REVIT_PLANT3D.md");
            if (!File.Exists(f)) { Ed?.WriteMessage("\nPAG: não achei " + f); return; }
            try { Process.Start(new ProcessStartInfo(f) { UseShellExecute = true }); }
            catch { Process.Start(new ProcessStartInfo("notepad.exe", A(f)) { UseShellExecute = true }); }
        }
    }
}
