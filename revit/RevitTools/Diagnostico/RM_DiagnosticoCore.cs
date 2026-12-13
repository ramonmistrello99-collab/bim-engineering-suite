using System;
using System.Collections.Generic;
using System.Linq;
namespace PAGold.RevitTools
{
    public sealed class AvisoAtualizacao
    {
        public string Documento, Peca, Etapa, Mensagem, Detalhe;
        public long Elemento;
        public string Texto => Peca+": "+Mensagem;
    }
    public sealed class FilaDiagnostico
    {
        readonly Dictionary<string,AvisoAtualizacao> pendentes=new();
        readonly Dictionary<string,string> registrados=new();
        static string Chave(string doc,long id,string etapa)=>doc+"|"+id+"|"+etapa;
        public bool Registrar(AvisoAtualizacao aviso)
        {
            string key=Chave(aviso.Documento,aviso.Elemento,aviso.Etapa);
            if(registrados.TryGetValue(key,out var old)&&old==aviso.Mensagem)return false;
            registrados[key]=aviso.Mensagem;pendentes[key]=aviso;return true;
        }
        public List<AvisoAtualizacao> Consumir(string doc,IEnumerable<long> elementos=null)
        {
            var ids=elementos==null?null:new HashSet<long>(elementos);
            var keys=pendentes.Where(p=>p.Value.Documento==doc&&(ids==null||ids.Contains(p.Value.Elemento))).Select(p=>p.Key).ToList();
            var result=keys.Select(k=>pendentes[k]).ToList();foreach(var k in keys)pendentes.Remove(k);return result;
        }
        public void Resolvido(string doc,long id)
        {
            string prefix=doc+"|"+id+"|";
            foreach(var key in registrados.Keys.Where(k=>k.StartsWith(prefix,StringComparison.Ordinal)).ToList())
            {registrados.Remove(key);pendentes.Remove(key);}
        }
    }
    public sealed class FalhaAtualizacaoChapa:Exception
    {
        public bool FormaPreservada {get;}
        public FalhaAtualizacaoChapa(string motivo,bool preservada,Exception causa):base(motivo+" "+
            (preservada?"A forma anterior foi mantida.":"Confira a forma da peça antes de continuar."),causa){FormaPreservada=preservada;}
    }
}
