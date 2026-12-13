using System;
using System.Collections.Generic;
using System.Linq;

namespace RMV1.Fluxos
{
    public sealed class PlatformSettings
    {
        public bool Arrangement {get;set;}=true;
        public bool Elevations {get;set;}=true;
        public bool Bases {get;set;}=true;
        public bool Tables {get;set;}=true;
        public bool Annotations {get;set;}=true;
        public bool Dimensions {get;set;}=true;
        public bool Quality {get;set;}=true;
        public bool Pdf {get;set;}=true;
        public bool Dwg {get;set;}=true;
        public bool Nc {get;set;}=true;
        public bool Compact {get;set;}=true;
        /// <summary>08/11/2026 (usuário: "não precisa fazer o fluxo com a revisão com a I.A; colocar uma opção de ativar e desativar na
        /// janela do plugin"): revisão das folhas pelo Claude no fim (revisao_claude.py) e movimentos de detalhe propostos pela IA no
        /// reparo das folhas (reparo_folhas.py ia). DESLIGADA por padrão - perfil salvo antes desta opção também fica desligado. Não é
        /// etapa: revisao_manual continua (lista do "Próximo problema" e reparo automático do plugin); só a parte da IA é pulada.</summary>
        public bool AiReview {get;set;}
    }
    public sealed partial class FlowSettings
    {
        public PlatformSettings Platform {get;set;}=new();
    }
    public static class JobPolicy
    {
        public static readonly HashSet<string> Recoverable=new(StringComparer.Ordinal){"quadro","dados","tabelas","notas","montagem","elevacoes","bases","organizar","rearranjar","pdf","cotas","ajustes","dwg","mudancas","excel","conferir","qualidade","corrigir","revisao_manual","entrega"};
        public static List<string> Stages(string mode,PlatformSettings p,IEnumerable<string> generation)
        {
            IEnumerable<string> raw=mode switch {
                "generate" or "full"=>generation,
                "materials"=>new[]{"dados","tabelas","pdf","excel","conferir"},
                "deliver"=>new[]{"dados","tabelas","excel","pdf","dwg","conferir","entrega"},
                "verify"=>new[]{"dados","conferir","qualidade"},
                "refine"=>new[]{"dados","corrigir","pdf","dwg","excel","qualidade","revisao_manual","conferir","entrega"},
                // 11/11/2026: "elevacoes" cria de novo as folhas de montagem (DM) e elas saíam SEM as notas ("1. Cotas em milímetros...")
                // até um Gerar completo - a etapa notas vem logo depois (plataforma 1010, DM-02).
                // 12/11/2026: a folha de marcas gerais recriada também saía com o carimbo sem PÁGINA (002 em vez de DM-02) e sem a
                // linha de revisão, que a etapa tabelas preenche - tabelas logo depois de elevacoes (desligada em Perfil e opções, sai).
                // A etapa elevacoes também refaz as anotações da folha de arranjo e limpa os números redesenhados dela (PAG-AJUSTE, das
                // cotas antigas): ajustes roda depois do 1º PDF (lê o PDF) e o PDF sai de novo se algo mudou.
                "tags"=>new[]{"dados","montagem","elevacoes","tabelas","notas","pdf","ajustes","pdf","qualidade"},
                // 11/11/2026 (MCP, etapa "refazer"): o modelo mudou (peça apagada, corte corrigido) e as folhas de peças e de conjuntos
                // do AS precisam ser REDESENHADAS - "generate"/"full" reaproveitam as folhas existentes. É a soma dos botões
                // "Refazer folhas de peças" e "Refazer folhas de conjuntos" do painel, agora como job (diário, job.log, conferência
                // de marcas e geometria no fim). Sem "polivigas": inverter tubo curvado muda a geometria e o job recusaria o resultado.
                // Folha editada à mão (protegida) faz refazer_* parar antes de mexer em qualquer coisa: liberar com folha_liberar.
                // As folhas de montagem (DM: elevações, marcas gerais, bases) saem do modelo e também são refeitas - a tabela da DM-02
                // ficou com o comprimento antigo (1475) das mãos-francesas quando só as folhas do AS foram redesenhadas.
                "redraw"=>new[]{"refazer_pecas","refazer_conjuntos","quadro","dados","elevacoes","bases","tabelas","notas","montagem","organizar","rearranjar","pdf","cotas","pdf","ajustes","pdf","nc","excel","conferir","qualidade","corrigir","pdf","dwg","qualidade"},
                _=>throw new InvalidOperationException("Operação de plataforma desconhecida.")};
            if(mode=="materials"&&!p.Tables||mode=="tags"&&!p.Annotations)raw=new[]{"dados","conferir"};
            var result=raw.Where(s=>Enabled(s,p)).ToList();
            if(mode=="full")result.AddRange(new[]{"conferir","entrega"});
            return result;
        }
        /// <summary>26/10/2026 (fluxo fora do caminho feliz): "Lista de materiais" com Tabelas desativada e "Atualizar tags"
        /// com Tags desativada viravam só leitura+conferência e terminavam "Concluído" sem produzir o que o botão promete.
        /// Agora o pedido é recusado ANTES de abrir job, com o que fazer. null = pode iniciar.</summary>
        public static string Blocker(string mode,PlatformSettings p)
        {
            p??=new PlatformSettings();
            if(mode=="materials"&&!p.Tables)return "A opção \"Tabelas RM e planilha\" está desativada neste modelo, então o botão Lista de materiais não teria o que atualizar.\nAbra Projeto > Perfil e opções, marque \"Tabelas RM e planilha\" e clique em Salvar opções. Nada foi executado.";
            if(mode=="tags"&&!p.Annotations)return "A opção \"Tags e anotações\" está desativada neste modelo, então o botão Atualizar tags não teria o que atualizar.\nAbra Projeto > Perfil e opções, marque \"Tags e anotações\" e clique em Salvar opções. Nada foi executado.";
            return null;
        }
        /// <summary>Etapa que pode ser retomada pelo botão Retomar (sem repetir operação nativa ambígua).</summary>
        public static bool CanResumeAt(string stage)=>string.IsNullOrEmpty(stage)||Recoverable.Contains(stage);
        /// <summary>26/10/2026: etapa que NUNCA começou (status "queued": cancelamento na fronteira, antes do início) pode
        /// ser retomada mesmo sendo nativa - não há resultado parcial a duplicar. Antes, Cancelar e depois Retomar era
        /// recusado em quase toda a geração (eixos, arranjo, fabricar, nc...).</summary>
        public static bool CanResumeAt(string stage,string stepStatus)=>stepStatus=="queued"||CanResumeAt(stage);
        public static bool Enabled(string stage,PlatformSettings p)=>stage switch {
            "arranjo" or "arranjo!" or "eixos" or "eixos!"=>p.Arrangement,"elevacoes"=>p.Elevations,"bases" or "previa"=>p.Bases,
            "tabelas" or "excel"=>p.Tables,"montagem" or "notas"=>p.Annotations,
            "organizar"=>p.Dimensions,"cotas" or "ajustes"=>p.Dimensions&&p.Pdf,
            "qualidade" or "corrigir" or "revisao_manual"=>p.Quality&&p.Pdf,
            "pdf"=>p.Pdf,"dwg" or "mudancas"=>p.Dwg,"nc"=>p.Nc,"rearranjar"=>p.Compact,_=>true};
    }
}
