// 28/10/2026 (ensaio de interface, item 18): a Escada marinheiro criava as peças (aros, verticais, pescoço, plataforma, fixações)
// soldadas na oficina (kInShop) às peças do joint nativo, mas NENHUMA peça principal de montagem: 258 peças sem principal, e o
// "2 Gerar pranchas" e o "Completar ITEM" recusavam o modelo. Como o guarda-corpo (tubo = peça principal), cada conjunto soldado
// de cada lance ganha UMA principal: um montante do joint, quando o conjunto o contém; senão a peça mais longa. Conjunto que já
// tem principal fica como está. Regra pura (grafo das soldas), testada em test-lote1-ensaio.ps1.
using System;
using System.Collections.Generic;
using System.Linq;

namespace PAGold.Marinheiro
{
    public static class PrincipalMontagem
    {
        /// <summary>Handles a marcar como peça principal: um por conjunto soldado (componente das soldas) sem principal.</summary>
        /// <param name="pecas">todas as peças do lance (as do plugin e os montantes do joint)</param>
        /// <param name="soldas">pares de peças soldadas na oficina</param>
        /// <param name="preferidas">montantes do joint, em ordem de preferência</param>
        /// <param name="peso">comprimento (vigas) para escolher a principal quando não há montante; maior = melhor</param>
        /// <param name="jaPrincipais">peças que já são principal (conjunto já resolvido)</param>
        public static List<string> Escolher(IEnumerable<string> pecas,IEnumerable<(string A,string B)> soldas,IList<string> preferidas,Func<string,double> peso,ISet<string> jaPrincipais)
        {
            var nos=new List<string>();var pai=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(string p in pecas??Enumerable.Empty<string>())if(!string.IsNullOrEmpty(p)&&!pai.ContainsKey(p)){pai[p]=p;nos.Add(p);}
            string Raiz(string x){while(!string.Equals(pai[x],x,StringComparison.OrdinalIgnoreCase)){pai[x]=pai[pai[x]];x=pai[x];}return x;}
            foreach(var (a,b) in soldas??Enumerable.Empty<(string,string)>())
            {
                if(a==null||b==null||!pai.ContainsKey(a)||!pai.ContainsKey(b))continue;
                string ra=Raiz(a),rb=Raiz(b);if(!string.Equals(ra,rb,StringComparison.OrdinalIgnoreCase))pai[ra]=rb;
            }
            var pref=(preferidas??new List<string>()).Where(pai.ContainsKey).ToList();
            var ja=jaPrincipais??new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var r=new List<string>();
            foreach(var g in nos.GroupBy(Raiz,StringComparer.OrdinalIgnoreCase))
            {
                var membros=g.ToList();
                if(membros.Any(ja.Contains))continue;
                string escolhida=pref.FirstOrDefault(p=>membros.Contains(p,StringComparer.OrdinalIgnoreCase))
                    ??membros.OrderByDescending(m=>peso==null?0:peso(m)).ThenBy(m=>m,StringComparer.OrdinalIgnoreCase).First();
                r.Add(escolhida);
            }
            return r;
        }
    }
}
