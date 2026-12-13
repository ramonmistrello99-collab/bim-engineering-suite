// AS RM 2.0 (11/11/2026) - MCP: etapas AVULSAS do fluxo de pranchas como job (fluxo_etapas). Na reemissão da plataforma 1010 a
// folha de montagem recriada ficou sem as notas e não havia como rodar só "notas,pdf" pelo MCP: os modos de fluxo_executar são
// pacotes fechados, e o comando do painel (RMV1P_ETAPA) roda fora do job - sem diário, sem job.log e com o Python do PATH.
// Aqui a lista é validada por RMV1.Fluxos.EtapasAvulsas e vai para o MESMO executor dos botões (PlatformExecutor.StartStages).
using System;
using System.Linq;
using System.Text.Json;
using RMV1.Fluxos;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace RMV1.Mcp
{
    static class McpFluxoEtapas
    {
        [Ferramenta("fluxo_etapas",Escrita=true,EsperaMaximaS=180)]
        static object Etapas(JsonElement a)
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument??throw new RecusaMcp("Nenhum documento aberto no AS.");
            string texto=string.Join(",",A.Lista(a,"etapas"));
            Runtime.GuardSaved();
            var projeto=FlowStore.Read(doc.Name)??throw new RecusaMcp("Este modelo não tem perfil do fluxo. Use fluxo_preparar e Projeto > Perfil e opções.");
            if(projeto.ActiveProfile!="PLATAFORMA_GUARDA_CORPO")
                throw new RecusaMcp("Etapas avulsas valem para o fluxo da plataforma (perfil Plataforma e guarda-corpo). Perfil deste modelo: "+projeto.ActiveProfile+".");
            System.Collections.Generic.List<string> etapas,desligadas;
            try{etapas=EtapasAvulsas.Validar(texto,projeto.Active.Platform,out desligadas);}
            catch(InvalidOperationException ex){throw new RecusaMcp(ex.Message);}
            object job=PlatformExecutor.StartStages(etapas);
            McpHost.Registrar("fluxo_etapas",string.Join(",",etapas)+" em "+doc.Name,true,0,"escrita");
            return new{iniciado=true,etapas,desligadas_nas_opcoes=desligadas.Count>0?desligadas:null,
                acompanhar="chame fluxo_job (pode ser durante a execução); o AS fica ocupado para as outras ferramentas até o fim e o usuário não deve usar o AS",job};
        }
    }
}
