// AS RM 2.0 (11/11/2026) - política das ETAPAS AVULSAS do fluxo da plataforma (MCP fluxo_etapas; PlatformExecutor.StartStages).
// Puro (sem AutoCAD): a lista vem como texto ("notas,pdf") e sai validada, na ordem pedida. Só entram etapas que TRATAM folhas que
// já existem. Ficam de fora, com o motivo: o que numera ou muda o modelo, o que cria/redesenha folha nativa do AS (use
// fluxo_executar gerar/refazer) e a entrega (use fluxo_executar entregar: ela tem a trava da nota mínima e o pacote).
// Os nomes são os casos do switch de Fluxo_Pranchas_PAGold.ps1 (test-mcp.py confere os dois lados).
using System;
using System.Collections.Generic;
using System.Linq;

namespace RMV1.Fluxos
{
    public static class EtapasAvulsas
    {
        /// <summary>Valor de "operation" no diário do job (contratos/job.schema.json).</summary>
        public const string Mode="stages";
        public static readonly string[] Permitidas={"quadro","dados","tabelas","notas","montagem","elevacoes","bases","organizar","rearranjar","pdf","cotas","ajustes",
            "nc","dwg","mudancas","excel","conferir","qualidade","corrigir","revisao_manual","situacao"};
        static readonly Dictionary<string,string> Recusadas=new(StringComparer.Ordinal)
        {
            ["refazer_pecas"]="redesenha as folhas de peças do AS: use fluxo_executar etapa=refazer",
            ["refazer_conjuntos"]="redesenha as folhas de conjuntos do AS: use fluxo_executar etapa=refazer",
            ["fabricar"]="numera e cria as pranchas do AS: use fluxo_executar etapa=gerar",
            ["numerar"]="renumera o modelo: use fluxo_executar etapa=gerar (a numeração é conferida antes e depois)",
            ["pecas_iguais"]="muda marcas do modelo: use fluxo_executar etapa=gerar",
            ["projeto"]="grava os dados de projeto no modelo: use fluxo_executar etapa=gerar",
            ["polivigas"]="inverte tubos curvados (muda a geometria que o job confere no fim): use o painel do plugin",
            ["desenhos"]="roda os processos de desenho do AS: use fluxo_executar etapa=gerar ou refazer",
            ["arranjo"]="cria as folhas de arranjo do AS: use fluxo_executar etapa=gerar",
            ["arranjo!"]="refaz as folhas de arranjo do AS: use o painel do plugin",
            ["eixos"]="cria eixos no modelo: use fluxo_executar etapa=gerar",
            ["eixos!"]="recria eixos no modelo: use o painel do plugin",
            ["entrega"]="monta o pacote de entrega: use fluxo_executar etapa=entregar",
            ["previa"]="só serve ao painel do plugin (prévia da folha de bases)",
        };
        /// <summary>"notas, pdf" -> ["notas","pdf"]. Etapa desconhecida ou recusada: InvalidOperationException dizendo qual e o que usar.
        /// Etapa desligada em Perfil e opções (PDF, Tabelas...): sai da lista e vai para <paramref name="desligadas"/>; se não sobrar
        /// nenhuma, recusa. Etapa repetida é mantida (pdf,cotas,pdf é uma sequência real do fluxo).</summary>
        public static List<string> Validar(string texto,PlatformSettings opcoes,out List<string> desligadas)
        {
            desligadas=new List<string>();
            var nomes=(texto??"").Split(new[]{',',';',' ','\t','\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(s=>s.Trim().ToLowerInvariant()).Where(s=>s.Length>0).ToList();
            if(nomes.Count==0)throw new InvalidOperationException("Informe as etapas, na ordem, separadas por vírgula (ex.: notas,pdf). Etapas aceitas: "+string.Join(", ",Permitidas)+".");
            if(nomes.Count>40)throw new InvalidOperationException("Etapas demais ("+nomes.Count+"; máximo 40).");
            foreach(string n in nomes)
            {
                if(Recusadas.TryGetValue(n,out string motivo))throw new InvalidOperationException("A etapa \""+n+"\" não roda avulsa: "+motivo+". Nada foi executado.");
                if(Array.IndexOf(Permitidas,n)<0)throw new InvalidOperationException("Etapa desconhecida: \""+n+"\". Etapas aceitas: "+string.Join(", ",Permitidas)+". Nada foi executado.");
            }
            var ativas=new List<string>();
            foreach(string n in nomes){if(JobPolicy.Enabled(n,opcoes??new PlatformSettings()))ativas.Add(n);else if(!desligadas.Contains(n))desligadas.Add(n);}
            if(ativas.Count==0)throw new InvalidOperationException("Todas as etapas pedidas ("+string.Join(", ",nomes)+") estão desligadas em Projeto > Perfil e opções deste modelo. Nada foi executado.");
            return ativas;
        }
    }
}
