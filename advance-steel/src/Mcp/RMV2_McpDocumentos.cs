// AS RM 2.0 (11/11/2026) - MCP: abrir/ativar um modelo (abrir_modelo). Na reemissão da plataforma 1010 a IA pediu três vezes ao
// usuário para abrir o DWG ("abre aí, para de pedir tudo") e acabou abrindo por COM, por fora do MCP. É a ÚNICA ferramenta que
// troca o documento ativo, e só quando chamada para isso: recusa com job do fluxo em andamento e nunca fecha nada.
// Contexto de Sessão (fio principal, sem travar o documento ativo), como as ferramentas que abrem folhas; o AcordarCom do fim de
// toda ferramenta de Sessão devolve o documento ativo ao COM (senão o job seguinte para em "modelo não está aberto").
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Autodesk.AutoCAD.ApplicationServices;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace RMV1.Mcp
{
    static class McpDocumentos
    {
        static bool Mesmo(string a,string b)
        {
            try{return string.Equals(Path.GetFullPath(a),Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);}catch{return false;}
        }

        [Ferramenta("abrir_modelo",Escrita=true,PodeSemSalvar=true,Contexto=Contexto.Sessao,EsperaMaximaS=180)]
        static object AbrirModelo(JsonElement a)
        {
            string pedido=(A.Texto(a,"arquivo")??"").Trim().Trim('"');
            if(pedido.Length==0)throw new RecusaMcp("Informe 'arquivo' (caminho completo do DWG do modelo).");
            string arquivo;try{arquivo=Path.GetFullPath(Environment.ExpandEnvironmentVariables(pedido));}catch(Exception ex){throw new RecusaMcp("Caminho inválido: "+ex.Message);}
            if(!string.Equals(Path.GetExtension(arquivo),".dwg",StringComparison.OrdinalIgnoreCase))throw new RecusaMcp("Só abre DWG (veio "+Path.GetExtension(arquivo)+").");
            if(!File.Exists(arquivo))throw new RecusaMcp("Arquivo não existe: "+arquivo);
            if(PlatformExecutor.IsBusy)throw new RecusaMcp("Há uma execução do fluxo de pranchas em andamento neste Advance Steel; trocar de desenho agora faria a etapa falhar. Espere terminar (fluxo_job) e repita. Nada foi feito.");
            bool leitura=A.Bool(a,"somente_leitura",false);
            var dm=AcApp.DocumentManager;
            string antes=dm.MdiActiveDocument?.Name??"";
            Document alvo=null;
            foreach(Document d in dm)if(Mesmo(d.Name,arquivo)){alvo=d;break;}
            bool jaAberto=alvo!=null;
            if(alvo==null)
            {
                try{alvo=dm.Open(arquivo,leitura);}
                catch(Exception ex){throw new RecusaMcp("O Advance Steel não abriu "+arquivo+": "+ex.Message+" (arquivo aberto em outro programa, de versão mais nova ou em recuperação?). Nada foi alterado.");}
                if(alvo==null)throw new RecusaMcp("O Advance Steel não devolveu o documento de "+arquivo+". Confira a janela do AS.");
            }
            if(dm.MdiActiveDocument!=alvo)dm.MdiActiveDocument=alvo;
            var abertos=new List<string>();foreach(Document d in dm)abertos.Add(d.Name);
            bool ativo=dm.MdiActiveDocument==alvo;
            McpHost.Registrar("abrir_modelo",(jaAberto?"ativado ":"aberto ")+arquivo+(leitura&&!jaAberto?" (somente leitura)":""),ativo,0,"escrita");
            if(!ativo)throw new RecusaMcp("O desenho "+(jaAberto?"já estava aberto":"foi aberto")+", mas o Advance Steel não o deixou ativo (ativo: "+(dm.MdiActiveDocument?.Name??"nenhum")+"). Confira a janela do AS.");
            return new{arquivo=alvo.Name,ja_estava_aberto=jaAberto,ativo,somente_leitura=alvo.IsReadOnly,ativo_antes=antes,documentos_abertos=abertos,
                proximo="estado (modelo.salvo, perfil do fluxo); um modelo recém-aberto pode aparecer como não salvo: salvar_modelo antes de fluxo_executar"};
        }
    }
}
