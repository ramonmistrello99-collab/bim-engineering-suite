using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
namespace PAGold.RevitTools
{
    static class DiagnosticoRevit
    {
        static readonly FilaDiagnostico fila=new();
        public static string ArquivoLog=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RVT RM","Logs","diagnostico-"+DateTime.Today.ToString("yyyyMMdd")+".log");
        // Revit may pass different managed Document wrappers to IUpdater and Idling.
        // The native document path/title is stable across those callbacks.
        static string Chave(Document d)=>d.PathName+"|"+d.Title;
        public static string Peca(Element e)
        {
            string item=e?.LookupParameter("PAG_Item")?.AsString();
            return e==null?"Projeto":"Peça "+(string.IsNullOrWhiteSpace(item)?"":item+" ")+"(ID "+e.Id.Value+")";
        }
        static void Gravar(Document d,string texto)
        {
            try{Directory.CreateDirectory(Path.GetDirectoryName(ArquivoLog));File.AppendAllText(ArquivoLog,DateTime.Now.ToString("s")+" | "+d.Title+" | "+texto+Environment.NewLine);}
            catch{} // An unavailable log must not interrupt the user's transaction.
        }
        public static void Falha(Document d,Element e,string etapa,Exception erro)
        {
            string msg=erro is FalhaAtualizacaoChapa?erro.Message+" Confira os parâmetros e use Atualizar chapas.":
                "Não foi possível "+etapa+". "+(etapa.StartsWith("carregar")?"Use Família de chapas para tentar novamente.":
                    etapa.Contains("marinheiro")?"Use Atualizar marinheiros para tentar novamente.":"Confira os parâmetros e tente novamente.");
            var aviso=new AvisoAtualizacao{Documento=Chave(d),Elemento=e?.Id.Value??0,Peca=Peca(e),Etapa=etapa,Mensagem=msg,Detalhe=erro.ToString()};
            if(fila.Registrar(aviso))Gravar(d,aviso.Texto+Environment.NewLine+aviso.Detalhe);
        }
        public static void RepresentacaoAlternativa(Document d,Element e,Exception erro)=>Gravar(d,Peca(e)+" | Forma em faces: "+erro);
        public static void Resolvido(Document d,Element e)=>fila.Resolvido(Chave(d),e.Id.Value);
        public static List<AvisoAtualizacao> Consumir(Document d,IEnumerable<long> ids=null)=>fila.Consumir(Chave(d),ids);
        public static void AoOcioso(object sender,Autodesk.Revit.UI.Events.IdlingEventArgs args)
        {
            var ui=sender as UIApplication;var uidoc=ui?.ActiveUIDocument;var d=uidoc?.Document;
            if(d==null||d.IsModifiable)return;
            var avisos=Consumir(d);if(avisos.Count==0)return;
            try
            {
                var td=new TaskDialog("Conferir peças")   // título = só o assunto: o Revit põe "RVT RM 1.1 - " na frente (29/10/2026; sem usar o Comum, o Diagnostico fica fora do ciclo)
                {
                    MainInstruction=avisos.Any(a=>a.Elemento>0)?"Há "+avisos.Where(a=>a.Elemento>0).Select(a=>a.Elemento).Distinct().Count()+" peça(s) com problema na atualização.":"Há um problema na atualização.",
                    MainContent=string.Join("\n\n",avisos.Take(4).Select(a=>a.Texto))+
                        (avisos.Count>4?"\n\nOutros problemas estão nos detalhes.":""),
                    ExpandedContent=string.Join("\n\n",avisos.Select(a=>a.Texto))+"\n\nRegistro técnico: "+ArquivoLog,
                    CommonButtons=TaskDialogCommonButtons.Close
                };
                var ids=avisos.Where(a=>a.Elemento>0).Select(a=>new ElementId(a.Elemento)).Where(id=>d.GetElement(id)!=null).Distinct().ToList();
                if(ids.Count>0)td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Selecionar as peças com problema");
                if(td.Show()==TaskDialogResult.CommandLink1){uidoc.Selection.SetElementIds(ids);uidoc.ShowElements(ids);}
            }
            catch(Exception ex){Gravar(d,"Exibir diagnóstico: "+ex);}
        }
    }
}
