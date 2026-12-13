// AS RM 2.0 (08/11/2026) - MCP, fase F2: o fluxo de pranchas pelo MCP. As ferramentas só chamam o que os botões já chamam
// (PlatformExecutor.Start/Resume/Cancel, Runtime.SyncModelPath/GuardSaved); o job continua o mesmo (Executar_Job_RMV1.ps1 + etapas).
// Contexto de aplicação, como a A-API roda platform-* (o job é um processo externo; o AS só registra e acompanha).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RMV1.Fluxos;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace RMV1.Mcp
{
    static class McpFluxo
    {
        static readonly Dictionary<string,string> Modos=new(StringComparer.OrdinalIgnoreCase)
        {
            ["completo"]="full",["gerar"]="generate",["materiais"]="materials",["entregar"]="deliver",["tags"]="tags",["refinar"]="refine",
            ["refazer"]="redraw",   // 11/11/2026: redesenha as folhas de peças e de conjuntos depois de mudar o modelo (JobPolicy "redraw")
        };

        [Ferramenta("salvar_modelo",Escrita=true,PodeSemSalvar=true,EsperaMaximaS=60)]
        static object SalvarModelo(JsonElement a)
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument??throw new RecusaMcp("Nenhum documento aberto no AS.");
            if(!File.Exists(doc.Name))throw new RecusaMcp("O desenho nunca foi salvo (não tem arquivo): o usuário precisa escolher onde salvar.");
            bool sujo=RMV1.Fluxos.FlowPolicy.UnsavedObjectChanges(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD")));
            if(!sujo)return new{status="ja_salvo",arquivo=doc.Name};
            // o mesmo Ctrl+S do usuário: QSAVE na fila do documento (o AS grava no próprio fluxo dele); confira com 'estado' (salvo=true)
            doc.SendStringToExecute("_.QSAVE ",true,false,false);
            McpHost.Registrar("salvar_modelo","QSAVE "+doc.Name,true,0,"escrita");
            return new{status="salvamento_enviado",arquivo=doc.Name,conferir="chame 'estado' em alguns segundos: modelo.salvo deve ficar true"};
        }

        [Ferramenta("fluxo_preparar",Escrita=true,EsperaMaximaS=120)]
        static object Preparar(JsonElement a)
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument??throw new RecusaMcp("Nenhum documento aberto no AS.");
            string modelo=doc.Name;
            Runtime.GuardSaved();   // modelo salvo + SyncModelPath (cópia/modelo movido com o mesmo GUID e nome: o .rmv1.fluxo.json passa a apontar para cá)
            var feito=new List<string>();
            var projeto=FlowStore.Read(modelo);
            string origem=A.Texto(a,"copiar_cadastro_de");
            string cadastro=RMV1.Base.Painel.Obra.Achar(modelo);
            if(origem!=null)
            {
                if(cadastro!=null)throw new RecusaMcp("Este modelo já tem cadastro da plataforma ("+cadastro+"); nada foi copiado.");
                origem=Path.GetFullPath(origem.Trim().Trim('"'));
                if(!File.Exists(origem))throw new RecusaMcp("Cadastro de origem não existe: "+origem);
                var j=(JsonObject)JsonNode.Parse(File.ReadAllText(origem,Encoding.UTF8));
                string antigo=(string)j["modelo"]??throw new RecusaMcp("O cadastro de origem não tem 'modelo'.");
                string pastaAntiga=Path.GetDirectoryName(antigo),baseAntiga=Path.GetFileNameWithoutExtension(antigo);
                string pastaNova=Path.GetDirectoryName(modelo),baseNova=Path.GetFileNameWithoutExtension(modelo);
                string Rebase(string p)
                {
                    if(string.IsNullOrWhiteSpace(p))return p;
                    string full=Path.GetFullPath(p);
                    if(!full.StartsWith(pastaAntiga+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&!full.Equals(pastaAntiga,StringComparison.OrdinalIgnoreCase))
                        throw new RecusaMcp("O cadastro de origem tem caminho fora da pasta do modelo dele: "+p+". Copie à mão pelo botão Cadastro da plataforma.");
                    string rel=Path.GetRelativePath(pastaAntiga,full);
                    // pastas do AS e do fluxo levam o nome do DWG (ex.: <modelo>\Details, Automacao_<modelo>)
                    if(!baseAntiga.Equals(baseNova,StringComparison.Ordinal))rel=string.Join(Path.DirectorySeparatorChar,rel.Split(Path.DirectorySeparatorChar).Select(s=>s.Replace(baseAntiga,baseNova)));
                    return Path.Combine(pastaNova,rel);
                }
                j["modelo"]=modelo;
                foreach(var k in new[]{"detalhes","nc","trabalho","pdf","extras"})if(j[k] is JsonValue v&&v.TryGetValue<string>(out var s)&&s.Length>0)j[k]=Rebase(s);
                j["projeto"]=baseNova;
                string destino=Path.Combine(pastaNova,"Automacao_"+RMV1.Base.Painel.Obra.Nome(baseNova),"Fluxo_"+RMV1.Base.Painel.Obra.Nome(baseNova)+".json");
                if(File.Exists(destino))throw new RecusaMcp("Já existe "+destino+" (de outro modelo?). Confira antes de sobrescrever.");
                Directory.CreateDirectory(Path.GetDirectoryName(destino));
                foreach(var k in new[]{"trabalho","pdf"})if(j[k] is JsonValue v&&v.TryGetValue<string>(out var s)&&s.Length>0)Directory.CreateDirectory(s);
                RMV1.Base.Painel.Obra.Gravar(destino,j);
                McpHost.Registrar("fluxo_preparar","cadastro copiado de "+origem+" para "+destino,true,0,"escrita");
                feito.Add("cadastro da plataforma copiado de "+origem+" (caminhos trocados para esta pasta): "+destino);
                cadastro=destino;
            }
            var pend=new List<string>();
            if(projeto==null)pend.Add("Sem perfil do fluxo (.rmv1.fluxo.json): o usuário escolhe em Projeto > Perfil e opções.");
            if(projeto?.ActiveProfile=="PLATAFORMA_GUARDA_CORPO"&&cadastro==null)pend.Add("Sem cadastro da plataforma: botão Projeto > Cadastro da plataforma, ou copiar_cadastro_de=<Fluxo_*.json de outro modelo>.");
            if(!File.Exists(modelo+".rmv1.obra.json"))pend.Add("Sem dados de emissão (.rmv1.obra.json): Projeto > Dados de emissão.");
            return new{modelo,perfil=projeto?.ActiveProfile,modelo_inteiro=projeto?.Active?.WholeModel,opcoes_plataforma=projeto?.ActiveProfile=="PLATAFORMA_GUARDA_CORPO"?projeto.Active.Platform:null,
                cadastro,dados_emissao=File.Exists(modelo+".rmv1.obra.json")?modelo+".rmv1.obra.json":null,feito,pendencias=pend,pronto=pend.Count==0};
        }

        [Ferramenta("fluxo_executar",Escrita=true,EsperaMaximaS=180)]
        static object Executar(JsonElement a)
        {
            string etapa=A.Texto(a,"etapa")??throw new RecusaMcp("Informe etapa: completo, gerar, refazer, materiais, entregar, tags, refinar ou retomar.");
            var doc=AcApp.DocumentManager.MdiActiveDocument??throw new RecusaMcp("Nenhum documento aberto no AS.");
            Runtime.GuardSaved();
            var projeto=FlowStore.Read(doc.Name)??throw new RecusaMcp("Este modelo não tem perfil do fluxo. Use fluxo_preparar e Projeto > Perfil e opções.");
            if(projeto.ActiveProfile!="PLATAFORMA_GUARDA_CORPO")
                throw new RecusaMcp("Pelo MCP, por enquanto, só o fluxo da plataforma (perfil Plataforma e guarda-corpo). Para "+projeto.ActiveProfile+" use os botões 1-4 da faixa AS RM 2.0.");
            object r=etapa.Equals("retomar",StringComparison.OrdinalIgnoreCase)?PlatformExecutor.Resume()
                :Modos.TryGetValue(etapa,out var modo)?PlatformExecutor.Start(modo)
                :throw new RecusaMcp("etapa deve ser: "+string.Join(", ",Modos.Keys)+" ou retomar.");
            McpHost.Registrar("fluxo_executar",etapa+" em "+doc.Name,true,0,"escrita");
            return new{iniciado=true,etapa,acompanhar="chame fluxo_job (pode ser durante a execução); o AS fica ocupado para as outras ferramentas até o fim",job=r};
        }

        [Ferramenta("fluxo_cancelar",Escrita=true,PodeSemSalvar=true,DuranteJob=true,Contexto=Contexto.Livre,EsperaMaximaS=30)]
        static object Cancelar(JsonElement a)
        {
            string id=A.Texto(a,"job_id")??throw new RecusaMcp("Informe job_id (o jobId de fluxo_job).");
            return PlatformExecutor.Cancel(id);
        }
    }
}
