using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

// 26/10/2026 (AS RM 1.1.1) - "Plano do Revit" (RMV1PLANO / botão Guarda-corpo > Plano do Revit).
// Antes: todo corrimão de escada vindo do Revit (etiqueta "RMV1CE:<UniqueId>") que não estava no plano era APAGADO sem
// perguntar. Um plano de OUTRO projeto do Revit, ou de um projeto sem escadas (só painéis), apagava os corrimãos deste
// modelo; o bloqueio do plano totalmente vazio (RVT 26/10) não cobria esse caso.
// Agora, antes de qualquer alteração: identidade do projeto do Revit (origem do plano x registro do modelo), escopo
// (só corrimãos do mesmo projeto ou de origem desconhecida podem ser apagados; os de outro projeto nunca) e
// consentimento explícito (padrão = não apagar). Regras puras, sem Autodesk/Windows, testadas offline.
namespace RMV1
{
    /// <summary>Origem declarada no plano pelo RVT RM 1.1 (26/10/2026+). Planos antigos não têm: null.</summary>
    public sealed class PlanoRevitOrigem
    {
        public string Documento {get;set;}="";      // ProjectInformation.UniqueId do projeto do Revit (mesma identidade do fluxo de detalhamento)
        public string Titulo {get;set;}="";
        public string Arquivo {get;set;}="";
        public string EscopoEscadas {get;set;}="";  // "documento" = todas as escadas com corrimão gerado do projeto
        public string EscopoPaineis {get;set;}="";  // "documento" ou "selecao"
    }
    /// <summary>Registro ao lado do DWG (&lt;modelo&gt;.rmv1.plano-revit.json): de qual projeto do Revit veio cada corrimão.</summary>
    public sealed class PlanoRevitRegistro
    {
        public string Contract {get;set;}="rmv1.plano-revit.registro";
        public int Version {get;set;}=1;
        public string Documento {get;set;}="";
        public string Titulo {get;set;}="";
        public string Arquivo {get;set;}="";
        public DateTime AtualizadoUtc {get;set;}
        public Dictionary<string,string> Corrimaos {get;set;}=new(StringComparer.Ordinal);   // etiqueta -> documento ("" = desconhecido)
    }
    public enum PlanoRevitRisco{Nenhum,Sincronizar,Suspeito,OutroProjeto}
    public enum PlanoRevitResposta{NaoPerguntado,Sim,Nao,Cancelar,SemInterface}
    public sealed class PlanoRevitAvaliacao
    {
        public PlanoRevitRisco Risco;
        public bool TemEscadas;
        public int EscadasNoPlano,CorrimaosRevitNoModelo,EmComum;
        public List<string> Orfas=new();          // podem ser apagadas SE o usuário confirmar
        public List<string> OutroProjeto=new();   // corrimãos de outro projeto do Revit: nunca apagados por este plano
        public PlanoRevitOrigem Origem;
        public PlanoRevitRegistro Registro;
        public string Motivo="";
    }
    public sealed class PlanoRevitDecisao
    {
        public bool Cancelado;
        public List<string> Apagar=new();
        public string Relatorio="";
        public PlanoRevitAvaliacao Avaliacao;
        public PlanoRevitResposta Resposta;
    }
    public static class PlanoRevitPolicy
    {
        public const string Prefixo="RMV1CE:";
        /// <summary>Mesma regra da rotina preservada: "RMV1CE:" + UniqueId do Revit (&gt; 40 caracteres). "RMV1CE:&lt;handle&gt;"
        /// (corrimão feito direto no AS) não é do Revit e nunca entra na comparação.</summary>
        public static bool TagRevit(string tag)=>tag!=null&&tag.StartsWith(Prefixo,StringComparison.Ordinal)&&tag.Length>40;
        static string S(JsonElement o,string k)=>o.ValueKind==JsonValueKind.Object&&o.TryGetProperty(k,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()??"":"";
        public static PlanoRevitOrigem Origem(JsonElement root)
        {
            if(root.ValueKind!=JsonValueKind.Object||!root.TryGetProperty("origem",out var o)||o.ValueKind!=JsonValueKind.Object)return null;
            var r=new PlanoRevitOrigem{Documento=S(o,"documento").Trim(),Titulo=S(o,"titulo"),Arquivo=S(o,"arquivo"),EscopoEscadas=S(o,"escadas"),EscopoPaineis=S(o,"paineis")};
            return r.Documento.Length==0?null:r;
        }
        /// <summary>Etiquetas das escadas do plano. Escada sem "id" texto torna o plano inválido ANTES de qualquer alteração
        /// (a rotina preservada também falhava nesse ponto, antes de apagar).</summary>
        public static List<string> TagsDoPlano(JsonElement root)
        {
            var tags=new List<string>();
            if(root.ValueKind!=JsonValueKind.Object||!root.TryGetProperty("escadas",out var escadas)||escadas.ValueKind!=JsonValueKind.Array)return tags;
            int n=0;
            foreach(var e in escadas.EnumerateArray()){
                n++;string id=S(e,"id");
                if(id.Length==0)throw new FormatException("Plano do Revit inválido: a escada "+n+" não tem \"id\". Exporte o plano de novo pelo RVT RM. Nada foi alterado.");
                tags.Add(Prefixo+id);
            }
            return tags;
        }
        public static PlanoRevitAvaliacao Avaliar(JsonElement root,IEnumerable<string> tagsNoModelo,PlanoRevitRegistro registro)
        {
            var a=new PlanoRevitAvaliacao{Origem=Origem(root),Registro=registro};
            a.TemEscadas=root.ValueKind==JsonValueKind.Object&&root.TryGetProperty("escadas",out var esc)&&esc.ValueKind==JsonValueKind.Array;
            var noPlano=new HashSet<string>(TagsDoPlano(root),StringComparer.Ordinal);a.EscadasNoPlano=noPlano.Count;
            var modelo=new SortedSet<string>((tagsNoModelo??Enumerable.Empty<string>()).Where(TagRevit),StringComparer.Ordinal);a.CorrimaosRevitNoModelo=modelo.Count;
            a.EmComum=modelo.Count(noPlano.Contains);
            string docPlano=a.Origem?.Documento??"",docModelo=(registro?.Documento??"").Trim();
            var ausentes=modelo.Where(t=>!noPlano.Contains(t)).ToList();
            if(docPlano.Length>0&&docModelo.Length>0&&!string.Equals(docPlano,docModelo,StringComparison.OrdinalIgnoreCase)){
                a.Risco=PlanoRevitRisco.OutroProjeto;a.OutroProjeto.AddRange(ausentes);
                a.Motivo="o plano veio do projeto do Revit \""+Nome(a.Origem.Titulo,a.Origem.Arquivo)+"\", mas os corrimãos deste modelo vieram de \""+Nome(registro.Titulo,registro.Arquivo)+"\"";
                return a;
            }
            if(!a.TemEscadas)return a;   // sem a lista "escadas" a rotina preservada nunca apagou nada
            foreach(var t in ausentes){
                string doc=registro!=null&&registro.Corrimaos!=null&&registro.Corrimaos.TryGetValue(t,out var d)?(d??"").Trim():"";
                if(docPlano.Length>0&&doc.Length>0&&!string.Equals(doc,docPlano,StringComparison.OrdinalIgnoreCase))a.OutroProjeto.Add(t);else a.Orfas.Add(t);
            }
            if(a.Orfas.Count==0)return a;
            if(a.EscadasNoPlano==0){a.Risco=PlanoRevitRisco.Suspeito;a.Motivo="o plano não tem nenhuma escada com corrimão, mas este modelo tem "+modelo.Count+" corrimão(s) vindos do Revit";}
            else if(a.EmComum==0){a.Risco=PlanoRevitRisco.Suspeito;a.Motivo="nenhum dos "+modelo.Count+" corrimão(s) de escada deste modelo está no plano (o plano tem "+a.EscadasNoPlano+" escada(s))";}
            else a.Risco=PlanoRevitRisco.Sincronizar;
            return a;
        }
        static string Nome(string titulo,string arquivo)=>!string.IsNullOrWhiteSpace(titulo)?titulo:!string.IsNullOrWhiteSpace(arquivo)?arquivo:"(sem nome)";
        public static bool PrecisaPerguntar(PlanoRevitAvaliacao a)=>a.Risco!=PlanoRevitRisco.Nenhum;
        /// <summary>Elemento do Revit (número decimal do "Selecionar por ID") a partir do UniqueId da etiqueta.</summary>
        public static string IdRevit(string tag)
        {
            if(tag==null||tag.Length<8)return "?";string hex=tag.Substring(tag.Length-8);
            return long.TryParse(hex,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out long id)?id.ToString(CultureInfo.InvariantCulture):"?";
        }
        static string Lista(IEnumerable<string> tags){var l=tags.ToList();return string.Join(", ",l.Take(8).Select(IdRevit))+(l.Count>8?" (+"+(l.Count-8)+")":"");}
        /// <summary>Texto da pergunta, quantidade de botões (2 = Sim/Não; 3 = Sim/Não/Cancelar) e botão padrão (1..3).
        /// O padrão nunca é apagar.</summary>
        public static (string Texto,int Botoes,int Padrao) Pergunta(PlanoRevitAvaliacao a)
        {
            if(a.Risco==PlanoRevitRisco.OutroProjeto)
                return ("ESTE PLANO É DE OUTRO PROJETO DO REVIT: "+a.Motivo+".\nNada foi alterado até agora."
                    +"\n\nSim = importar mesmo assim, SEM apagar nenhum corrimão existente ("+a.OutroProjeto.Count+" de outro projeto ficam como estão)."
                    +"\nNão = cancelar (recomendado: exporte o plano do projeto certo no RVT RM).",2,2);
            string cabecalho=a.Risco==PlanoRevitRisco.Suspeito
                ?"ATENÇÃO: este plano parece ser de outro projeto ou estar incompleto: "+a.Motivo+".\n"
                :"O plano do Revit não tem "+a.Orfas.Count+" corrimão(s) de escada que existem neste modelo (escada apagada ou refeita no Revit).\n";
            return (cabecalho+"Elementos do Revit (Selecionar por ID): "+Lista(a.Orfas)+"."
                +(a.Origem==null?"\nO plano não informa de qual projeto do Revit veio (exportado por versão antiga).":"")
                +"\n\nSim = apagar esses "+a.Orfas.Count+" corrimão(s) no AS (evita corrimão duplicado quando a escada foi refeita)."
                +"\nNão = manter todos e importar o restante do plano."
                +"\nCancelar = não importar nada."
                +"\n\nSe apagar por engano, use Desfazer (U) logo em seguida.",3,a.Risco==PlanoRevitRisco.Suspeito?3:2);
        }
        public static PlanoRevitDecisao Decidir(PlanoRevitAvaliacao a,PlanoRevitResposta resposta)
        {
            var d=new PlanoRevitDecisao{Avaliacao=a,Resposta=resposta};
            string mantidosOutro=a.OutroProjeto.Count>0?"  mantidos "+a.OutroProjeto.Count+" corrimão(s) de escada de outro projeto do Revit (nunca apagados por este plano): "+Lista(a.OutroProjeto)+"\n":"";
            switch(a.Risco){
                case PlanoRevitRisco.Nenhum:d.Relatorio=mantidosOutro;return d;
                case PlanoRevitRisco.OutroProjeto:
                    if(resposta==PlanoRevitResposta.Sim){d.Relatorio="  plano de outro projeto do Revit importado a seu pedido, sem apagar corrimãos existentes\n"+mantidosOutro;return d;}
                    d.Cancelado=true;d.Relatorio="Plano do Revit NÃO importado: "+a.Motivo+". Nada foi alterado. Exporte o plano do projeto certo no RVT RM e importe de novo.";return d;
            }
            switch(resposta){
                case PlanoRevitResposta.Sim:d.Apagar.AddRange(a.Orfas);d.Relatorio=mantidosOutro;return d;
                case PlanoRevitResposta.Cancelar:d.Cancelado=true;d.Relatorio="Plano do Revit NÃO importado (cancelado por você). Nada foi alterado.";return d;
                case PlanoRevitResposta.SemInterface:
                    if(a.Risco==PlanoRevitRisco.Suspeito){d.Cancelado=true;d.Relatorio="Plano do Revit NÃO importado: "+a.Motivo+". Sem confirmação possível, nada foi alterado.";return d;}
                    break;
            }
            d.Relatorio="  MANTIDOS "+a.Orfas.Count+" corrimão(s) de escada que não estão no plano (elementos do Revit "+Lista(a.Orfas)+"). Se alguma escada foi refeita no Revit, o corrimão antigo e o novo podem ficar sobrepostos: confira e apague o antigo, ou importe de novo e responda Sim.\n"+mantidosOutro;
            return d;
        }
        /// <summary>Registro atualizado depois da importação: origem do plano (quando informada) e projeto de cada corrimão.</summary>
        public static PlanoRevitRegistro Registrar(PlanoRevitRegistro anterior,JsonElement root,IEnumerable<string> apagados,DateTime agoraUtc)
        {
            var r=new PlanoRevitRegistro{Documento=anterior?.Documento??"",Titulo=anterior?.Titulo??"",Arquivo=anterior?.Arquivo??"",AtualizadoUtc=agoraUtc,
                Corrimaos=new Dictionary<string,string>(anterior?.Corrimaos??new Dictionary<string,string>(),StringComparer.Ordinal)};
            var o=Origem(root);
            if(o!=null){r.Documento=o.Documento;r.Titulo=o.Titulo;r.Arquivo=o.Arquivo;}
            else if(r.Titulo.Length==0)r.Titulo=S(root,"projeto");
            foreach(var t in apagados??Enumerable.Empty<string>())r.Corrimaos.Remove(t);
            foreach(var t in TagsDoPlano(root))r.Corrimaos[t]=o!=null?o.Documento:(r.Corrimaos.TryGetValue(t,out var d)?d??"":"");
            return r;
        }
    }
}