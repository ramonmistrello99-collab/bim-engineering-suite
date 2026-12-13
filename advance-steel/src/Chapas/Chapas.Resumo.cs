// 28/10/2026 (ensaio de interface, item 6): a janela final das "Chapas do Revit" listava UniqueIds do Revit ("d051aa37-…-0004efd1")
// e dados internos da calibração do cone ("iter 0: bocas d1/d2 … -> refaz"), cortada. Agora: uma linha por chapa do plano com o
// ITEM (PAG_Item do plano, ex. EX-03) e o tipo, e o resumo "N criadas, M com aviso, K com erro"; o detalhe técnico fica no
// histórico de comandos e no arquivo .fim.txt. Função pura (sem Autodesk), testada offline em test-lote1-ensaio.ps1.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace PAGold.Chapas
{
    public static class ResumoChapas
    {
        public const int LinhasNaJanela=40;
        public sealed class Chapa{public string Id="",Item="",Tipo="",Estado="sem resultado",Motivo="";}
        static string S(JsonElement o,string k)=>o.ValueKind==JsonValueKind.Object&&o.TryGetProperty(k,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()??"":"";
        /// <summary>Chapas do plano, na ordem do plano: {"chapas":[...]} ou uma chapa solta com "tipo" (como Gerador.Lista).</summary>
        public static List<Chapa> Itens(string planoJson)
        {
            using var jd=JsonDocument.Parse(planoJson);var r=jd.RootElement;
            var lista=r.ValueKind==JsonValueKind.Object&&r.TryGetProperty("chapas",out var cs)&&cs.ValueKind==JsonValueKind.Array?cs.EnumerateArray().ToList()
                :r.ValueKind==JsonValueKind.Object&&r.TryGetProperty("tipo",out _)?new List<JsonElement>{r}:new List<JsonElement>();
            return lista.Select((c,i)=>new Chapa{Id=S(c,"id"),Item=S(c,"item").Trim(),Tipo=S(c,"tipo")}).ToList();
        }
        /// <summary>Nome para o usuário: o ITEM do plano; sem ITEM, o tipo e o elemento do Revit (número do "Selecionar por ID").</summary>
        public static string Nome(Chapa c)
        {
            if(c.Item.Length>0)return c.Item;
            string id=c.Id;string el=id.Length>=8&&long.TryParse(id.Substring(id.Length-8),System.Globalization.NumberStyles.HexNumber,System.Globalization.CultureInfo.InvariantCulture,out long n)?n.ToString(System.Globalization.CultureInfo.InvariantCulture):id;
            return "sem ITEM (Revit "+el+")";
        }
        static string Depois(string linha,string marca)
        {
            int i=linha.IndexOf(marca,StringComparison.OrdinalIgnoreCase);if(i<0)return linha;
            return linha.Substring(i+marca.Length).Trim(' ',':','-','|');
        }
        static string Curto(string s)=>s.Length>160?s.Substring(0,160)+"…":s;
        /// <summary>Classifica as linhas do resultado (GeraArquivo + recusas + linhas finais dos cones/formas gerais) por chapa.</summary>
        public static List<Chapa> Classificar(List<Chapa> chapas,IEnumerable<string> linhas)
        {
            var porId=chapas.Where(c=>c.Id.Length>0).GroupBy(c=>c.Id).ToDictionary(g=>g.Key,g=>g.First());
            var ids=porId.Keys.OrderByDescending(k=>k.Length).ToList();
            Chapa atual=null;
            int Grau(string e)=>e=="erro"?3:e=="aviso"?2:e=="criada"?1:0;
            void Marca(Chapa c,string estado,string motivo){if(Grau(estado)>Grau(c.Estado)){c.Estado=estado;c.Motivo=motivo;}else if(Grau(estado)==Grau(c.Estado)&&c.Motivo.Length==0)c.Motivo=motivo;}
            foreach(string bruta in linhas??Enumerable.Empty<string>())
            {
                string l=(bruta??"").Trim();if(l.Length==0)continue;
                string id=ids.FirstOrDefault(k=>l.IndexOf(k,StringComparison.Ordinal)>=0);
                if(id!=null)atual=porId[id];else if(atual==null)continue;
                if(l.Contains("-> refaz")||l.Contains("(etapa encadeada)"))continue;   // passos internos: não decidem o resultado
                if(l.IndexOf("não foi criada",StringComparison.OrdinalIgnoreCase)>=0||l.IndexOf("NÃO criada",StringComparison.Ordinal)>=0)Marca(atual,"erro","a chapa não foi criada");
                else if(l.IndexOf("ERRO",StringComparison.Ordinal)>=0)Marca(atual,"erro",Curto(Depois(l,"ERRO")));
                else if(l.IndexOf("PENDENTE",StringComparison.Ordinal)>=0){string m=Depois(l,"PENDENTE");int k=m.IndexOf(';');Marca(atual,"aviso",Curto((k>0?m.Substring(0,k):m)+"; não usar para fabricação"));}
                else if(l.IndexOf("AVISO",StringComparison.Ordinal)>=0||l.IndexOf("não aplicados",StringComparison.OrdinalIgnoreCase)>=0)Marca(atual,"aviso",Curto(Depois(l,"AVISO")));
                else Marca(atual,"criada","");
            }
            return chapas;
        }
        public static string Montar(string planoJson,IEnumerable<string> linhas,string arquivoDetalhe)
        {
            var c=Classificar(Itens(planoJson),linhas);
            int criadas=c.Count(x=>x.Estado=="criada"),aviso=c.Count(x=>x.Estado=="aviso"),erro=c.Count(x=>x.Estado=="erro"),sem=c.Count(x=>x.Estado=="sem resultado");
            var t=new List<string>{c.Count+" chapa(s) no plano: "+criadas+" criada(s), "+aviso+" com aviso, "+erro+" com erro"+(sem>0?", "+sem+" sem resultado registrado":"")+".",""};
            foreach(var x in c.Take(LinhasNaJanela))
                t.Add(Nome(x)+" ("+(x.Tipo.Length>0?x.Tipo:"?")+"): "+(x.Estado=="criada"?"criada":x.Estado=="erro"?"ERRO - "+x.Motivo:x.Estado=="aviso"?"AVISO - "+x.Motivo:"sem resultado registrado (confira no modelo)"));
            if(c.Count>LinhasNaJanela)t.Add("… e mais "+(c.Count-LinhasNaJanela)+" chapa(s).");
            t.Add("");t.Add("Detalhe técnico (medidas, iterações, identificadores): histórico de comandos (F2)"+(string.IsNullOrEmpty(arquivoDetalhe)?".":" e "+arquivoDetalhe+"."));
            if(erro>0||aviso>0)t.Add("Confira as chapas com erro ou aviso no modelo antes de detalhar.");
            return string.Join("\n",t);
        }
    }
}
