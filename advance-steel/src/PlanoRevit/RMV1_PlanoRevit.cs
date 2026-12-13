using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DocumentManagement;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using Forms=System.Windows.Forms;

namespace RMV1
{
    /// <summary>26/10/2026 (AS RM 1.1.1): ligação da rotina preservada do Plano do Revit (PAG_GuardaCorpo.ExecutaPlano) com
    /// PlanoRevitPolicy. Lê as etiquetas do modelo (somente leitura), lê/grava o registro de origem ao lado do DWG e pergunta
    /// ao usuário antes de apagar. Chamado ANTES de qualquer alteração do modelo.</summary>
    public static class PlanoRevit
    {
        static string Model=>AcApp.DocumentManager.MdiActiveDocument?.Name??"";
        public static string RegistroPath(string model)=>model+".rmv1.plano-revit.json";
        static PlanoRevitRegistro LerRegistro(string model,out string aviso)
        {
            aviso=null;
            try{
                if(string.IsNullOrEmpty(model)||!File.Exists(model))return null;
                string file=RegistroPath(model);if(!File.Exists(file))return null;
                return JsonSerializer.Deserialize<PlanoRevitRegistro>(File.ReadAllText(file));
            }catch(Exception error){aviso="  AVISO: registro de origem ilegível ("+error.Message+"); tratado como origem desconhecida - nada é apagado sem sua confirmação.\n";return null;}
        }
        /// <summary>Etiquetas "RMV1CE:" dos objetos do modelo, só leitura (mesmo atributo usado pela rotina preservada).</summary>
        public static List<string> TagsNoModelo()
        {
            var tags=new List<string>();
            using(var access=new DocumentAccess(null,true))
            {
                DatabaseManager.GetModelObjectIds(out var ids);
                foreach(var id in ids)
                {
                    using var aberto=DatabaseManager.Open(id);   // descartado ao fim da volta, dentro do DocumentAccess (A-4)
                    if(aberto is not AtomicElement part)continue;
                    string tag=null;try{tag=part.GetUserAttribute(RMV1.Base.GuardaCorpo.Construtor.ATRIB);}catch{}
                    if(tag!=null&&tag.StartsWith(PlanoRevitPolicy.Prefixo,StringComparison.Ordinal))tags.Add(tag);
                }
            }
            return tags;
        }
        static PlanoRevitResposta Perguntar(PlanoRevitAvaliacao a)
        {
            if(!Forms.SystemInformation.UserInteractive)return PlanoRevitResposta.SemInterface;
            var (texto,botoes,padrao)=PlanoRevitPolicy.Pergunta(a);
            var resposta=Forms.MessageBox.Show(texto,"AS RM 1.1 — Plano do Revit",botoes==3?Forms.MessageBoxButtons.YesNoCancel:Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Warning,
                padrao==3?Forms.MessageBoxDefaultButton.Button3:padrao==2?Forms.MessageBoxDefaultButton.Button2:Forms.MessageBoxDefaultButton.Button1);
            return resposta==Forms.DialogResult.Yes?PlanoRevitResposta.Sim:resposta==Forms.DialogResult.No?PlanoRevitResposta.Nao:PlanoRevitResposta.Cancelar;
        }
        /// <summary>Decide o que o plano pode apagar. Cancelado = a rotina retorna sem alterar nada.</summary>
        public static PlanoRevitDecisao Decidir(JsonElement root)
        {
            string busy=PlatformExecutor.BusyReason();
            if(busy!=null)return new PlanoRevitDecisao{Cancelado=true,Relatorio="Plano do Revit NÃO importado: "+busy};
            var registro=LerRegistro(Model,out string aviso);
            var avaliacao=PlanoRevitPolicy.Avaliar(root,TagsNoModelo(),registro);
            var decisao=PlanoRevitPolicy.Decidir(avaliacao,PlanoRevitPolicy.PrecisaPerguntar(avaliacao)?Perguntar(avaliacao):PlanoRevitResposta.NaoPerguntado);
            if(aviso!=null)decisao.Relatorio=aviso+decisao.Relatorio;
            return decisao;
        }
        /// <summary>Atualiza o registro de origem depois da importação (só com o DWG salvo em disco). Retorna linha para o relatório.</summary>
        public static string Registrar(JsonElement root,PlanoRevitDecisao decisao)
        {
            try{
                string model=Model;if(string.IsNullOrEmpty(model)||!File.Exists(model))return "  registro de origem não gravado: salve o DWG para guardar de qual projeto do Revit vieram os corrimãos.\n";
                var novo=PlanoRevitPolicy.Registrar(decisao?.Avaliacao?.Registro,root,decisao?.Apagar,DateTime.UtcNow);
                string file=RegistroPath(model),tmp=file+".tmp-"+Guid.NewGuid().ToString("N");
                File.WriteAllText(tmp,JsonSerializer.Serialize(novo,new JsonSerializerOptions{WriteIndented=true}),new UTF8Encoding(false));File.Move(tmp,file,true);
                return "";
            }catch(Exception error){return "  AVISO: registro de origem não gravado ("+error.Message+").\n";}
        }
    }
}