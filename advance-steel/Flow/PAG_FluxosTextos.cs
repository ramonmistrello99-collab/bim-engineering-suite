using System;
using System.Collections.Generic;
using System.Linq;

namespace RMV1.Fluxos
{
    /// <summary>Textos que o usuário lê quando a numeração do modelo trava o fluxo (pedido do usuário, 29/10/2026: "mensagens que não
    /// dizem o que fazer"). Puros (sem Autodesk), testados por test-textos-numeracao.ps1. Antes: "Numeração nativa desatualizada;
    /// reconciliar no AS" (sem dizer onde clicar) e "Preservação de marcas: 3B13: 1223 -> 1202; ..." (lista crua, sem dizer o que fazer).</summary>
    public static class FlowTextos
    {
        /// <summary>Onde o usuário numera no Advance Steel (o comando nativo _AstM5equalpartsDetect, "Numeração").</summary>
        public const string ONDE_NUMERAR = "aba Início > painel Documentos > botão Numeração";

        /// <summary>A numeração do AS está desatualizada. antesDe = o que o usuário queria fazer ("gerar as pranchas", "emitir as pranchas").</summary>
        public static string NumeracaoDesatualizada(string antesDe) =>
            "Numeração nativa desatualizada: o modelo mudou desde a última numeração do Advance Steel.\n"
            + "Antes de " + (string.IsNullOrWhiteSpace(antesDe) ? "continuar" : antesDe.Trim()) + ", renumere no AS: " + ONDE_NUMERAR
            + "; espere a linha de comando voltar a \"Comando:\" e salve (Ctrl+S). O plugin não renumera sozinho para não trocar marcas e ITEM que já existem.";

        /// <summary>Linha única do log do job quando a numeração está desatualizada (o desenhista só mostra a 1ª linha que casa com
        /// "NUMERAÇÃO DESATUALIZADA": por isso fica numa linha só e com o prefixo de sempre).</summary>
        public const string NUMERACAO_DESATUALIZADA_LOG =
            "NUMERAÇÃO DESATUALIZADA: no Advance Steel use " + ONDE_NUMERAR + ", salve (Ctrl+S) e rode de novo (nada feito)";

        /// <summary>As marcas (ITEM / conjunto) de peças mudaram. mudancas = "peça: antes -> depois" ou "peça: peça removida". durante = uma numeração
        /// que ainda NÃO foi gravada (true: "Nada foi gravado") ou uma conferência depois da execução (false). A 1ª linha já diz o que houve e
        /// o que fazer (alguns lugares só mostram a 1ª linha); a lista fica nas linhas seguintes, no máximo 12 peças.</summary>
        public static string PreservacaoDeMarcas(IReadOnlyList<string> mudancas, bool numeracaoNaoGravada)
        {
            mudancas ??= Array.Empty<string>();
            var removidas = mudancas.Where(m => m.EndsWith("peça removida", StringComparison.Ordinal)).ToList();
            var trocadas = mudancas.Where(m => !m.EndsWith("peça removida", StringComparison.Ordinal)).ToList();
            var partes = new List<string>();
            if (trocadas.Count > 0)
                partes.Add((numeracaoNaoGravada ? "a numeração mudaria " : "mudaram ") + trocadas.Count + " marca(s) que já existem (ex.: "
                    + string.Join("; ", trocadas.Take(3)) + (trocadas.Count > 3 ? "; ..." : "") + ")");
            if (removidas.Count > 0) partes.Add(removidas.Count + " peça(s) sumiram do modelo");
            string que = string.Join(" e ", partes);
            string como = numeracaoNaoGravada
                ? "Nada foi gravado: o plugin não troca marcas que já existem. Para seguir: no AS confira as peças listadas; se são iguais, dê o mesmo ITEM a elas; "
                  + "ou, se a nova numeração está certa, renumere pelo AS (" + ONDE_NUMERAR + ") e salve; depois rode de novo."
                : "Confira no AS as peças listadas e devolva a marca anterior antes de continuar; nada foi entregue.";
            string l1 = "Preservação de marcas: " + que + ". " + como;
            if (mudancas.Count == 0) return l1;
            var lista = mudancas.Take(12).ToList();
            return l1 + "\nLista (peça: marca antes -> depois): " + string.Join("; ", lista) + (mudancas.Count > 12 ? "; e mais " + (mudancas.Count - 12) : "") + ".";
        }
    }
}
