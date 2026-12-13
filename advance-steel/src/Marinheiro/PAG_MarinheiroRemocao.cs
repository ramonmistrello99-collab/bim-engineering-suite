// 28/10/2026 (ensaio de interface, item 8): "Escada marinheiro" APAGAVA todas as escadas do modelo sem perguntar quando o plano não
// tinha a chave "marinheiros" (plano só de guarda-corpo ou de chapas) ou era de outro projeto do Revit. Agora, igual ao Plano do
// Revit do guarda-corpo (RMV1.PlanoRevitPolicy): plano sem a chave = não mexe nas existentes; plano de outro projeto = recusa
// inteira; escada que sumiu do plano = pergunta (padrão Não). Lances a mais de uma escada que continua no plano (descanso com
// menos lances) seguem a escada, sem perguntar. Regras puras (sem Autodesk/Windows), testadas em test-lote1-ensaio.ps1.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace PAGold.Marinheiro
{
    public sealed class RemocaoAvaliacao
    {
        public bool Recusar;public string Motivo="";
        public List<string> Lances=new();     // ids "escada#k" de escadas que continuam no plano: removidos sem perguntar
        public List<string> Sumidas=new();    // escadas (todos os lances) que não estão mais no plano: só com Sim
    }
    public static class Remocao
    {
        static string S(JsonElement o,string k)=>o.ValueKind==JsonValueKind.Object&&o.TryGetProperty(k,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()??"":"";
        public static bool TemChave(JsonElement raiz)=>raiz.ValueKind==JsonValueKind.Object&&raiz.TryGetProperty("marinheiros",out var a)&&a.ValueKind==JsonValueKind.Array;
        /// <summary>ProjectInformation.UniqueId do projeto do Revit (origem.documento, gravado pelo RVT RM desde 26/10/2026); "" = não informado.</summary>
        public static string Documento(JsonElement raiz)=>raiz.ValueKind==JsonValueKind.Object&&raiz.TryGetProperty("origem",out var o)?S(o,"documento").Trim():"";
        public static string Titulo(JsonElement raiz)=>raiz.ValueKind==JsonValueKind.Object&&raiz.TryGetProperty("origem",out var o)?(S(o,"titulo").Length>0?S(o,"titulo"):S(o,"arquivo")):"";
        public const string SemChave="O plano não tem a lista \"marinheiros\" (plano só de guarda-corpo ou de chapas?): nenhuma escada marinheiro foi criada, alterada ou removida.";
        /// <param name="docPlano">origem.documento do plano ("" = plano antigo, sem origem)</param>
        /// <param name="docModelo">projeto do Revit registrado ao lado do DWG na última importação ("" = sem registro)</param>
        /// <param name="existentes">ids das escadas do modelo (etiqueta PAGEM:, com "#k" nos lances)</param>
        /// <param name="idsPlano">ids das escadas do plano (sem "#k")</param>
        /// <param name="idsGerados">ids que o plano gera agora (lances incluídos)</param>
        /// <param name="ignorar">escadas do plano com erro de norma: ficam como estão no modelo</param>
        public static RemocaoAvaliacao Avaliar(string docPlano,string docModelo,string tituloModelo,IEnumerable<string> existentes,IEnumerable<string> idsPlano,IEnumerable<string> idsGerados,ICollection<string> ignorar)
        {
            var a=new RemocaoAvaliacao();
            docPlano=(docPlano??"").Trim();docModelo=(docModelo??"").Trim();
            if(docPlano.Length>0&&docModelo.Length>0&&!string.Equals(docPlano,docModelo,StringComparison.OrdinalIgnoreCase))
            {
                a.Recusar=true;
                a.Motivo="Plano de OUTRO projeto do Revit: as escadas marinheiro deste modelo vieram de \""+(string.IsNullOrWhiteSpace(tituloModelo)?docModelo:tituloModelo)+"\". Nenhuma escada foi criada, alterada ou removida. Exporte o plano do projeto certo no RVT RM.";
                return a;
            }
            var plano=new HashSet<string>(idsPlano??Enumerable.Empty<string>(),StringComparer.Ordinal);
            var gerados=new HashSet<string>(idsGerados??Enumerable.Empty<string>(),StringComparer.Ordinal);
            var ign=new HashSet<string>(ignorar??new List<string>(),StringComparer.Ordinal);
            foreach(string id in (existentes??Enumerable.Empty<string>()).OrderBy(x=>x,StringComparer.Ordinal))
            {
                string b=id.Split('#')[0];
                if(gerados.Contains(id)||ign.Contains(b))continue;
                if(plano.Contains(b))a.Lances.Add(id);else a.Sumidas.Add(id);
            }
            return a;
        }
        public static int Escadas(IEnumerable<string> ids)=>ids.Select(i=>i.Split('#')[0]).Distinct(StringComparer.Ordinal).Count();
        public static string Pergunta(RemocaoAvaliacao a)
        {
            var bases=a.Sumidas.Select(i=>i.Split('#')[0]).Distinct(StringComparer.Ordinal).ToList();
            return "O plano não tem "+bases.Count+" escada(s) marinheiro que existem neste modelo (apagadas no Revit, ou plano de outro projeto/incompleto):\n"
                +string.Join("\n",bases.Take(8).Select(b=>"  - "+b))+(bases.Count>8?"\n  (+"+(bases.Count-8)+")":"")
                +"\n\nSim = remover essas escadas do AS.\nNão = manter (padrão) e só criar/atualizar as escadas do plano.";
        }
        public static string Mantidas(RemocaoAvaliacao a)=>"MANTIDAS "+Escadas(a.Sumidas)+" escada(s) marinheiro que não estão no plano (você respondeu Não, ou não houve como perguntar). Se foram apagadas no Revit, importe de novo e responda Sim.";
    }
}
