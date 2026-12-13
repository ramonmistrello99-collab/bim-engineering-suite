using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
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
        // Open progress for interactive ribbon commands; API calls remain without UI.
        static void StartPlatform(string mode){PlatformExecutor.Start(mode);Ribbon.Requery();PlatformProgress.Show();}
        [CommandMethod("RMV1","RMV1_VERIFICAR",CommandFlags.Modal)] public void Verify()=>Run(()=>{Profile("RMV1_VERIFICAR");if(Platform())StartPlatform("verify");else Report(Runtime.Verify());});
        // 30/10/2026: no tanque a segunda metade do Gerar (planificação + lista) roda num COMANDO novo (RMV1_GERARFIM, enviado ao AS pelo embrulho do arranjo ao terminar):
        // ExecuteInCommandContextAsync chamado de dentro do Idle, logo depois de esperar o processo do arranjo, às vezes nunca executava o callback
        // (o Gerar parava em silêncio, ensaios limpo6, limpo10-12). Um comando começa num contexto de comando de verdade, como o primeiro passo.
        static Runtime.GenerateStep pendingStep;static bool pendingFull;
        /// <summary>Resultado do Gerar, ou null quando a segunda metade continua em RMV1_GERARFIM (tanque com arranjo geral).</summary>
        static async Task<object> GenerateStages(bool full=false)
        {
            Runtime.GenerateStep step=null;
            await AcApp.DocumentManager.ExecuteInCommandContextAsync(o=>{step=Runtime.GenerateStart(false);return Task.CompletedTask;},null);
            // tanque: arranjo geral (planta, elevações, isométrica, cortes, quadro de soldagem) entre as pranchas nativas e a planificação. O embrulho roda num
            // processo à parte e, ao terminar, manda ao AS o comando RMV1_GERARFIM (COM): é ele que conclui o arranjo e roda a segunda metade. Se o processo nem
            // sobe, segue direto para a segunda metade sem o arranjo.
            if(step.Early==null&&Runtime.ArranjoAtivo(step.P))
            {
                try
                {
                    pendingStep=step;pendingFull=full;
                    Runtime.GerarDiag(step.P,"arranjo: lançado (o embrulho envia RMV1_GERARFIM ao terminar)");
                    Runtime.ArranjoIniciar(step.P,"RMV1_GERARFIM");
                    return null;
                }
                catch(System.Exception error){pendingStep=null;step.Arranjo="Arranjo geral NÃO gerado: "+error.Message.Split('\n')[0]+" (as demais pranchas seguem).";}
            }
            return await FinishStages(step);
        }
        /// <summary>Segunda metade do Gerar: planificação FP + lista de materiais (e o que a lista desenha). O erro do callback vai para gerar-diag.log e é
        /// relançado fora dele (o AutoCAD pode engolir exceção do callback e deixar a Task sem terminar).</summary>
        static async Task<object> FinishStages(Runtime.GenerateStep step)
        {
            object generated=null;
            if(step.Early==null)Runtime.GerarDiag(step.P,"planificação e lista: início");
            System.Exception finishError=null;
            await AcApp.DocumentManager.ExecuteInCommandContextAsync(o=>
            {
                if(step.Early==null)Runtime.GerarDiag(step.P,"planificação e lista: callback entrou");
                try{generated=Runtime.GenerateFinish(step,false);}
                catch(System.Exception error){finishError=error;Runtime.GerarDiag(step.P,"planificação e lista: ERRO "+error);}
                return Task.CompletedTask;
            },null);
            if(finishError!=null)throw finishError;
            if(step.Early==null)Runtime.GerarDiag(step.P,"planificação e lista: fim");
            // tanque: nome das vistas dos detalhes, ANTES da lista (que sela o hash das folhas). Fora do callback: abrir a prancha para medir só funciona no
            // contexto de aplicação, como a medição da lista (dentro do contexto de comando o Open dá COMException; ensaio limpo23).
            if(step.Early==null&&Runtime.Issue().IncludeBom)Runtime.VistasNativas(step.P);
            return Runtime.Issue().IncludeBom?new{detail=Summary(generated),materials=Runtime.Materials(true)}:generated;
        }
        [CommandMethod("RMV1","RMV1_GERAR",CommandFlags.Session)] public async void Generate()
        {
            try{Profile("RMV1_GERAR");if(Platform())StartPlatform("generate");else{var result=await GenerateStages();if(result!=null)Report(result);}}
            catch(System.Exception error){Run(()=>throw error);}
        }
        /// <summary>Continuação do Gerar/Completo no tanque (ver GenerateStages); chamado só pelo próprio fluxo, sem pendência não faz nada.</summary>
        [CommandMethod("RMV1","RMV1_GERARFIM",CommandFlags.Session)] public async void GenerateFinishCommand()
        {
            try
            {
                var step=pendingStep;bool full=pendingFull;pendingStep=null;if(step==null)return;
                try
                {
                    var arranjo=Runtime.ArranjoConcluir(step.P);
                    Runtime.GerarDiag(step.P,"arranjo: concluído");
                    step.Arranjo="Arranjo geral: "+string.Join(", ",arranjo.Sheets.Select(s=>s.Code))+(arranjo.Scale!=""?" (escala "+arranjo.Scale+")":"")+(arranjo.OutsideBody.Count>0?"; fora do corpo e ignorados: "+string.Join(", ",arranjo.OutsideBody):"")+".";
                }
                catch(System.Exception error){step.Arranjo="Arranjo geral NÃO gerado: "+error.Message.Split('\n')[0]+" (as demais pranchas seguem).";Runtime.GerarDiag(step.P,step.Arranjo);}
                var result=await FinishStages(step);
                if(!full){Report(result);return;}
                var verified=Runtime.Verify();using var d=JsonDocument.Parse(JsonSerializer.Serialize(verified));
                if(!d.RootElement.GetProperty("complete").GetBoolean()){Report(verified);return;}
                AcApp.DocumentManager.MdiActiveDocument.SendStringToExecute("RMV1_ENTREGAR ",true,false,false);
            }
            catch(System.Exception error){Run(()=>throw error);}
        }
        [CommandMethod("RMV1","RMV1_LISTA",CommandFlags.Session)] public void Materials()=>Run(()=>{Profile("RMV1_LISTA");if(Platform())StartPlatform("materials");else Report(Runtime.Materials(true));});
        [CommandMethod("RMV1","RMV1_IMPORTAR",CommandFlags.Modal)] public void Adopt()=>Run(()=>{Profile("RMV1_IMPORTAR");Report(Runtime.Adopt());});
        [CommandMethod("RMV1","RMV1_ENTREGAR",CommandFlags.Session)] public void Deliver()=>Run(()=>{Profile("RMV1_ENTREGAR");if(Platform())StartPlatform("deliver");else Report(new{status=Runtime.Deliver(Python())});});
        [CommandMethod("RMV1","RMV1_COMPLETO",CommandFlags.Session)] public async void Full()
        {
            try{
            Profile("RMV1_COMPLETO");if(Platform()){StartPlatform("full");return;}
            var generated=await GenerateStages(true);if(generated==null)return;   // tanque: continua em RMV1_GERARFIM (que também confere e entrega)
            var verified=Runtime.Verify();
            using var d=JsonDocument.Parse(JsonSerializer.Serialize(verified));
            if(!d.RootElement.GetProperty("complete").GetBoolean()){Report(verified);return;}
            AcApp.DocumentManager.MdiActiveDocument.SendStringToExecute("RMV1_ENTREGAR ",true,false,false);
            }catch(System.Exception error){Run(()=>throw error);}
        }
        [CommandMethod("RMV1","RMV1_OBRA",CommandFlags.Modal)] public void Issue()=>Run(()=>
        {
            Salvo("RMV1_OBRA");PlatformExecutor.GuardIdle();Runtime.GuardSaved();var cfg=Runtime.Issue();using var f=new Forms.Form{Text="AS RM 1.1 — dados de emissão",Width=570,Height=560,StartPosition=Forms.FormStartPosition.CenterParent};
            var t=new Forms.TableLayoutPanel{Dock=Forms.DockStyle.Fill,ColumnCount=2,Padding=new Forms.Padding(15)};t.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Absolute,170));t.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent,100));
            Forms.TextBox Field(string label,string text){var l=new Forms.Label{Text=label,AutoSize=true,Padding=new Forms.Padding(0,6,0,6)};var b=new Forms.TextBox{Text=text,Dock=Forms.DockStyle.Top};t.Controls.Add(l);t.Controls.Add(b);return b;}
            var code=Field("Código do projeto",cfg.ProjectCode);var name=Field("Nome do projeto",cfg.ProjectName);var rev=Field("Revisão",cfg.Revision);
            // 30/10/2026 (tanque): carimbo igual ao da plataforma (CLIENTE, LOCAL, PROJ., DES.); opcionais
            var client=Field("Cliente",cfg.Client);var local=Field("Local",cfg.Location);var designer=Field("Projetista (PROJ.)",cfg.Designer);var detailer=Field("Desenhista (DES.)",cfg.Detailer);
            t.Controls.Add(new Forms.Label{Text="Finalidade",AutoSize=true});var purpose=new Forms.ComboBox{DropDownStyle=Forms.ComboBoxStyle.DropDownList,Dock=Forms.DockStyle.Top};
            // 28/10/2026 (ensaio, item 9): finalidade pela tabela N-381 (decisão do usuário), a MESMA lista do Cadastro da plataforma
            // (RMV1.Base.Painel.Finalidades); antes F/G/H tinham outros nomes aqui
            purpose.Items.AddRange(RMV1.Base.Painel.Finalidades.Itens);purpose.SelectedIndex=RMV1.Base.Painel.Finalidades.Indice(cfg.IssueType,1);t.Controls.Add(purpose);
            var bom=new Forms.CheckBox{Text="Atualizar listas ao gerar pranchas",Checked=cfg.IncludeBom,AutoSize=true};t.Controls.Add(bom);t.SetColumnSpan(bom,2);
            var bsave=new Forms.Button{Text="Salvar",AutoSize=true};bsave.Click+=(s,e)=>{string invalid=OptionsPolicy.IssueFileNameIssue(code.Text.Trim(),rev.Text.Trim());if(invalid!=null){Forms.MessageBox.Show(invalid,"AS RM 1.1 — dados de emissão");return;}   // 1.1.1: validado antes de gravar
                cfg.ProjectCode=code.Text.Trim();cfg.ProjectName=name.Text.Trim();cfg.Revision=rev.Text.Trim();cfg.Client=client.Text.Trim();cfg.Location=local.Text.Trim();cfg.Designer=designer.Text.Trim();cfg.Detailer=detailer.Text.Trim();cfg.IssueType=RMV1.Base.Painel.Finalidades.Codigo(purpose.SelectedIndex);cfg.IncludeBom=bom.Checked;Runtime.Save(Runtime.Model+".rmv1.obra.json",cfg);f.Close();};
            // item 9: a janela não tinha Cancelar (só o X); Cancelar/Esc fecham sem gravar nada
            var bcancel=new Forms.Button{Text="Cancelar",AutoSize=true,DialogResult=Forms.DialogResult.Cancel};
            var botoes=new Forms.FlowLayoutPanel{AutoSize=true,FlowDirection=Forms.FlowDirection.LeftToRight};botoes.Controls.Add(bsave);botoes.Controls.Add(bcancel);
            t.Controls.Add(botoes);t.SetColumnSpan(botoes,2);f.CancelButton=bcancel;f.Controls.Add(t);AcApp.ShowModalDialog(f);
        });
        [CommandMethod("RMV1","RMV1_MARCAS",CommandFlags.Modal)] public void Marks()=>Run(()=>{Salvo("RMV1_MARCAS");PlatformExecutor.GuardIdle();Runtime.GuardSaved();Report(FlowRunner.FillMissingMarks());});
        [CommandMethod("RMV1","RMV1_TAGS",CommandFlags.Session)] public void Tags()=>Run(()=>{if(!Platform())throw new InvalidOperationException("Atualizar tags vale para o perfil Plataforma e guarda-corpo. Abra Projeto > Perfil e opções, escolha esse perfil (Plataforma completa) e clique em Salvar opções. Nada foi executado.");StartPlatform("tags");});
        [CommandMethod("RMV1","RMV1_ANDAMENTO",CommandFlags.Session)] public void Progress()=>Run(()=>PlatformProgress.Show());
        [CommandMethod("RMV1","RMV1_RETOMAR",CommandFlags.Session)] public void Resume()=>Run(()=>{Salvo("RMV1_RETOMAR");PlatformExecutor.Resume();PlatformProgress.Show();});
        [CommandMethod("RMV1","RMV1_PASTA",CommandFlags.Modal)] public void Folder()=>Run(()=>
        {if(!File.Exists(Runtime.Model))throw new InvalidOperationException("Salve o modelo antes de abrir a pasta do projeto.");var p=FlowStore.Read(Runtime.Model);string platformConfig=Platform()?RMV1.Base.Painel.Obra.Achar(Runtime.Model):null;string folder=platformConfig!=null?Path.GetDirectoryName(platformConfig):p==null?Path.GetDirectoryName(Runtime.Model):Runtime.Output(p);Directory.CreateDirectory(folder);Process.Start(new ProcessStartInfo("explorer.exe",folder){UseShellExecute=true});});
        // Bounded local API used by deterministic native tests, never arbitrary code/reflection.
        [CommandMethod("RMV1","RMV1_API",CommandFlags.Session)] public async void Api()
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;var input=doc.Editor.GetString(new PromptStringOptions("\nPedido JSON AS RM 1.1: "){AllowSpaces=true});if(input.Status!=PromptStatus.OK)return;
            string file=input.StringResult.Trim().Trim('"');object result;
            try
            {
                using var j=JsonDocument.Parse(File.ReadAllText(file));var r=j.RootElement;
                if(!Path.GetFullPath(r.GetProperty("modelPath").GetString()).Equals(Path.GetFullPath(Runtime.Model),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Pedido pertence a outro modelo.");
                if(r.GetProperty("modelGuid").GetString()!=doc.Database.FingerprintGuid.ToString())throw new InvalidOperationException("GUID divergente.");
                string action=r.GetProperty("action").GetString();object data=action switch
                {
                    "inspect"=>new{modelPath=Runtime.Model,modelGuid=doc.Database.FingerprintGuid.ToString(),inventory=Runtime.Inventory(),sheets=Runtime.RegisteredSheets()},
                    "adopt"=>Runtime.Adopt(),"materials-plan"=>Runtime.Materials(false),"materials-apply"=>Runtime.Materials(true),
                    "generate"=>await GenerateStages(),"verify"=>Runtime.Verify(),_=>throw new InvalidOperationException("Ação não permitida.")
                };result=new{success=true,data};
            }
            catch(System.Exception e){result=new{success=false,error=e.ToString()};}
            Runtime.Save(file+".result.json",result);doc.Editor.WriteMessage("\nAS RM 1.1: "+file+".result.json\n");
        }
    }
}
