using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace PAGold.RevitTools
{
    public class App : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication a)
        {
            const string aba = "RVT RM 1.1";
            try { a.CreateRibbonTab(aba); } catch { }
            RibbonPanel p = a.CreateRibbonPanel(aba, "Guarda-corpo");
            string dll = typeof(App).Assembly.Location;
            void Botao(string nome, string texto, string classe, string dica, string desenho, System.Windows.Media.Color cor)
            {
                var pbd = new PushButtonData(nome, texto, dll, classe) { ToolTip = dica };
                var pb = p.AddItem(pbd) as PushButton;
                if (pb != null) { pb.LargeImage = PAGold.RM.Icones.Desenha(desenho, cor, 32); pb.Image = PAGold.RM.Icones.Desenha(desenho, cor, 16); }
            }
            Botao("PAG_Familia", "Carregar\nfamília", "PAGold.RevitTools.CmdCarregarFamilia", "Carrega a família PAG_Guarda-corpo_Painel (painel padrão PRJ0001) no projeto.", "familia", PAGold.RM.Icones.GuardaCorpo);
            Botao("PAG_Ajustar", "Ajustar\npela viga", "PAGold.RevitTools.CmdAjustarVigas", "Painéis selecionados (ou todos): acha a viga de borda e ajusta a CH01 (largura e topo) e a espessura do piso pela seção real da viga.", "viga", PAGold.RM.Icones.GuardaCorpo);
            Botao("PAG_Escada", "Corrimão\nde escada", "PAGold.RevitTools.CmdCorrimaoEscada", "Longarinas selecionadas (vigas inclinadas): gera o corrimão padrão PRJ0001 do lado de fora. Rodar de novo substitui o anterior.", "escada", PAGold.RM.Icones.GuardaCorpo);
            Botao("PAG_EscadaAtualizar", "Atualizar\nescadas", "PAGold.RevitTools.CmdAtualizarEscadas", "Trocou a viga/longarina? Regenera os corrimãos de escada já gerados pela longarina atual (CH01, montantes e alturas). Corrimãos ou longarinas selecionados, ou todos sem seleção. Se a longarina foi apagada e desenhada de novo, passa o corrimão para a nova.", "atualizar-escadas", PAGold.RM.Icones.GuardaCorpo);
            // chapas de caldeiraria (PAG_ChapasRevit.cs) - 21/10/2026
            p = a.CreateRibbonPanel(aba, "Caldeiraria");
            Botao("PAG_ChapasFamilia", "Família de\nchapas", "PAGold.RevitTools.CmdChapasFamilia", "Carrega (ou cria) as famílias de chapas PAG_Chapa_* - uma por forma (cone 070, virola, anel plano, transição, tremonha, cilindro cortado, curva de gomos, boca de lobo, perfil), cada uma só com os parâmetros da forma. A chapa aparece sozinha e segue os parâmetros PAG_*.", "virola", PAGold.RM.Icones.Caldeiraria);
            Botao("PAG_ChapasExemplos", "Exemplos de\nchapas", "PAGold.RevitTools.CmdChapasExemplos", "Coloca um exemplo de cada tipo de chapa (cone 070, virola, anéis, disco, transição, tremonha, cilindro cortado, curva de gomos, boca de lobo, perfil dobrado) para conferir e copiar.", "exemplos", PAGold.RM.Icones.Caldeiraria);
            Botao("PAG_ChapasFuro", "Furo na\nchapa", "PAGold.RevitTools.CmdChapasFuro", "Selecione a chapa calandrada e os tubos/bocais que entram nela: grava os furos (eixo do tubo, Ø externo + 2 mm) em PAG_Furos. A chapa aparece furada e o AS fura cada faceta e a planificação.", "furo", PAGold.RM.Icones.Caldeiraria);
            Botao("PAG_ChapasFurosSerie", "Furos em\nsérie", "PAGold.RevitTools.CmdChapasFurosSerie", "Selecione UMA chapa PAG_Chapa_Virola (volta 360° ou arco) ou PAG_Chapa_Perfil (chapa plana/dobrada): séries de furos redondos ou oblongos gravadas na própria chapa (PAG_FurosSerie). São refeitas pela definição ao editar/mover e vão no plano do 'Exportar para o AS'. Outras formas: ainda não.", "furo", PAGold.RM.Icones.Caldeiraria);
            // revestimento de desgaste com chapas e parafusos nativos do Revit Steel (RevitTools/Revestimento) - 11/12/2026
            Botao("PAG_ChapaSteelFace", "Chapa Steel\nda face", "PAGold.RevitTools.CmdChapaSteelFace", "Clique numa face plana (ex.: parede da moega feita como modelo no local): cria a chapa NATIVA do Revit Steel com o contorno exato da face e a espessura medida até a face oposta. O elemento original fica no modelo para você conferir e apagar.", "virola", PAGold.RM.Icones.Caldeiraria);
            Botao("PAG_Revestimento", "Revestimento\nde desgaste", "PAGold.RevitTools.CmdRevestimentoDesgaste", "Clique na face interna de uma chapa do Revit Steel: distribui placas de desgaste 395x395 e 195x195 (fileiras desencontradas, duas 195 nas pontas, sem caminho preferencial), recortadas no contorno da chapa, com parafusos nativos do Revit Steel. Valores na janela (ficam para a próxima). Rodar de novo na mesma face substitui o anterior.", "furo", PAGold.RM.Icones.Caldeiraria);
            Botao("PAG_RevestimentoFolhas", "Folhas do\nrevestimento", "PAGold.RevitTools.CmdRevestimentoFolhas", "Clique numa placa do revestimento: gera duas folhas A1 da face - MONTAGEM (vista de frente com a marca de cada placa e notas) e CORTE (cada forma RV-395/RV-195/RV-Rnn desenhada e cotada, com quantidade e tabela de peso). Rodar de novo refaz as duas folhas com o mesmo número.", "exportar", PAGold.RM.Icones.Caldeiraria);
            Botao("PAG_ChapasAtualizar","Atualizar\nchapas", "PAGold.RevitTools.CmdChapasAtualizar", "Refaz a forma das chapas selecionadas (ou de todas) e apaga formas de chapas removidas. Normalmente não precisa: a forma é refeita sozinha ao editar.", "atualizar-chapas", PAGold.RM.Icones.Caldeiraria);
            // escada marinheiro (PAG_MarinheiroRevit.cs) - 22/10/2026, padrão PRJ0001 + NR-12 Anexo III 13
            p = a.CreateRibbonPanel(aba, "Escadas");
            Botao("PAG_Marinheiro", "Escada\nmarinheiro", "PAGold.RevitTools.CmdMarinheiroFamilia", "Carrega (ou cria) a família PAG_Escada_Marinheiro (padrão PRJ0001, NR-12 Anexo III 13): montantes tubo 1.1/4\", degraus tubo 1\" a 250, gaiola Ø 800, alçapão e plataforma de descanso. Parâmetros de instância; a forma acompanha sozinha.", "marinheiro", PAGold.RM.Icones.Escadas);
            Botao("PAG_MarinheiroExemplos", "Exemplos de\nescadas", "PAGold.RevitTools.CmdMarinheiroExemplos", "Coloca 1 escada marinheiro de cada modelo (direta 5,1 m, lateral 3,2 m, com descanso 9 m em 2 lances) para conferir e copiar.", "exemplos-escadas", PAGold.RM.Icones.Escadas);
            Botao("PAG_MarinheiroFixarViga", "Fixar na\nviga", "PAGold.RevitTools.CmdMarinheiroFixarViga", "Selecione a escada marinheiro (ou clique nela) e escolha as vigas onde ela é parafusada: a escada ganha uma fixação no MEIO da altura de cada viga (PAG_Fixacao_Vigas), além das do espaçamento normal. Também ajustáveis na instância: PAG_Fixacao_Inicio (altura da 1ª fixação), PAG_Fixacao_Espessura e PAG_Fixacao_Largura (chapa de base, a que recebe o parafuso).", "viga", PAGold.RM.Icones.Escadas);
            Botao("PAG_MarinheiroAtualizar", "Atualizar\nmarinheiros", "PAGold.RevitTools.CmdMarinheiroAtualizar", "Refaz a forma das escadas marinheiro selecionadas (ou de todas) e mostra o que está fora da NR-12. Normalmente não precisa: a forma é refeita ao editar.", "atualizar-marinheiro", PAGold.RM.Icones.Escadas);
            p = a.CreateRibbonPanel(aba, "Integração AS");
            Botao("PAG_Exportar", "Exportar\npara o AS", "PAGold.RevitTools.CmdExportarPlano", "Grava o plano (.json) dos guarda-corpos, corrimãos de escada, chapas e escadas marinheiro para o Advance Steel (aba AS RM 1.1: Plano do Revit, Chapas do Revit, Escada marinheiro). O diálogo abre na pasta do projeto .rvt.", "exportar", PAGold.RM.Icones.Integracao);
            // tubulação Revit -> AutoCAD Plant 3D (05/11/2026; fluxo em Plugins\Ferramentas\Plant3D_PAG\FLUXO_REVIT_PLANT3D.md)
            p = a.CreateRibbonPanel(aba, "Tubulação");
            Botao("PAG_TubulacaoPlant", "Tubulação p/\nPlant 3D", "PAGold.RevitTools.CmdTubulacaoPlant", "Lê os tubos, conexões e acessórios (da seleção ou do projeto inteiro, só leitura), grava a rede (.json) em Plugins\\Ferramentas\\Plant3D_PAG\\saida\\<modelo> e converte em PCF (um por linha) para o AutoCAD Plant 3D: solda de topo (PAG-AU150) ou roscado (PAG-AR). No Plant: faixa PAG Tubulação > Importar PCF.", "exportar", PAGold.RM.Icones.Integracao);
            p = a.CreateRibbonPanel(aba, "Famílias");
            Botao("PAG_FamiliasProjeto", "Famílias do\nprojeto", "PAGold.RevitTools.CmdFamiliasProjeto", "Biblioteca Documents\\Familias REVIT: carrega no modelo as famílias registradas no índice do projeto (_INDICE, bloco FAMILIAS) que faltam - sem substituir as já carregadas - e registra no índice as famílias da biblioteca que o modelo usa. Pergunta antes de cada passo.", "familia", PAGold.RM.Icones.Integracao);
            p = a.CreateRibbonPanel(aba, "Ajuda");
            Botao("PAG_Ajuda", "Como\nusar", "PAGold.RevitTools.CmdAjuda", "Resumo do fluxo de trabalho do guarda-corpo BIM Engineering Suite.", "ajuda", PAGold.RM.Icones.Ajuda);
            // depois que todos os add-ins carregaram: títulos dos painéis visíveis e ordem por categoria (24/10/2026)
            try { a.ControlledApplication.ApplicationInitialized += (o, e) => RmFaixa.Organiza(aba); } catch { }
            try { ChapasUpdater.Registra(a.ActiveAddInId); } catch { }
            // clicar na chapa (DirectShape PAGCH) seleciona a instância da família: parâmetros PAG_* editáveis em Propriedades
            try { a.SelectionChanged += ChapasSelecao.AoMudar; a.Idling += ChapasSelecao.AoOcioso; } catch { }
            // famílias de chapas antigas no projeto aberto: recarrega as atualizadas da pasta Plugins (23/10/2026)
            try { a.ControlledApplication.DocumentOpened += ChapasAtualizaFamilias.AoAbrir; a.Idling += ChapasAtualizaFamilias.AoOcioso; } catch { }
            a.Idling += DiagnosticoRevit.AoOcioso;
            return Result.Succeeded;
        }
        public Result OnShutdown(UIControlledApplication a) { a.Idling -= DiagnosticoRevit.AoOcioso; return Result.Succeeded; }
    }

    /// <summary>Faixa RVT RM 1.1: liga os títulos dos painéis (o Revit vinha com eles ocultos e a aba parecia um bloco só) e põe os
    /// painéis dos três add-ins (RevitTools, Detalhamento, Analítico) na ordem das categorias, com a Ajuda no fim.
    /// 29/10/2026 (ensaio, item 9): esconde os painéis de Mensagens.PaineisOcultos (o Detalhamento, a pedido do usuário em 24/10/2026),
    /// mesmo com o manifesto PAG_Detalhamento.addin instalado.</summary>
    static class RmFaixa
    {
        static readonly string[] Ordem = { "Guarda-corpo", "Caldeiraria", "Escadas", "Integração AS", "Tubulação", "Famílias", "Detalhamento", "Analítico", "Ajuda" };
        public static void Organiza(string aba)
        {
            try
            {
                var ribbon = Autodesk.Windows.ComponentManager.Ribbon; if (ribbon == null) return;
                ribbon.ShowPanelTitleInHorizontalRibbon = true;
                var tab = ribbon.Tabs.FirstOrDefault(t => t.Title == aba); if (tab == null) return;
                var lista = tab.Panels.ToList();
                foreach (var p in lista) if (Mensagens.PainelOculto(p.Source?.Title)) p.IsVisible = false;
                int Pos(Autodesk.Windows.RibbonPanel p) { int i = Array.IndexOf(Ordem, p.Source?.Title); return i < 0 ? Ordem.Length : i; }
                var certa = lista.Select((p, i) => (p, i)).OrderBy(x => Pos(x.p)).ThenBy(x => x.i).Select(x => x.p).ToList();
                if (certa.SequenceEqual(lista)) return;
                tab.Panels.Clear(); foreach (var p in certa) tab.Panels.Add(p);
            }
            catch { }
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class CmdAjuda : IExternalCommand
    {
        const string T = "Como usar";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els) => Ui.Executa(T, "Clique de novo em 'Como usar'.", Corpo);
        static Result Corpo()
        {
            var td = new TaskDialog(Mensagens.Titulo(T))
            {
                MainInstruction = "Fluxo do guarda-corpo padrão BIM Engineering Suite (PRJ0001 / PRJ0001)",
                MainContent =
                    "1. Carregar família: traz o PAG_Guarda-corpo_Painel para o projeto.\n" +
                    "2. Lance os painéis: \"Selecionar linhas\" na borda externa da mesa da viga, linha no topo do piso, até 6 m por painel, folga de 20; seta dupla = lado de fora.\n" +
                    "3. Ajustar pela viga: acha a viga sob cada painel e ajusta CH01 (largura e topo) e piso. Rode de novo se mudar viga ou piso.\n" +
                    "4. Corrimão de escada: selecione as longarinas (vigas inclinadas); gera o corrimão do lado de fora, alturas a partir do bocel.\n" +
                    "5. Atualizar escadas: trocou a viga ou a escada mudou? Regenera os corrimãos já gerados (CH01, montantes e alturas) - os selecionados ou todos.\n" +
                    "6. Exportar para o AS: grava o plano (.json); o diálogo abre na pasta do projeto .rvt. Com painéis selecionados, só eles vão no plano.\n" +
                    "7. No Advance Steel, aba AS RM 1.1: importe a estrutura (.smlx), clique em Plano do Revit e escolha o plano; o AS gera as peças de fabricação nas mesmas posições. Chapas: Chapas do Revit; escadas marinheiro: Escada marinheiro.\n" +
                    "8. IFC: exporte o IFC do AS (modelo de fabricação) e use Vincular IFC no Revit para coordenação."
            };
            td.Show();
            return Result.Succeeded;
        }
    }
}
