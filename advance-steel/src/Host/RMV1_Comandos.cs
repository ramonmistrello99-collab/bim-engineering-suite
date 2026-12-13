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
        static bool Platform()=>FlowStore.Read(Runtime.Model)?.ActiveProfile=="PLATAFORMA_GUARDA_CORPO";
        // 26/10/2026 (1.1.1): sem perfil salvo, 1 Verificar / 2 Gerar / 3 Entregar / 4 Fluxo completo / Lista / Aproveitar
        // criavam em silêncio o perfil "Tanque" com o modelo inteiro e seguiam (pranchas de tanque num modelo de plataforma ou
        // chute, por ordem errada de cliques). Agora: guarda de execução + pedido explícito do tipo de trabalho; nada é gerado.
        // Cadastro antigo (.pagfluxo.json) continua sendo importado por EnsureConfig.
        static FlowProject Profile(string comando)
        {
            Salvo(comando);PlatformExecutor.GuardIdle();Runtime.GuardSaved();
            if(FlowStore.Read(Runtime.Model)==null&&!File.Exists(Runtime.Model+".pagfluxo.json"))
                throw new InvalidOperationException("Escolha primeiro o tipo de trabalho deste modelo: Projeto > Perfil e opções (estrutura, plataforma, tanque ou chute) e clique em Salvar opções.\nNada foi gerado nem alterado.");
            return Runtime.EnsureConfig(true);
        }
        static void Legacy(string cmd)=>AcApp.DocumentManager.MdiActiveDocument.SendStringToExecute(cmd+" ",true,false,false);
        // 28/10/2026 (ensaio, item 1): ComandoInterrompido = o usuário respondeu Não ao salvar, ou o comando foi repetido depois do
        // QSAVE; só a linha de comando, sem janela de erro.
        static void Run(Action action){try{action();}catch(ComandoInterrompido e){AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nAS RM 1.1: "+e.Message+"\n");}catch(System.Exception e){AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nAS RM 1.1: "+e.Message+"\n");AcApp.ShowAlertDialog("AS RM 1.1\n"+e.Message);}}
        /// <summary>28/10/2026 (ensaio, item 1): o AS marca o DWG como alterado ao abrir (DBMOD 5) e o botão seguinte só dizia "Salve o
        /// modelo...". Agora pergunta (SalvarModelo.Pergunta): Sim = QSAVE e segue (em comando de sessão o QSAVE vai para a fila e
        /// o mesmo comando é repetido); Não = nada é feito. Nunca durante uma execução (GuardIdle antes de salvar).</summary>
        static void Salvo(string comando)
        {
            PlatformExecutor.GuardIdle();
            var doc=AcApp.DocumentManager.MdiActiveDocument;if(doc==null)return;
            switch(SalvarModelo.Decidir(File.Exists(Runtime.Model),Convert.ToInt32(AcApp.GetSystemVariable("DBMOD"))))
            {
                case SalvarDecisao.Seguir:return;
                case SalvarDecisao.SemArquivo:throw new InvalidOperationException(SalvarModelo.SemArquivo);
            }
            if(Forms.MessageBox.Show(SalvarModelo.Pergunta,SalvarModelo.Titulo,Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Question,Forms.MessageBoxDefaultButton.Button1)!=Forms.DialogResult.Yes)
                throw new ComandoInterrompido(SalvarModelo.NaoSalvo);
            if(AcApp.DocumentManager.IsApplicationContext){doc.SendStringToExecute(SalvarModelo.Fila(comando),true,false,false);throw new ComandoInterrompido(SalvarModelo.Repetindo);}
            doc.Editor.Command("_.QSAVE");
            if(SalvarModelo.Sujo(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD"))))throw new InvalidOperationException(SalvarModelo.NaoConfirmado);
        }
        static string Summary(object value)
        {
            using var d=JsonDocument.Parse(JsonSerializer.Serialize(value));var root=d.RootElement;var lines=new List<string>();
            if(root.TryGetProperty("status",out var st))lines.Add(st.ToString());
            if(root.TryGetProperty("complete",out var c))lines.Add(c.GetBoolean()?"Conferência concluída.":"Há pendências para conferir.");
            void Items(JsonElement obj,string key){if(obj.TryGetProperty(key,out var a)&&a.ValueKind==JsonValueKind.Array)lines.AddRange(a.EnumerateArray().Select(x=>x.ToString()));}
            Items(root,"issues");Items(root,"Errors");Items(root,"EmissionPending");
            if(root.TryGetProperty("plan",out var p))Items(p,"Blockers");
            if(root.TryGetProperty("detail",out var detail))lines.Add(detail.ToString());
            if(root.TryGetProperty("Message",out var message))lines.Add(message.ToString());
            if(root.TryGetProperty("materials",out var m)&&m.ValueKind==JsonValueKind.Object){Items(m,"Errors");Items(m,"EmissionPending");if(m.TryGetProperty("ReadbackVerified",out var rb)&&rb.GetBoolean())lines.Add("Listas de materiais conferidas nos DWG.");}
            if(root.TryGetProperty("GlobalRows",out var rows))lines.Add(rows.GetArrayLength()+" itens na lista de materiais.");
            return string.Join("\r\n",lines.DefaultIfEmpty("Operação registrada. Consulte a pasta do projeto."));
        }
        static void Report(object value)
        {
            using var f=new Forms.Form{Text="AS RM 1.1 — resultado",Width=760,Height=600,StartPosition=Forms.FormStartPosition.CenterParent};
            var box=new Forms.TextBox{Multiline=true,ReadOnly=true,ScrollBars=Forms.ScrollBars.Vertical,Dock=Forms.DockStyle.Fill,Text=Summary(value),Font=new System.Drawing.Font("Segoe UI",10)};
            var close=new Forms.Button{Text="Fechar",Dock=Forms.DockStyle.Bottom,Height=38};close.Click+=(s,e)=>f.Close();f.Controls.Add(box);f.Controls.Add(close);AcApp.ShowModalDialog(f);
        }
        static string Python()
        {
            string path=Runtime.Dependency("pythonExecutable");if(!File.Exists(path))throw new InvalidOperationException("Python configurado não encontrado. Verifique dependencias.json do AS RM 1.1.");return path;
        }
        [CommandMethod("RMV1","RMV1",CommandFlags.Modal)] public void Panel()=>Run(()=>{Ribbon.Create();Options();});
        [CommandMethod("RMV1","RMV1_OPCOES",CommandFlags.Modal)] public void Options()=>Run(()=>
        {
            // 1.1.1: na 1ª vez o perfil inicial fica só em memória; Cancelar não grava nada (antes gravava "Tanque" e o
            // 2 Gerar seguinte detalhava como tanque). Cadastro existente/antigo (.pagfluxo.json) segue por EnsureConfig.
            Salvo("RMV1_OPCOES");PlatformExecutor.GuardIdle();Runtime.GuardSaved();
            // 28/10/2026 (ensaio, item 3): 1ª vez = perfil sugerido pelo conteúdo do DWG, com o aviso no topo da janela
            bool draft=FlowStore.Read(Runtime.Model)==null&&!File.Exists(Runtime.Model+".pagfluxo.json");string suggested=null;
            var p=draft?Runtime.DraftConfig(out suggested):Runtime.EnsureConfig(true);
            while(true){
                using var f=draft?new FlowOptionsForm(p,OptionsPolicy.SuggestionText(suggested),suggested==null):new FlowOptionsForm(p);var result=AcApp.ShowModalDialog(f);
                if(f.PieceSelectionRequested){
                    var handles=NativeModel.Selection(p.Active.Assemblies||p.Active.ConnectionSheets);
                    if(handles!=null){p.Active.Handles=handles;p.Active.WholeModel=false;}
                    continue;
                }
                if(result!=Forms.DialogResult.OK)return;
                string issue=OptionsPolicy.SaveIssue(p.Active);if(issue!=null){AcApp.ShowAlertDialog("AS RM 1.1 — opções\n"+issue);continue;}
                if(p.Active.WholeModel)p.Active.Handles=FlowPolicy.ScopeWithDevelopments(p.Active,NativeModel.Read().Parts);
                FlowStore.Save(p);
                AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nAS RM 1.1: opções salvas - perfil "+FlowPolicy.Name(p.ActiveProfile)+". "+NextStep(p)+"\n");return;
            }
        });
        /// <summary>Próximo passo sugerido depois de salvar as opções (texto curto para a linha de comando).</summary>
        static string NextStep(FlowProject p)=>OptionsPolicy.UsesPlatformPipeline(p.ActiveProfile)
            ?(RMV1.Base.Painel.Obra.Achar(Runtime.Model)==null?"Próximo passo: Projeto > Cadastro da plataforma.":"Próximo passo: 2 Gerar pranchas (ou 4 Fluxo completo).")
            :"Próximo passo: 2 Gerar pranchas.";
        // 26/10/2026: "Cadastro da plataforma" em perfil de tanque/chute/estrutura caía no RMV1F_CONFIG antigo, que abre a
        // MESMA janela de opções mas ignora "Escolher peças…" (a janela fechava sem selecionar nada) e grava o escopo
        // por outra regra. Agora: perfil de plataforma (ou ainda sem perfil) -> cadastro da plataforma; demais perfis ->
        // explica e abre Perfil e opções, que trata seleção e escopo corretamente. RMV1P_CONFIG continua disponível.
        [CommandMethod("RMV1","RMV1_CADASTRO",CommandFlags.Session)] public void Register()=>Run(()=>
        {
            // 1.1.1: o cadastro é gravado no arquivo-fonte da obra; durante uma execução isso invalidava a retomada e,
            // no fluxo antigo, podia sobrescrever ga_tabelas gravadas pelo arranjo. Recusado enquanto houver execução.
            PlatformExecutor.GuardIdle();
            if(!File.Exists(Runtime.Model))throw new InvalidOperationException("Salve o modelo (DWG) antes de cadastrar a obra: o cadastro fica ao lado do arquivo.");
            var project=FlowStore.Read(Runtime.Model);
            if(project==null||OptionsPolicy.UsesPlatformPipeline(project.ActiveProfile)){Legacy("RMV1P_CONFIG");return;}
            AcApp.ShowAlertDialog("AS RM 1.1 — cadastro\nO Cadastro da plataforma vale para o perfil \"Plataforma e guarda-corpo\" (Plataforma completa).\nEste modelo está no perfil "+FlowPolicy.Name(project.ActiveProfile)+": os dados da emissão ficam em Projeto > Dados de emissão e o escopo em Perfil e opções.\n\nA janela Perfil e opções será aberta agora.");
            Legacy("RMV1_OPCOES");
        });
        // 26/10/2026: botão "Escolher peças" com as mesmas guardas dos demais (execução ativa, modelo salvo, perfil).
        // Antes chamava RMV1F_ESCOPO, cuja mensagem no perfil de plataforma apontava para uma aba "BIM Engineering Suite" inexistente.
        [CommandMethod("RMV1","RMV1_ESCOPO",CommandFlags.Modal|CommandFlags.UsePickSet)] public void ChooseParts()=>Run(()=>
        {
            Salvo("RMV1_ESCOPO");PlatformExecutor.GuardIdle();Runtime.GuardSaved();
            var project=FlowStore.Read(Runtime.Model)??throw new InvalidOperationException("Escolha primeiro o tipo de trabalho em Projeto > Perfil e opções (tanque, chute, estrutura ou plataforma) e salve.");
            if(OptionsPolicy.UsesPlatformPipeline(project.ActiveProfile))throw new InvalidOperationException("No perfil Plataforma completa o fluxo sempre usa o modelo inteiro.\nPara detalhar só algumas peças, abra Perfil e opções, selecione \"Chapas, vigas e conjuntos\" e use Escolher peças… nessa janela.");
            var handles=NativeModel.Selection(project.Active.Assemblies||project.Active.ConnectionSheets);
            if(handles==null){AcApp.DocumentManager.MdiActiveDocument.Editor.WriteMessage("\nAS RM 1.1: seleção cancelada; o lote anterior foi mantido.\n");return;}
            if(handles.Count==0)throw new InvalidOperationException("Nenhuma chapa ou viga do Advance Steel na seleção. O lote anterior foi mantido.");
            project.Active.WholeModel=false;project.Active.Handles=handles;
            FlowPolicy.Validate(project,Runtime.Model,AcApp.DocumentManager.MdiActiveDocument.Database.FingerprintGuid.ToString());FlowStore.Save(project);
            AcApp.DocumentManager.MdiActiveDocument.Editor.WriteMessage("\nAS RM 1.1: lote salvo com "+handles.Count+" peça(s) no perfil "+FlowPolicy.Name(project.ActiveProfile)+". Próximo passo: 2 Gerar pranchas.\n");
        });
    }
}
