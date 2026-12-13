// 28/10/2026 (ensaio de interface, item 5): Plano do Revit, Painel na viga, Corrimão escada e Escada marinheiro só escreviam o
// resultado na linha de comando ("3/3 painéis… substituídos 50 objetos"): quem usa não via se deu certo. O resumo em janela sai
// desta função pura (sem Autodesk/Windows; testada offline em test-lote1-ensaio.ps1): primeira linha do resultado, quantos
// erros e avisos, os primeiros de cada, e onde está o texto completo (histórico de comandos).
using System;
using System.Collections.Generic;
using System.Linq;

namespace RMV1
{
    public static class ResumoResultado
    {
        public const int ErrosNaJanela=8,AvisosNaJanela=5;
        public const string Historico="Texto completo no histórico de comandos (tecla F2).";
        public static bool Erro(string linha)=>linha.IndexOf("ERRO",StringComparison.OrdinalIgnoreCase)>=0||linha.IndexOf("REPROVADO",StringComparison.OrdinalIgnoreCase)>=0||linha.IndexOf("não importado",StringComparison.OrdinalIgnoreCase)>=0;
        public static bool Aviso(string linha)=>!Erro(linha)&&(linha.IndexOf("AVISO",StringComparison.OrdinalIgnoreCase)>=0||linha.IndexOf("PENDENTE",StringComparison.OrdinalIgnoreCase)>=0||linha.IndexOf("ATENÇÃO",StringComparison.OrdinalIgnoreCase)>=0||linha.IndexOf("MANTIDOS",StringComparison.Ordinal)>=0);
        /// <summary>(texto da janela, erros, avisos). titulo = nome do comando para o usuário ("Plano do Revit").</summary>
        public static (string Texto,int Erros,int Avisos) Montar(string titulo,string resultado)
        {
            var linhas=(resultado??"").Replace("\r\n","\n").Split('\n').Select(l=>l.Trim()).Where(l=>l.Length>0).ToList();
            var erros=linhas.Where(Erro).ToList();var avisos=linhas.Where(Aviso).ToList();
            var t=new List<string>{titulo};
            string cabeca=linhas.FirstOrDefault(l=>!Erro(l)&&!Aviso(l));
            if(linhas.Count==0)t.Add("O comando terminou sem mensagem.");
            else if(cabeca!=null)t.Add(cabeca);
            t.Add(erros.Count==0&&avisos.Count==0?"Concluído sem erros nem avisos.":"Resultado: "+erros.Count+" erro(s), "+avisos.Count+" aviso(s).");
            void Lista(string nome,List<string> itens,int max)
            {
                if(itens.Count==0)return;t.Add("");t.Add(nome+(itens.Count>max?" (primeiros "+max+" de "+itens.Count+")":"")+":");
                t.AddRange(itens.Take(max).Select(l=>"  - "+(l.Length>220?l.Substring(0,220)+"…":l)));
            }
            Lista("Erros",erros,ErrosNaJanela);Lista("Avisos",avisos,AvisosNaJanela);
            t.Add("");t.Add(Historico);
            return (string.Join("\n",t),erros.Count,avisos.Count);
        }
    }
}
