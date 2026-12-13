using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Windows;
using RMV1.Fluxos;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using Forms=System.Windows.Forms;

namespace RMV1
{
    public sealed partial class Commands
    {
        // Chapas de caldeiraria do Revit (PAG_Chapas): API para virolas/anéis; cones pelo comando nativo do AS, encadeado em RMV1_CHAPAS_POS
        [CommandMethod("RMV1","RMV1_CHAPAS",CommandFlags.Modal)] public void Plates()=>Run(()=>
        {
            PlatformExecutor.GuardIdle();var ed=AcApp.DocumentManager.MdiActiveDocument.Editor;
            // 28/10/2026 (ensaio, item 15): DWG nunca salvo = recusa antes de tudo (o .pagchapas.json fica ao lado do arquivo)
            if(!File.Exists(Runtime.Model))throw new InvalidOperationException(PAGold.Chapas.Gerador.ArquivoNaoSalvo);
            // item 7: o diálogo abre na pasta do DWG (o do AutoCAD reabria na última pasta usada)
            string plano=PlanoDialogo.Escolher("Plano de chapas exportado do Revit (JSON)");if(plano==null)return;
            bool sujoAntes=SalvarModelo.Sujo(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD")));
            string resultado=PAGold.Chapas.Gerador.ProcessaPlano(plano,"RMV1_CHAPAS_POS",sujoAntes);
            ed.WriteMessage("\nAS RM 1.1 chapas:\n"+resultado+"\n");
            if(PAGold.Chapas.ConeNativo.Encadeou(resultado))return;   // cones/formas gerais: o resumo vem no fim da cadeia (RMV1_CHAPAS_POS)
            FimChapas(plano,resultado.Replace("\r\n","\n").Split('\n').ToList(),null,sujoAntes);
        });
        /// <summary>28/10/2026 (ensaio, itens 1 e 6): resumo por ITEM (PAGold.Chapas.ResumoChapas) e, se foi este comando que alterou o
        /// modelo (estava salvo antes), QSAVE: o próximo botão não fica travado pedindo para salvar.</summary>
        static void FimChapas(string plano,List<string> linhas,string detalhe,bool sujoAntes)
        {
            string texto;try{texto=PAGold.Chapas.ResumoChapas.Montar(File.ReadAllText(plano),linhas,detalhe);}catch(System.Exception e){texto="Não foi possível montar o resumo ("+e.Message+"). Confira o histórico de comandos (F2).";}
            var doc=AcApp.DocumentManager.MdiActiveDocument;string salvo="";
            if(doc!=null&&SalvarModelo.SalvarNoFim(sujoAntes,Convert.ToInt32(AcApp.GetSystemVariable("DBMOD")),File.Exists(Runtime.Model)))
            {
                try{doc.Editor.Command("_.QSAVE");salvo="\n\nModelo salvo (QSAVE) depois da importação.";}catch(System.Exception e){salvo="\n\nO modelo NÃO foi salvo ("+e.Message+"): salve com Ctrl+S.";}
            }
            else if(sujoAntes)salvo="\n\nO modelo já tinha alterações suas antes da importação: não foi salvo automaticamente. Salve com Ctrl+S quando conferir.";
            ResultadoJanela.MostrarTexto("Chapas do Revit",texto+salvo,texto.Contains("ERRO - "));
        }
        [CommandMethod("RMV1","RMV1_PREPARAR_SMLX",CommandFlags.Modal)] public void PrepareSmlx()=>Run(()=>
        {
            PlatformExecutor.GuardIdle();
            using var entrada=new Forms.OpenFileDialog{Title="Escolha o SMLX exportado do Revit",Filter="Arquivo SMLX (*.smlx)|*.smlx",CheckFileExists=true};
            if(entrada.ShowDialog()!=Forms.DialogResult.OK)return;
            using var plano=new Forms.OpenFileDialog{Title="Escolha o plano JSON do mesmo projeto",Filter="Plano do Revit (*.json)|*.json",CheckFileExists=true,InitialDirectory=Path.GetDirectoryName(entrada.FileName)};
            if(plano.ShowDialog()!=Forms.DialogResult.OK)return;
            // 28/10/2026 (ensaio, item 20): plano sem anel/cone avisado já aqui (antes só no fim, depois de 3 arquivos e da pergunta)
            string semNada=PrepararSmlx.ConferePlano(File.ReadAllText(plano.FileName));
            // 31/10/2026: plano sem anel/cone (plataforma) pode ter anel calandrado quase fechado - pergunta se fecha em 360° antes de desistir
            bool soAneis=false;
            if(semNada==PrepararSmlx.SEM_ANEL_CONE)
            {
                if(Forms.MessageBox.Show(PrepararSmlx.PERGUNTA_SO_ANEIS,"AS RM 1.1 — anéis calandrados",Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Question,Forms.MessageBoxDefaultButton.Button1)!=Forms.DialogResult.Yes)
                {AcApp.ShowAlertDialog("AS RM 1.1 — Preparar SMLX\n"+semNada);return;}
                soAneis=true;
            }
            else if(semNada!=null){AcApp.ShowAlertDialog("AS RM 1.1 — Preparar SMLX\n"+semNada);return;}
            using var saida=new Forms.SaveFileDialog{Title="Salvar cópia preparada",Filter="Arquivo SMLX (*.smlx)|*.smlx",InitialDirectory=Path.GetDirectoryName(entrada.FileName),FileName=Path.GetFileNameWithoutExtension(entrada.FileName)+" - preparado.smlx",OverwritePrompt=false};
            if(saida.ShowDialog()!=Forms.DialogResult.OK)return;
            bool fechar=!soAneis&&Forms.MessageBox.Show("As cantoneiras quase fechadas deste modelo devem completar 360°?\n\nSe escolher Sim, a cópia poderá remover dois cortes de extremidade de cantoneiras identificadas junto ao tanque. Confira as emendas e conexões depois de importar. O arquivo original será preservado.","AS RM 1.1 — cantoneiras",Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Question,Forms.MessageBoxDefaultButton.Button2)==Forms.DialogResult.Yes;
            string helper=Path.Combine(Path.GetDirectoryName(typeof(Commands).Assembly.Location),"scripts","corrigir_smlx_chapas.py");
            if(!File.Exists(helper))throw new InvalidOperationException("A ferramenta de preparo do SMLX não foi encontrada. Confira a instalação.");
            var start=new ProcessStartInfo(Python()){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=System.Text.Encoding.UTF8,StandardErrorEncoding=System.Text.Encoding.UTF8};
            foreach(string argumento in new[]{"-I","-X","utf8",helper,entrada.FileName,plano.FileName,saida.FileName})start.ArgumentList.Add(argumento);
            if(fechar)start.ArgumentList.Add("--fechar-cantoneiras");
            else if(soAneis)start.ArgumentList.Add("--fechar-aneis");
            using var process=Process.Start(start)??throw new InvalidOperationException("Não foi possível iniciar o preparo do SMLX.");
            var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
            if(!process.WaitForExit(60000))throw new InvalidOperationException("O preparo ainda não terminou. Confira o arquivo de saída antes de tentar novamente.");
            string erros=stderr.GetAwaiter().GetResult();string texto=stdout.GetAwaiter().GetResult();
            if(process.ExitCode!=0)throw new InvalidOperationException(erros.Trim());
            // 28/10/2026 (ETAPAS.md, E-FRAGIL): os avisos do script (chapa anel/cone do plano fora da conferência dos arcos) aparecem no
            // diálogo e, completos, no histórico de comandos; antes o diálogo mostrava só as contagens (RMV1_PrepararSmlx.cs, função pura)
            var (dialogo,historico)=PrepararSmlx.Mensagens(saida.FileName,texto,erros);
            AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage(historico);
            AcApp.ShowAlertDialog(dialogo);
        });
        // Escada marinheiro (PAG_MarinheiroGerador): joint nativo CageLadder pelo comando do AS, encadeado em RMV1_MARINHEIRO_POS
        [CommandMethod("RMV1","RMV1_MARINHEIRO",CommandFlags.Modal)] public void Ladders()=>Run(()=>
        {
            PlatformExecutor.GuardIdle();var ed=AcApp.DocumentManager.MdiActiveDocument.Editor;
            string plano=PlanoDialogo.Escolher("Plano exportado do Revit (JSON) com as escadas marinheiro");if(plano==null)return;   // 28/10/2026 (ensaio, item 7)
            string msg=PAGold.Marinheiro.Gerador.GeraPlano(plano,"RMV1_MARINHEIRO_POS");
            ed.WriteMessage("\nAS RM 1.1 escada marinheiro:\n"+msg+"\n");
            if(!msg.StartsWith("criando"))ResultadoJanela.Mostrar("Escada marinheiro",msg);   // item 5: sem escada nova, o resultado acaba aqui
        });
        [CommandMethod("RMV1","RMV1_MARINHEIRO_POS",CommandFlags.Modal)] public void LaddersNext()=>Run(()=>
        {
            var ed=AcApp.DocumentManager.MdiActiveDocument.Editor;var r=ed.GetString(new PromptStringOptions("\nEstado: "){AllowSpaces=true});if(r.Status!=PromptStatus.OK)return;
            string msg=PAGold.Marinheiro.Gerador.Pos(r.StringResult);ed.WriteMessage("\nAS RM 1.1 escada marinheiro:\n"+msg+"\n");
            if(!msg.StartsWith("criando"))ResultadoJanela.Mostrar("Escada marinheiro",msg);   // 28/10/2026 (ensaio, item 5)
        });
        // 06/11/2026 (alçapão novo, eixo vertical em gonzos): refaz SÓ o alçapão das escadas do plano que já existem no modelo, sem
        // recriar a escada (gaiola, degraus e marcas das outras peças ficam). Pede o caminho do plano na linha de comando.
        [CommandMethod("RMV1","RMV1_MARINHEIRO_ALCAPAO",CommandFlags.Modal)] public void LadderHatch()=>Run(()=>
        {
            PlatformExecutor.GuardIdle();var ed=AcApp.DocumentManager.MdiActiveDocument.Editor;
            var r=ed.GetString(new PromptStringOptions("\nPlano do Revit (JSON) com as escadas marinheiro: "){AllowSpaces=true});if(r.Status!=PromptStatus.OK)return;
            string msg=PAGold.Marinheiro.Gerador.RefazAlcapao(r.StringResult.Trim().Trim('"'));
            ed.WriteMessage("\nAS RM 1.1 alçapão da escada marinheiro:\n"+msg+"\n");
        });
        // Folhas de planificação das chapas PAGCH (PAG_Chapas.Detalhamento): NC do AS + gerador Python + desenhador R.M.V1 + QA
        [CommandMethod("RMV1","RMV1_CHAPAS_DETALHAR",CommandFlags.Modal)] public void PlatesDetail()=>Run(()=>
        {
            Salvo("RMV1_CHAPAS_DETALHAR");PlatformExecutor.GuardIdle();Runtime.GuardSaved();var t=PlanificacaoFlow.Tools();   // botão avulso (numera se preciso); no passo a passo é o grupo "planificacao"
            string detalhe=PAGold.Chapas.Detalhamento.Executa(t.Python,t.Script,t.Qa,t.Prototype);
            // 28/10/2026 (ensaio, item 1): o modelo estava salvo (Salvo/GuardSaved acima); o que ficou sujo é deste comando -> QSAVE,
            // senão o próximo botão pedia para salvar
            if(SalvarModelo.SalvarNoFim(false,Convert.ToInt32(AcApp.GetSystemVariable("DBMOD")),File.Exists(Runtime.Model)))AcApp.DocumentManager.MdiActiveDocument.Editor.Command("_.QSAVE");
            Report(new{status="Folhas de planificação das chapas geradas.",detail=detalhe});   // Summary espera objeto (com string dava erro no fim, 22/10)
        });
        [CommandMethod("RMV1","RMV1_CHAPAS_POS",CommandFlags.Modal)] public void PlatesNext()=>Run(()=>
        {
            var ed=AcApp.DocumentManager.MdiActiveDocument.Editor;var r=ed.GetString(new PromptStringOptions("\nEstado: "){AllowSpaces=true});if(r.Status!=PromptStatus.OK)return;
            string msg=PAGold.Chapas.ConeNativo.ConePos(r.StringResult);ed.WriteMessage("\nAS RM 1.1 chapas: "+msg+"\n");
            // 28/10/2026 (ensaio, item 6): resumo por ITEM em vez dos UniqueIds e das iterações do cone (essas ficam no .fim.txt)
            if(msg.StartsWith("concluído")){var fim=PAGold.Chapas.ConeNativo.Fim(r.StringResult);FimChapas(fim.Plano,fim.Linhas,fim.Detalhe,fim.SujoAntes);}
        });
    }
}
