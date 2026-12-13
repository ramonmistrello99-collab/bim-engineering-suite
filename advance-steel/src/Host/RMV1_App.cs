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

[assembly:ExtensionApplication(typeof(RMV1.App))]
[assembly:CommandClass(typeof(RMV1.Commands))]
namespace RMV1
{
    public sealed class App:IExtensionApplication
    {
        // 06/11/2026: registra este AS no ROT pelo PID (RegistroCom) - os scripts do fluxo acham o AS do job mesmo com Plant 3D/AutoCAD abertos
        // 2.0 (07/11/2026): liga o MCP (pipe local só deste usuário; RMV1.Mcp.McpHost) junto com o plugin.
        public void Initialize(){FlowPolicy.PlateDevelopmentHandles=PlanificacaoFlow.ExcludedFromNative;AcApp.Idle+=Idle;AcApp.DocumentManager.DocumentActivated+=Activated;AcApp.SystemVariableChanged+=Changed;AcApp.BeginQuit+=Quit;RegistroCom.Registrar();try{Mcp.McpHost.Iniciar();}catch{}}
        public void Terminate(){ApiBridge.Stop();try{Mcp.McpHost.Parar();}catch{}RegistroCom.Revogar();AcApp.Idle-=Idle;AcApp.DocumentManager.DocumentActivated-=Activated;AcApp.SystemVariableChanged-=Changed;AcApp.BeginQuit-=Quit;}
        void Quit(object sender,EventArgs e){RegistroCom.Revogar();try{Mcp.McpHost.Parar();}catch{}}
        // 26/10/2026: faixa e ponte de API em try separados. Antes, uma falha ao montar a faixa (ícone, tema ou
        // ribbon ainda não disponível) interrompia o Idle antes de ApiBridge.Poll e a API local nunca respondia.
        void Idle(object sender,EventArgs e)
        {
            try{Ribbon.Create();}catch{}
            try{RegistroCom.Registrar();}catch{}
            try{ApiBridge.Poll();}catch{}
            try{Mcp.McpHost.Drenar();}catch{}
        }
        void Activated(object s,Autodesk.AutoCAD.ApplicationServices.DocumentCollectionEventArgs e){Ribbon.Create();Ribbon.Requery();}
        void Changed(object s,Autodesk.AutoCAD.ApplicationServices.SystemVariableChangedEventArgs e){if(e.Name.Equals("WSCURRENT",StringComparison.OrdinalIgnoreCase))Ribbon.Create();}
    }
    static class Ribbon
    {
        const string Id="RMV1_TAB";
        sealed class Handler:ICommand
        {
            // 26/10/2026: antes add{}remove{} - a faixa (WPF) consultava CanExecute uma única vez e o botão podia ficar
            // preso no estado inicial (ex.: cinza para sempre se a aba foi montada sem documento ou durante uma execução,
            // ou ativo durante a execução). Agora segue o CommandManager e é reavaliado ao iniciar/terminar execuções.
            public event EventHandler CanExecuteChanged{add{CommandManager.RequerySuggested+=value;}remove{CommandManager.RequerySuggested-=value;}}
            // 1.1.1: HostBusy inclui o fluxo antigo (RMV1P_*) rodando em paralelo, não só o job desta aba.
            public bool CanExecute(object parameter)=>AcApp.DocumentManager.MdiActiveDocument!=null&&(!PlatformExecutor.HostBusy||(parameter is RibbonButton b&&new[]{"RMV1_ANDAMENTO","RMV1_PASTA"}.Contains((string)b.CommandParameter)));
            public void Execute(object parameter){if(parameter is RibbonButton b)AcApp.DocumentManager.MdiActiveDocument?.SendStringToExecute((string)b.CommandParameter+" ",true,false,false);}
        }
        // Mesma biblioteca vetorial do RVT RM, incorporada pelo build.ps1.
        static readonly Color Fluxo=PAGold.RM.Icones.Detalhamento,GuardaCorpo=PAGold.RM.Icones.GuardaCorpo,
            Escadas=PAGold.RM.Icones.Escadas,Caldeiraria=PAGold.RM.Icones.Caldeiraria,
            Projeto=PAGold.RM.Icones.Integracao,Avancado=PAGold.RM.Icones.Ajuda;
        static ImageSource Icon(string desenho,Color cor,bool pequeno=false)
            => PAGold.RM.Icones.Desenha(desenho,cor,pequeno?16:32);
        static RibbonButton Button(string text,string cmd,string tooltip,string desenho,Color cor,bool grande)
        {
            var icon=Icon(desenho,cor);var small=Icon(desenho,cor,true);
            return new RibbonButton{Text=grande?text:text.Replace("\n"," "),ShowText=true,ShowImage=true,Size=grande?RibbonItemSize.Large:RibbonItemSize.Standard,
                Orientation=grande?System.Windows.Controls.Orientation.Vertical:System.Windows.Controls.Orientation.Horizontal,Image=small,LargeImage=icon,CommandParameter=cmd,CommandHandler=new Handler(),ToolTip=tooltip};
        }
        static RibbonPanelSource Panel(RibbonTab tab,string title){var p=new RibbonPanelSource{Title=title};tab.Panels.Add(new RibbonPanel{Source=p});return p;}
        static void Add(RibbonPanelSource p,string text,string cmd,string tooltip,string desenho,Color cor)=>p.Items.Add(Button(text,cmd,tooltip,desenho,cor,true));
        /// <summary>Botões pequenos empilhados (até 3 por coluna) - usado no painel Avançado.</summary>
        static void Stack(RibbonPanelSource p,params RibbonButton[] buttons)
        {
            for(int i=0;i<buttons.Length;i+=3)
            {
                var row=new RibbonRowPanel();
                for(int k=i;k<Math.Min(i+3,buttons.Length);k++){if(k>i)row.Items.Add(new RibbonRowBreak());row.Items.Add(buttons[k]);}
                p.Items.Add(row);
            }
        }
        /// <summary>Pede à faixa para reavaliar quais botões estão disponíveis (execução iniciada/terminada, documento trocado).</summary>
        public static void Requery(){try{CommandManager.InvalidateRequerySuggested();}catch{}}
        public static void Create()
        {
            var ribbon=ComponentManager.Ribbon;if(ribbon==null||ribbon.Tabs.Any(t=>t.Id==Id))return;
            var tab=new RibbonTab{Title="AS RM 2.0",Id=Id};ribbon.Tabs.Add(tab);
            var flow=Panel(tab,"Passo a passo");
            Add(flow,"1 Verificar","RMV1_VERIFICAR","Confere detalhes nativos, lista, cobertura e pendências da revisão.","verificar",Fluxo);
            Add(flow,"2 Gerar\npranchas","RMV1_GERAR","Aproveita detalhes existentes e aplica listas conferidas. Plataforma usa a rotina preservada.","prancha",Fluxo);
            Add(flow,"3 Entregar","RMV1_ENTREGAR","Gera PDF, DWG, planilhas e lista de documentos da revisão conferida.","entregar",Fluxo);
            Add(flow,"4 Fluxo\ncompleto","RMV1_COMPLETO","Detalhar, listar, conferir e preparar a emissão conforme o perfil ativo.","fluxo",Fluxo);
            var railing=Panel(tab,"Guarda-corpo");
            Add(railing,"Painel\nna viga","RMV1_GUARDA_VIGA","Cria o guarda-corpo PRJ0001 na viga de borda U ou W, pela rotina de plataforma existente.","guarda-corpo",GuardaCorpo);
            Add(railing,"Corrimão\nescada","RMV1_GUARDA_ESCADA","Cria o corrimão PRJ0001 na longarina da escada, pela rotina existente.","escada",GuardaCorpo);
            Add(railing,"Plano do\nRevit","RMV1_GUARDA_PLANO","Gera os painéis e corrimãos a partir do plano JSON exportado do Revit.","importar",GuardaCorpo);
            var stairs=Panel(tab,"Escadas");
            Add(stairs,"Escada\nmarinheiro","RMV1_MARINHEIRO","Cria/atualiza as escadas marinheiro do plano do Revit (padrão PRJ0001, NR-12 Anexo III item 13): escada nativa do AS (montantes, degraus, fixações) + gaiola Ø800, alçapão e plataforma de descanso BIM Engineering Suite.","marinheiro",Escadas);
            var plates=Panel(tab,"Caldeiraria");
            Add(plates,"Chapas do\nRevit","RMV1_CHAPAS","Cria as chapas do plano exportado do Revit (cone 070, virolas, anéis, disco, transição, tremonha, cilindro cortado, curva de gomos, boca de lobo, perfil dobrado) com planificação nativa do Advance Steel.","virola",Caldeiraria);
            Add(plates,"Preparar\nSMLX","RMV1_PREPARAR_SMLX","Prepara uma cópia do SMLX com arcos de chapas e, se solicitado, cantoneiras quase fechadas. Confira a cópia depois da importação.","importar",Caldeiraria);
            Add(plates,"Detalhar\nchapas","RMV1_CHAPAS_DETALHAR","Numera (se preciso), gera o NC e desenha as folhas de planificação por marca (cotas, linhas de dobra, tabelas de traçagem), publica o PDF e dá a nota de qualidade.","cotas",Caldeiraria);
            // 1.1.1: Furos em série (2ª sessão, integrado pela revisão) - EXPERIMENTAL até o ensaio no host; virola só prévia por padrão.
            Add(plates,"Furos em\nsérie (exp.)","RMV1_FUROS_SERIE","EXPERIMENTAL (não validado no Advance Steel): furos passantes redondos ou oblongos em série. Chapa reta: comprimento total do 1º ao último centro ou passo. Virola: volta completa 360°/N sem repetir na emenda ou arco escolhido - por enquanto só prévia/tabela. Prévia antes de gravar; Cancelar não altera nada.","furo",Caldeiraria);
            // 28/10/2026 (ensaio, item 10): a revisão manual só existia na aba antiga "BIM Engineering Suite", que nunca aparece (só por RMV1P_ABA).
            // Mesmos comandos daquela aba: a etapa revisao_manual do 2 Gerar prepara a lista; "Emitir PDF final" não refaz as folhas.
            var review=Panel(tab,"Revisão");
            // 02/11/2026 (usuário: "uma janela que eu consigo editar ... se eu editar, tem que ficar daquele jeito"): janela de edição manual
            Add(review,"Janela de\nedição","RMV1T_EDICAO","Janela de edição manual: mover tag (a ponta fica na peça), adicionar marca, cotas, proteger/liberar a folha e emitir. Folha editada fica protegida: o plugin não a refaz.","marcas",Fluxo);
            Add(review,"Próximo\nproblema","RMV1T_REV_PROXIMO","Abre a folha do próximo ponto apontado pela revisão e dá zoom nele (lista da etapa revisao_manual do 2 Gerar pranchas, deste modelo).","verificar",Fluxo);
            Add(review,"Linha da\ncota","RMV1T_COTA_LINHA","Move só a linha de cota e o número; as chamadas esticam e continuam saindo da peça.","cotas",Fluxo);
            Add(review,"Número\nno meio","RMV1T_COTA_TEXTO","Volta o número da cota para o meio do trecho, acima da linha (posição padrão).","titulos",Fluxo);
            Add(review,"Mover marca\nde corte","RMV1T_MARCA_MOVER","Move marca de corte/símbolo do AS junto com a máscara e a letra do corte típico; limpa os ajustes antigos dela.","marcas",Fluxo);
            Add(review,"Emitir\nPDF final","RMV1P_ETAPA pdf,dwg,qualidade,revisao_manual","Emite o PDF final, os DWG em AutoCAD e a nota de qualidade SEM refazer as folhas (as edições manuais ficam).","entregar",Fluxo);
            var config=Panel(tab,"Projeto");
            Add(config,"Perfil e\nopções","RMV1_OPCOES","Ativa/desativa chapas, vigas, conjuntos e ligações; define sequência por perfil.","opcoes",Projeto);
            Add(config,"Cadastro da\nplataforma","RMV1_CADASTRO","Cadastre a obra, as pastas, o carimbo e a revisão usados no modo Plataforma completa.","cadastro",Projeto);
            Add(config,"Lista de\nmateriais","RMV1_LISTA","Atualiza as listas do perfil ativo. Na plataforma, também refaz a planilha e confere as quantidades.","lista",Projeto);
            Add(config,"Dados de\nemissão","RMV1_OBRA","Código do projeto, nome, revisão e finalidade da emissão.","emissao",Projeto);
            var advanced=Panel(tab,"Avançado");
            Stack(advanced,
                Button("Aproveitar existentes","RMV1_IMPORTAR","Importa o cadastro anterior e confere os derivados nativos deste modelo.","importar",Avancado,false),
                Button("Completar ITEM","RMV1_MARCAS","Atribui marcas somente às peças sem marca; mantém os ITEM existentes.","marcas",Avancado,false),
                Button("Atualizar tags","RMV1_TAGS","Atualiza as anotações das montagens sem renumerar as peças.","tags",Avancado,false),
                Button("Andamento","RMV1_ANDAMENTO","Etapas, resultado, cancelamento entre etapas e retomada conferida.","andamento",Avancado,false),
                Button("Escolher peças","RMV1_ESCOPO","Define o equipamento/lote deste fluxo.","selecao",Avancado,false),
                Button("Pasta do projeto","RMV1_PASTA","Abre relatórios, listas e emissões do perfil ativo.","pasta",Avancado,false));
            CreateMcp(ribbon);
        }
        // 2.0 (07/11/2026, decisão do usuário: "manter o plugin e criar só uma aba sobre o MCP")
        const string IdMcp="RMV1_MCP_TAB";
        static void CreateMcp(RibbonControl ribbon)
        {
            if(ribbon.Tabs.Any(t=>t.Id==IdMcp))return;
            var tab=new RibbonTab{Title="AS RM MCP",Id=IdMcp};ribbon.Tabs.Add(tab);
            var mcp=Panel(tab,"IA (Claude Code)");
            Add(mcp,"Estado\ndo MCP","RMV1_MCP_ESTADO","Mostra se o MCP está ligado, quantos pedidos a IA fez, o último pedido e onde fica o registro.","verificar",Avancado);
            Add(mcp,"Conectar ao\nClaude Code","RMV1_MCP_CONECTAR","Registra o servidor MCP do AS RM no Claude Code deste usuário: as sessões novas passam a consultar o modelo, as folhas e as imagens deste AS.","importar",Avancado);
            Add(mcp,"Registro\nda IA","RMV1_MCP_AUDITORIA","Abre a pasta com o registro de tudo o que a IA pediu (auditoria.jsonl) e os trechos de código que ela rodou (codigo\\).","pasta",Avancado);
            var liga=Panel(tab,"Ligar");
            Stack(liga,
                Button("Ligar MCP","RMV1_MCP_LIGAR","Liga o canal local da IA neste AS (já liga sozinho ao abrir o AS).","ok",Avancado,false),
                Button("Desligar MCP","RMV1_MCP_DESLIGAR","Desliga o canal local da IA neste AS até reabrir ou ligar de novo.","opcoes",Avancado,false));
        }
    }
}
