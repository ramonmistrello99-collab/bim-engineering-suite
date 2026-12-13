using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace RMV1.Fluxos
{
    public sealed class FlowOptionsForm:Form
    {
        readonly FlowProject owner,project;
        readonly ComboBox profiles=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=460};
        readonly RadioButton partsMode=new RadioButton{Text="Chapas, vigas e conjuntos",AutoSize=true};
        readonly RadioButton completeMode=new RadioButton{Text="Plataforma completa",AutoSize=true};
        readonly FlowLayoutPanel modes=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top};
        readonly RadioButton whole=new RadioButton{Text="Modelo completo",AutoSize=true};
        readonly RadioButton selection=new RadioButton{Text="Somente peças escolhidas",AutoSize=true};
        readonly Button choose=new Button{Text="Escolher peças…",AutoSize=true};
        readonly Label scope=new Label{AutoSize=true,ForeColor=Color.DimGray};
        readonly Label help=new Label{AutoSize=true,ForeColor=Color.DimGray};
        readonly Label example=new Label{AutoSize=true,ForeColor=Color.DimGray};
        readonly Dictionary<string,CheckBox> flags=new Dictionary<string,CheckBox>();
        readonly Dictionary<string,CheckBox> stages=new Dictionary<string,CheckBox>();
        readonly DataGridView order=Grid(false),summary=Grid(true);
        readonly NumericUpDown maximum=new NumericUpDown{Minimum=0,Maximum=99,Width=65};
        readonly CheckBox advanced=new CheckBox{Text="Mostrar processos avançados",AutoSize=true};
        readonly ToolTip tips=new ToolTip{AutoPopDelay=14000};
        readonly TableLayoutPanel page=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Top,ColumnCount=1,Padding=new Padding(16)};
        readonly GroupBox choices,sequence;
        readonly TableLayoutPanel partChecks,stageChecks;
        readonly FlowLayoutPanel moves=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top};
        readonly FlowLayoutPanel limits=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top};
        string current;bool loading;
        // 28/10/2026 (ensaio, item 3): sugestão do tipo de trabalho pelo conteúdo do DWG (OptionsPolicy.SuggestProfile) num modelo
        // sem perfil salvo; sem sugestão, salvar sem ter escolhido o tipo pede confirmação
        readonly Label hint=new Label{AutoSize=true,ForeColor=Color.DarkGoldenrod,Visible=false};
        readonly bool confirmProfile;bool profileChosen;
        /// <summary>true = sem sugestão pelo conteúdo e o usuário ainda não escolheu o tipo (Salvar pede confirmação).</summary>
        public bool ProfilePending=>confirmProfile&&!profileChosen;
        public bool PieceSelectionRequested {get;private set;}
        static DataGridView Grid(bool readOnly)=>new DataGridView{Dock=DockStyle.Top,Height=156,ReadOnly=readOnly,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,BackgroundColor=Color.White,BorderStyle=BorderStyle.FixedSingle,ColumnHeadersHeight=30};
        static FlowLayoutPanel Stack()=>new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(8)};
        GroupBox Section(string title,Control content){var box=new GroupBox{Text=title,AutoSize=true,Dock=DockStyle.Top,Padding=new Padding(10),Margin=new Padding(0,0,0,12)};box.Controls.Add(content);page.Controls.Add(box,0,page.RowCount++);return box;}
        TableLayoutPanel Checks(Dictionary<string,CheckBox> fields,(string key,string text,string tip)[] items){
            var panel=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Top,ColumnCount=3};
            for(int i=0;i<3;i++)panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
            foreach(var item in items){var check=new CheckBox{Text=item.text,AutoSize=true,Margin=new Padding(4,7,8,7)};fields[item.key]=check;tips.SetToolTip(check,item.tip);panel.Controls.Add(check);}
            return panel;
        }
        public FlowOptionsForm(FlowProject value):this(value,null,false){}
        /// <param name="hintText">texto da sugestão (null = sem aviso)</param><param name="confirm">sem sugestão: Salvar sem escolher pede confirmação</param>
        public FlowOptionsForm(FlowProject value,string hintText,bool confirm)
        {
            confirmProfile=confirm;
            owner=value;project=OptionsPolicy.Copy(value);Text="AS RM — opções de detalhamento";Width=960;Height=760;MinimumSize=new Size(790,570);StartPosition=FormStartPosition.CenterParent;Font=new Font("Segoe UI",10);
            var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true};scroll.Controls.Add(page);Controls.Add(scroll);
            var top=Stack();if(!string.IsNullOrEmpty(hintText)){hint.Text=hintText;hint.Visible=true;hint.MaximumSize=new Size(820,0);top.Controls.Add(hint);}top.Controls.Add(profiles);modes.Controls.AddRange(new Control[]{partsMode,completeMode});top.Controls.Add(modes);Section("1. Tipo de trabalho",top);
            foreach(string p in OptionsPolicy.EditorProfiles)profiles.Items.Add(FlowPolicy.Name(p).Replace(" (fluxo existente)",""));
            tips.SetToolTip(partsMode,"Escolha chapas, vigas e conjuntos, o lote de peças e a numeração das pranchas.");
            tips.SetToolTip(completeMode,"Fluxo de todo o DWG: desenhos de fabricação, arranjo geral, elevações, bases e entrega.");
            var scopePanel=Stack();var radios=new FlowLayoutPanel{AutoSize=true};radios.Controls.AddRange(new Control[]{whole,selection,choose});scopePanel.Controls.Add(radios);scopePanel.Controls.Add(scope);Section("2. Quais peças entram?",scopePanel);
            partChecks=Checks(flags,new[]{
                ("Plates","Chapas","Gera os desenhos das chapas individuais."),("Beams","Vigas e perfis","Gera os desenhos individuais de vigas e perfis."),("SeparatePartSheets","Chapas e vigas em folhas separadas","Desligado (padrão): chapas e vigas saem numa folha só (DP) quando o projeto é pequeno e cabe numa A1; senão, duas folhas (DP e DV). Ligado: sempre duas folhas."),("Assemblies","Conjuntos de montagem","Gera os desenhos dos conjuntos para montagem."),
                ("ConnectionSheets","Ligações em folhas separadas","Usa um grupo próprio de pranchas para as ligações."),("IncludeRailing","Incluir guarda-corpos","Inclui os guarda-corpos no lote de detalhamento."),("IncludeStairs","Incluir escadas","Inclui as escadas no lote de detalhamento."),
                ("KeepConnectionPlates","Chapas de ligação nos conjuntos","Mantém essas chapas nos desenhos dos respectivos conjuntos."),("StampDrawingCode","Código da prancha no carimbo","Atualiza o código da prancha no carimbo."),("FillMissingMarks","Criar só as marcas que faltam","Preserva todos os números ITEM existentes. Cria marcas apenas para peças sem marca; a conferência nativa continua obrigatória.")});
            stageChecks=Checks(stages,new[]{
                ("Arrangement","Arranjo geral","Desenho com a visão geral da plataforma."),("Elevations","Elevações","Vistas laterais e de montagem."),("Bases","Bases e chumbadores","Detalhes das bases de apoio."),
                ("Tables","Tabelas RM e planilha","Tabelas do RM e planilha de materiais."),("Annotations","Tags e anotações","Identificação dos conjuntos e notas nas vistas."),("Dimensions","Organizar cotas","Organização nativa das cotas. A limpeza de textos por PDF também depende de Arquivos PDF."),
                ("Quality","Revisão dos PDFs","Revisão visual dos PDFs antes da entrega. Requer Arquivos PDF; a validação final do modelo continua ativa."),("Pdf","Arquivos PDF","Publicação das pranchas em PDF."),("Dwg","DWG para AutoCAD","Exportação para AutoCAD. Os desenhos nativos do Advance Steel continuam necessários para detalhar a plataforma."),
                ("Nc","Arquivos NC/DXF","Arquivos de fabricação e sua conferência."),("Compact","Aproveitar melhor as folhas","Compacta conjuntos nas folhas novas quando aplicável."),
                ("AiReview","Revisão pela IA (Claude)","Desligada (padrão): o fluxo não chama o Claude. Ligada: no fim o Claude olha as folhas e a janela Revisão da IA pede o seu aceite; também propõe mover detalhes de folha com nota baixa. Requer Revisão dos PDFs e Arquivos PDF.")});
            var choicePanel=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Top,ColumnCount=1};choicePanel.Controls.Add(partChecks,0,0);choicePanel.Controls.Add(stageChecks,0,1);choices=Section("3. O que gerar?",choicePanel);
            var sequencePanel=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Top,ColumnCount=1};
            order.Columns.Add("Kind","Tipo de prancha");order.Columns[0].ReadOnly=true;order.Columns.Add("Prefix","Prefixo");order.Columns.Add("Start","Primeiro número");order.Columns.Add("Process","Processo AS");order.Columns.Add("Selector","Seletor");order.Columns[4].ReadOnly=true;
            summary.Columns.Add("Output","Etapa escolhida");summary.Columns.Add("Meaning","O que será feito");
            sequencePanel.Controls.Add(order,0,0);sequencePanel.Controls.Add(summary,0,1);
            foreach(var item in new[]{("Subir",-1),("Descer",1)}){var button=new Button{Text=item.Item1,AutoSize=true};int delta=item.Item2;button.Click+=(s,e)=>Move(delta);moves.Controls.Add(button);}
            moves.Controls.Add(new Label{AutoSize=true,Text="Selecione uma linha para mudar a ordem.",Padding=new Padding(8,6,0,0)});sequencePanel.Controls.Add(moves,0,2);
            sequencePanel.Controls.Add(example,0,3);
            limits.Controls.Add(new Label{Text="Limite de pranchas de chapas:",AutoSize=true,Padding=new Padding(0,5,0,0)});limits.Controls.Add(maximum);limits.Controls.Add(new Label{Text="0 = sem limite",AutoSize=true,Padding=new Padding(4,5,16,0)});limits.Controls.Add(advanced);sequencePanel.Controls.Add(limits,0,4);
            sequence=Section("4. Ordem e numeração das pranchas",sequencePanel);
            page.Controls.Add(help,0,page.RowCount++);
            var bottom=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=54,Padding=new Padding(12,8,12,8),FlowDirection=FlowDirection.RightToLeft};
            var save=new Button{Text="Salvar opções",AutoSize=true,BackColor=Color.FromArgb(210,170,65)};
            var cancel=new Button{Text="Cancelar",AutoSize=true,DialogResult=DialogResult.Cancel};save.Click+=(s,e)=>{try{
                if(ProfilePending&&MessageBox.Show(string.Format(OptionsPolicy.ConfirmProfile,profiles.Text),"AS RM — tipo de trabalho",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                SaveChanges();DialogResult=DialogResult.OK;Close();}catch(Exception error){MessageBox.Show(error.Message,"AS RM");}};
            bottom.Controls.AddRange(new Control[]{save,cancel});Controls.Add(bottom);AcceptButton=save;CancelButton=cancel;
            profiles.SelectedIndexChanged+=(s,e)=>SwitchProfile();partsMode.CheckedChanged+=(s,e)=>{if(partsMode.Checked)SwitchProfile();};completeMode.CheckedChanged+=(s,e)=>{if(completeMode.Checked)SwitchProfile();};
            whole.CheckedChanged+=(s,e)=>UpdateScope();selection.CheckedChanged+=(s,e)=>UpdateScope();choose.Click+=(s,e)=>{try{RequestSelection();}catch(Exception error){MessageBox.Show(error.Message,"AS RM");}};
            advanced.CheckedChanged+=(s,e)=>{order.Columns[3].Visible=advanced.Checked;order.Columns[4].Visible=advanced.Checked;};
            order.Columns[3].Visible=false;order.Columns[4].Visible=false;
            order.CellFormatting+=(s,e)=>{if(e.ColumnIndex==0&&e.Value is string kind){e.Value=KindName(kind);e.FormattingApplied=true;}};
            order.CellEndEdit+=(s,e)=>UpdateExample();foreach(var check in stages.Values)check.CheckedChanged+=(s,e)=>UpdateSummary();
            scroll.Resize+=(s,e)=>{page.Width=Math.Max(720,scroll.ClientSize.Width-SystemInformation.VerticalScrollBarWidth);help.MaximumSize=new Size(Math.Max(680,page.Width-40),0);};
            Shown+=(s,e)=>{var area=Screen.FromControl(this).WorkingArea;Size=new Size(Math.Min(Width,area.Width-32),Math.Min(Height,area.Height-40));};
            LoadProfile(project.ActiveProfile);
        }
        static string KindName(string kind)=>kind=="conjuntos"?"Conjuntos de montagem":kind=="ligacoes"?"Ligações":kind=="vigas"?"Vigas e perfis":kind=="pecas"?"Chapas e vigas (juntas)":"Chapas";
        void SwitchProfile(){
            if(loading||profiles.SelectedIndex<0)return;
            profileChosen=true;
            string id=OptionsPolicy.EditorProfiles[profiles.SelectedIndex];if(id=="PLATAFORMA_GUARDA_CORPO"&&partsMode.Checked)id=OptionsPolicy.PlatformParts;
            try{SaveCurrent();LoadProfile(id);}catch(Exception error){LoadProfile(current);MessageBox.Show(error.Message,"AS RM");}
        }
        void LoadProfile(string id){
            loading=true;current=id;if(!project.Profiles.TryGetValue(id,out var settings))project.Profiles[id]=settings=OptionsPolicy.NewProfile(id);   // 26/10/2026: perfil novo começa em Modelo completo
            project.ActiveProfile=id;bool platform=OptionsPolicy.UsesPlatformPipeline(id);
            profiles.SelectedIndex=Array.IndexOf(OptionsPolicy.EditorProfiles,OptionsPolicy.IsPlatform(id)?"PLATAFORMA_GUARDA_CORPO":id);
            modes.Visible=OptionsPolicy.IsPlatform(id);completeMode.Checked=platform;partsMode.Checked=!platform;
            whole.Checked=platform||settings.WholeModel;selection.Checked=!whole.Checked;selection.Visible=!platform;choose.Visible=!platform;
            foreach(var field in flags)field.Value.Checked=(bool)typeof(FlowSettings).GetProperty(field.Key).GetValue(settings);
            foreach(var field in stages)field.Value.Checked=(bool)typeof(PlatformSettings).GetProperty(field.Key).GetValue(settings.Platform);
            maximum.Value=settings.MaximumPlateSheets;order.Rows.Clear();foreach(var row in settings.SheetOrder)order.Rows.Add(row.Kind,row.Prefix,row.Start,row.ProcessKey,row.ExpectedSelector);
            partChecks.Visible=!platform;stageChecks.Visible=platform;order.Visible=!platform;summary.Visible=platform;moves.Visible=!platform;limits.Visible=!platform;example.Visible=!platform;
            sequence.Text=platform?"4. Resumo das etapas escolhidas":"4. Ordem e numeração das pranchas";
            help.Text=platform?"São executadas somente as etapas e saídas marcadas, inclusive no Fluxo completo. Revisão dos PDFs depende de Arquivos PDF. A conferência final do modelo permanece ativa."
                :"Os números ITEM atuais são preservados. Prefixo e primeiro número definem o código das pranchas; não renumeram as peças do modelo.";
            loading=false;UpdateScope();UpdateExample();UpdateSummary();
        }
        void UpdateScope(){if(loading||current==null)return;choose.Enabled=selection.Checked;scope.Text=OptionsPolicy.UsesPlatformPipeline(current)?OptionsPolicy.ScopeText(project.Active):whole.Checked?"Entram todas as chapas e vigas do DWG.":project.Active.Handles.Count==0?"Nenhuma peça escolhida. Clique em Escolher peças… (obrigatório para salvar neste modo) ou marque Modelo completo.":project.Active.Handles.Count+" peças no lote selecionado.";}
        void UpdateExample(){if(loading||order.Rows.Count==0)return;var row=order.Rows[0];example.Text="Exemplo de código: "+row.Cells[1].Value+"-"+(int.TryParse(row.Cells[2].Value?.ToString(),out int start)?start.ToString("00"):"??")+". Prefixo = letras do código; primeiro número = início da sequência.";}
        void UpdateSummary(){
            if(loading)return;summary.Rows.Clear();
            foreach(var field in stages.Where(f=>f.Value.Checked)){
                bool needsPdf=(field.Key=="Quality"||field.Key=="AiReview")&&!stages["Pdf"].Checked;
                bool needsQuality=field.Key=="AiReview"&&!needsPdf&&!stages["Quality"].Checked;
                summary.Rows.Add(field.Value.Text+(needsPdf||needsQuality?" — ignorada":""),needsPdf?"Arquivos PDF está desativado. Ative PDF para executar esta revisão.":needsQuality?"Revisão dos PDFs está desativada. Ative-a para a IA revisar as folhas.":tips.GetToolTip(field.Value));
            }
        }
        void SaveCurrent(){
            if(current==null)return;var settings=project.Active;
            if(OptionsPolicy.UsesPlatformPipeline(current)){settings.WholeModel=true;foreach(var field in stages)typeof(PlatformSettings).GetProperty(field.Key).SetValue(settings.Platform,field.Value.Checked);return;}
            order.EndEdit();var rows=new List<SheetGroup>();
            foreach(DataGridViewRow row in order.Rows){if(!int.TryParse(row.Cells[2].Value?.ToString(),out int start)||!int.TryParse(row.Cells[3].Value?.ToString(),out int process))throw new InvalidOperationException("Preencha o primeiro número e o processo com números inteiros.");rows.Add(new SheetGroup{Kind=(string)row.Cells[0].Value,Prefix=row.Cells[1].Value?.ToString(),Start=start,ProcessKey=process,ExpectedSelector=Convert.ToInt32(row.Cells[4].Value)});}
            settings.SheetOrder=OptionsPolicy.ValidateGroups(rows);foreach(var field in flags)typeof(FlowSettings).GetProperty(field.Key).SetValue(settings,field.Value.Checked);
            settings.WholeModel=whole.Checked;settings.MaximumPlateSheets=(int)maximum.Value;settings.PreserveItem=true;
        }
        // 26/10/2026: o escopo vazio é recusado ao SALVAR, com o que fazer, e não só depois em Gerar/Verificar.
        // Escolher peças continua liberado (é justamente o caminho para preencher o lote).
        void SaveChanges(){SaveCurrent();string issue=OptionsPolicy.SaveIssue(project.Active);if(issue!=null)throw new InvalidOperationException(issue);Commit();}
        void Commit(){owner.ActiveProfile=project.ActiveProfile;owner.Profiles=project.Profiles;}
        void RequestSelection(){SaveCurrent();Commit();PieceSelectionRequested=true;DialogResult=DialogResult.Retry;Close();}
        void Move(int delta){if(order.SelectedRows.Count==0)return;int i=order.SelectedRows[0].Index,j=i+delta;if(j<0||j>=order.Rows.Count)return;var a=order.Rows[i].Cells.Cast<DataGridViewCell>().Select(c=>c.Value).ToArray();var b=order.Rows[j].Cells.Cast<DataGridViewCell>().Select(c=>c.Value).ToArray();order.Rows[i].SetValues(b);order.Rows[j].SetValues(a);order.ClearSelection();order.Rows[j].Selected=true;UpdateExample();}
        protected override void Dispose(bool disposing){if(disposing)tips.Dispose();base.Dispose(disposing);}
    }
}
