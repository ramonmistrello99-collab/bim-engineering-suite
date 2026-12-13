using System;
using System.Drawing;
using System.Windows.Forms;

namespace RMV1
{
    // The view does not start jobs, show itself or start a timer. The host owns those actions.
    public sealed class ProgressWindow:Form
    {
        internal readonly TableLayoutPanel Page=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Padding=new Padding(12)};
        readonly Label title=new Label{AutoSize=true,Font=new Font("Segoe UI",12,FontStyle.Bold)};
        readonly Label times=new Label{AutoSize=true,Margin=new Padding(3,6,3,8)};
        readonly ProgressBar progress=new ProgressBar{Dock=DockStyle.Fill};
        readonly TextBox error=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Height=84,BackColor=Color.MistyRose,ForeColor=Color.DarkRed};
        readonly DataGridView rows=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,BackgroundColor=Color.White};
        readonly RichTextBox log=new RichTextBox{Dock=DockStyle.Fill,ReadOnly=true,WordWrap=false,Font=new Font("Consolas",9),BackColor=Color.White};
        readonly GroupBox stages=new GroupBox{Text="Etapas",Dock=DockStyle.Fill,Padding=new Padding(8)};
        readonly Button resume=new Button{Text="Retomar",AutoSize=true},cancel=new Button{Text="Cancelar após a etapa",AutoSize=true};
        readonly Button close=new Button{Text="Fechar janela",AutoSize=true};
        readonly Label status=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Font=new Font("Segoe UI",10,FontStyle.Bold),BackColor=Color.Gainsboro,ForeColor=Color.DimGray,Text="Aguardando início."};
        int lastActive=-1;Font bold;
        // tremida (pedido do usuário 25/10/2026): habilita buffer duplo no form e na grade de etapas, que antes
        // era inteiramente recriada (Clear+Add) a cada atualização de 1s.
        static void SemTremida(Control c)=>typeof(Control).InvokeMember("DoubleBuffered",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.SetProperty,null,c,new object[]{true});
        public ProgressWindow(Action onResume,Action onCancel,Action onRefresh){
            Text="AS RM 1.1 — andamento da execução";Width=940;Height=760;MinimumSize=new Size(760,590);StartPosition=FormStartPosition.CenterParent;Font=new Font("Segoe UI",10);
            DoubleBuffered=true;SemTremida(rows);SemTremida(progress);
            Page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));Page.RowStyles.Add(new RowStyle(SizeType.AutoSize));Page.RowStyles.Add(new RowStyle(SizeType.AutoSize));Page.RowStyles.Add(new RowStyle(SizeType.Absolute,22));Page.RowStyles.Add(new RowStyle(SizeType.AutoSize));Page.RowStyles.Add(new RowStyle(SizeType.Percent,100));Page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Page.Controls.Add(title,0,0);Page.Controls.Add(times,0,1);Page.Controls.Add(progress,0,2);Page.Controls.Add(error,0,3);
            rows.Columns.Add("stage","Etapa");rows.Columns.Add("status","Situação");rows.Columns.Add("elapsed","Tempo na etapa");rows.Columns[0].FillWeight=55;rows.Columns[1].FillWeight=25;rows.Columns[2].FillWeight=20;stages.Controls.Add(rows);
            var content=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2};content.RowStyles.Add(new RowStyle(SizeType.Percent,55));content.RowStyles.Add(new RowStyle(SizeType.Percent,45));content.Controls.Add(stages,0,0);
            var messages=new GroupBox{Text="Mensagens da execução — detalhes e erros",Dock=DockStyle.Fill,Padding=new Padding(8)};messages.Controls.Add(log);content.Controls.Add(messages,0,1);Page.Controls.Add(content,0,4);
            var buttons=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,Padding=new Padding(0,8,0,0)};var refresh=new Button{Text="Atualizar",AutoSize=true};
            resume.Click+=(s,e)=>onResume();cancel.Click+=(s,e)=>onCancel();refresh.Click+=(s,e)=>onRefresh();close.Click+=(s,e)=>Close();buttons.Controls.AddRange(new Control[]{resume,cancel,refresh,close});
            buttons.Controls.Add(new Label{Text="Fechar esta janela não cancela a execução.",AutoSize=true,ForeColor=Color.DimGray,Padding=new Padding(8,7,0,0)});
            // pedido do usuário 25/10/2026: faixa fixa de status logo acima dos botões, sempre visível (sem rolar
            // a grade de etapas) dizendo claramente se ainda está rodando ou se já Concluiu/terminou com erro.
            var footer=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2};
            footer.RowStyles.Add(new RowStyle(SizeType.Absolute,30));footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            footer.Controls.Add(status,0,0);footer.Controls.Add(buttons,0,1);Page.Controls.Add(footer,0,5);Controls.Add(Page);
            Resize+=(s,e)=>{title.MaximumSize=new Size(Math.Max(650,ClientSize.Width-32),0);times.MaximumSize=title.MaximumSize;};
            title.MaximumSize=new Size(Math.Max(650,ClientSize.Width-32),0);times.MaximumSize=title.MaximumSize;
            Shown+=(s,e)=>{var area=Screen.FromControl(this).WorkingArea;Size=new Size(Math.Min(Width,area.Width-32),Math.Min(Height,area.Height-40));};
        }
        public void Present(ProgressSnapshot state,string messages,bool busy){
            Page.SuspendLayout();
            // 26/10/2026: "Cancelado" e "Pendência" saíam em branco sobre cinza-claro (ilegível). Cor própria e contraste garantido.
            status.BackColor=state.Failed?Color.Firebrick:state.HasReviewIssues?Color.DarkGoldenrod:state.Status=="completed_for_review"?Color.ForestGreen:state.Active?Color.DarkOrange:state.Status=="cancelled"?Color.SteelBlue:state.NeedsDrawings?Color.DarkGoldenrod:Color.Gainsboro;
            status.ForeColor=status.BackColor==Color.Gainsboro?Color.DimGray:Color.White;
            // 1.1.1: a faixa fica ACIMA dos botões e a mensagem de erro fica no topo da janela; "veja abaixo" apontava para os botões.
            status.Text=state.Failed?"✗ Terminou com erro - veja a mensagem em vermelho no alto da janela.":state.HasReviewIssues?"⚠ Concluído com "+state.ReviewIssues+" pendência(s) nos desenhos — confira a revisão.":state.Status=="completed_for_review"?"✓ Concluído para revisão — confira antes de liberar.":state.CancelRequested?"⏳ Cancelamento pedido - termina após a etapa atual.":state.Active?"⏳ Em execução...":state.Status=="cancelled"?"Cancelado entre etapas (a seu pedido)."+(state.CanResume?" Use Retomar para continuar.":""):state.NeedsDrawings?"Pendência: gerar as pranchas primeiro.":"Aguardando início.";
            // pedido do usuário: a palavra "Concluir" precisa aparecer junto aos botões quando terminar bem,
            // não só a cor/texto da faixa acima - substitui "Fechar janela" como ação de destaque nesse caso.
            bool concluido=state.Status=="completed_for_review";
            bold??=new Font(Font,FontStyle.Bold);
            close.Text=concluido?"Concluir":"Fechar janela";close.Font=concluido?bold:Font;
            title.Text=state.Title+Environment.NewLine+state.Current;title.ForeColor=state.Failed?Color.DarkRed:state.NeedsDrawings||state.HasReviewIssues?Color.DarkGoldenrod:state.Status=="completed_for_review"?Color.DarkGreen:SystemColors.ControlText;
            times.Text="Tempo total: "+state.Elapsed+"    |    Nesta etapa: "+state.StageElapsed+Environment.NewLine+"Etapas concluídas: "+state.Completed+" de "+state.Total+"    |    Modelo: "+System.IO.Path.GetFileName(state.Model);
            if(!string.IsNullOrEmpty(state.Delivery))times.Text+=Environment.NewLine+"Pasta da entrega: "+state.Delivery;
            if(!string.IsNullOrEmpty(state.OptionSummary))times.Text+=Environment.NewLine+state.OptionSummary;
            if(state.Skipped>0)times.Text+=Environment.NewLine+state.Skipped+" etapa(s) ignorada(s) por opção desativada.";
            if(!string.IsNullOrEmpty(state.NextStep))times.Text+=Environment.NewLine+"Próximo passo: "+state.NextStep;
            progress.Value=state.Percent;bool hasError=!string.IsNullOrWhiteSpace(state.Error);error.Visible=hasError;error.Text=state.Error;
            bool info=state.Status=="cancelled";
            error.BackColor=state.NeedsDrawings?Color.LemonChiffon:info?Color.WhiteSmoke:Color.MistyRose;error.ForeColor=state.NeedsDrawings?Color.DarkGoldenrod:info?Color.DimGray:Color.DarkRed;
            Page.RowStyles[3].SizeType=SizeType.Absolute;Page.RowStyles[3].Height=hasError?84*(IsHandleCreated?DeviceDpi/96f:1f):0;
            stages.Text="Etapas — "+state.Completed+" de "+state.Total+" concluídas";
            // tremida: Rows.Clear()+Add() a cada 1s recriava a grade inteira; agora só atualiza em lugar quando a
            // quantidade de etapas não mudou (caso comum durante a execução), e só reconstrói se ela mudar de fato.
            int active=-1;
            if(rows.Rows.Count!=state.Steps.Count){rows.Rows.Clear();foreach(var step in state.Steps)rows.Rows.Add(step.Name,step.Status,step.Elapsed);}
            for(int i=0;i<state.Steps.Count;i++){
                var step=state.Steps[i];var row=rows.Rows[i];
                row.Cells[0].Value=step.Name;row.Cells[1].Value=step.Status;row.Cells[2].Value=step.Elapsed;
                var style=row.DefaultCellStyle;
                if(step.Failed){style.BackColor=Color.MistyRose;style.ForeColor=SystemColors.ControlText;active=i;}
                else if(step.Running){style.BackColor=Color.LightYellow;style.ForeColor=SystemColors.ControlText;active=i;}
                else if(step.Status=="Concluída"){style.BackColor=Color.White;style.ForeColor=Color.DarkGreen;}
                else{style.BackColor=Color.White;style.ForeColor=SystemColors.ControlText;}
            }
            rows.ClearSelection();if(active>=0&&active!=lastActive&&rows.IsHandleCreated&&rows.Visible)rows.FirstDisplayedScrollingRowIndex=active;lastActive=active;
            if(log.Text!=messages){log.Text=messages;log.SelectionStart=log.TextLength;log.ScrollToCaret();}
            resume.Enabled=!busy&&state.CanResume;cancel.Enabled=busy&&state.Status=="running"&&!state.CancelRequested;
            Page.ResumeLayout(false);
        }
        protected override void Dispose(bool disposing){if(disposing)bold?.Dispose();base.Dispose(disposing);}
        public void ReadError(string message){title.Text="Não foi possível atualizar o andamento";title.ForeColor=Color.DarkRed;error.Visible=true;error.Text=message;resume.Enabled=cancel.Enabled=false;status.BackColor=Color.Firebrick;status.ForeColor=Color.White;status.Text="✗ Não foi possível atualizar o andamento.";}
    }
}
