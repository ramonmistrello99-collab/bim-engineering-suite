using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PAGold.RevitTools
{
    /// <summary>Textos e decisões dos comandos que o usuário lê, SEM a API do Revit (testados offline por
    /// Testes\Plugins\RVT_RM\test-lote2-ensaio.ps1). Lote 2 do ensaio de interface (28/10/2026, noite): exceção sem tratamento,
    /// mensagem dobrada, pasta do plano, títulos, "nada mudou" nos furos em série, marinheiros sem escada, chapas em superfície,
    /// exportação de painéis selecionados, painel Detalhamento oculto e avisos do Revit no relatório.</summary>
    public static class Mensagens
    {
        /// <summary>Nome do plugin. É também o &lt;Name&gt; do manifesto PAG_RevitTools.addin (Instalar_Plugin_Revit.ps1): o Revit põe esse
        /// nome na frente do título de toda TaskDialog do plugin ("&lt;Name&gt; - &lt;título&gt;"). Por isso o título da TaskDialog é só o
        /// comando (Titulo) e a janela Windows, que o Revit não toca, leva o nome inteiro (TituloJanela).</summary>
        public const string PLUGIN = "RVT RM 1.1";

        /// <summary>Título de TaskDialog: só o comando; na tela sai "RVT RM 1.1 - &lt;comando&gt;".</summary>
        public static string Titulo(string comando) => string.IsNullOrWhiteSpace(comando) ? PLUGIN : comando.Trim();

        /// <summary>Título de janela Windows (WinForms/diálogo de arquivo), que não recebe o prefixo do Revit.</summary>
        public static string TituloJanela(string comando) => string.IsNullOrWhiteSpace(comando) ? PLUGIN : PLUGIN + " - " + comando.Trim();

        // ---------------- item 1: exceção sem tratamento ----------------
        /// <summary>Instrução principal quando um comando para no meio por um erro inesperado. O comando devolve Cancelled e o Revit
        /// desfaz o que ele tinha alterado.</summary>
        public static string FalhaComando(string comando) =>
            "\"" + Titulo(comando) + "\" não terminou. O Revit desfez o que este comando tinha alterado: o projeto ficou como estava.";

        /// <summary>Texto da falha: o que fazer primeiro, o motivo técnico por último.</summary>
        public static string FalhaComandoDetalhe(string comoSeguir, string erro) =>
            (string.IsNullOrWhiteSpace(comoSeguir) ? "Confira o projeto e clique de novo." : comoSeguir.Trim())
            + "\n\nSe repetir, envie esta mensagem ao suporte.\nMotivo: " + (string.IsNullOrWhiteSpace(erro) ? "(sem descrição)" : erro.Trim());

        /// <summary>A escolha na tela (clicar na peça) não foi possível: ex.: o Revit não estava em primeiro plano.</summary>
        public static string FalhaEscolha(string oQue, string comoSeguir, string erro) =>
            "Não consegui pedir que você clique " + oQue + " na tela. Nada foi alterado.\n" + comoSeguir.Trim()
            + "\n\nMotivo: " + (string.IsNullOrWhiteSpace(erro) ? "(sem descrição)" : erro.Trim());

        public const string SEM_NIVEL = "O projeto não tem nenhum nível. Crie um nível (vista de elevação ou corte > Nível) e clique de novo. Nada foi alterado.";

        // ---------------- item 5: furos em série sem mudança ----------------
        public const string FUROS_SERIE_SEM_MUDANCA = "Nada mudou: a série já estava assim. Nada foi gravado na chapa.";

        // ---------------- item 6: atualizar marinheiros ----------------
        public const string SEM_MARINHEIRO = "Nenhuma escada marinheiro neste projeto. Use 'Escada marinheiro' para carregar a família e coloque a instância.";

        /// <summary>Resumo do "Atualizar marinheiros": n = escadas tratadas (selecionadas, ou todas do projeto).</summary>
        public static string ResumoMarinheiros(int n, bool selecionadas, int erros) =>
            n == 0 ? SEM_MARINHEIRO
            : n + " escada(s) marinheiro atualizada(s)" + (selecionadas ? " (selecionadas)" : " (todas do projeto)")
              + (erros > 0 ? "; " + erros + " com ERRO (veja abaixo)." : ".");

        // ---------------- 29/10/2026 (pedido do usuário): Fixar na viga ----------------
        /// <summary>Uma viga mais longe que isto (em planta, da escada até a caixa da viga) não serve para parafusar a escada.</summary>
        public const double VIGA_DISTANCIA_MAX = 1500;
        public const string FIXAR_UMA_ESCADA = "Selecione UMA escada marinheiro por vez (ou nenhuma: o botão pede que você clique nela). Nada foi alterado.";
        public const string FIXAR_FAMILIA_ANTIGA = "Esta escada usa a família antiga, sem o parâmetro PAG_Fixacao_Vigas. Clique em 'Escada marinheiro' para recarregar a família (versão 5) e tente de novo. Nada foi alterado.";
        public const string FIXAR_NENHUMA_VALIDA = "Nenhuma das vigas escolhidas serve para fixar esta escada (veja os motivos abaixo). Nada foi alterado.";

        static string Mm0(double v) => Math.Round(v).ToString("0", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Distância em planta (mesma unidade das entradas) do ponto (px, py) à caixa da viga; 0 se o ponto está dentro dela.</summary>
        public static double DistanciaPlanta(double px, double py, double minX, double minY, double maxX, double maxY)
        {
            double dx = Math.Max(Math.Max(minX - px, 0), px - maxX), dy = Math.Max(Math.Max(minY - py, 0), py - maxY);
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>Por que uma viga não entra (null = entra). rel = altura do MEIO da viga acima do piso de partida (mm); dist = distância
        /// em planta da escada até a viga (mm); h = altura da escada; alt = altura da chapa de fixação (o centro da chapa vai no meio da viga).</summary>
        public static string VigaIgnorada(double rel, double dist, double h, double alt) =>
            dist > VIGA_DISTANCIA_MAX ? "fica a " + Mm0(dist) + " mm da escada em planta (limite " + Mm0(VIGA_DISTANCIA_MAX) + "): longe demais para parafusar a escada nela"
            : rel < alt / 2 || rel > h - alt / 2 ? "o meio dela está a " + Mm0(rel) + " mm do piso de partida, fora da altura da escada (" + Mm0(alt / 2) + " a " + Mm0(h - alt / 2) + ")"
            : null;

        public static string ResumoFixarVigas(string marca, int usadas, int ignoradas) =>
            "Escada " + (string.IsNullOrWhiteSpace(marca) ? "marinheiro" : marca.Trim()) + ": fixações nas " + usadas + " viga(s) escolhida(s), além do espaçamento normal."
            + (ignoradas > 0 ? " " + ignoradas + " viga(s) ignorada(s) (veja abaixo)." : "");

        // ---------------- 29/10/2026 (decisão do usuário): famílias de chapas antigas ao abrir o projeto ----------------
        /// <summary>Pergunta ao abrir um projeto com famílias PAG_Chapa_* de versão antiga. Antes o plugin as recarregava sozinho e o projeto
        /// ficava alterado só por abrir; agora nada é alterado sem o Sim. Padrão da janela = Não.</summary>
        public static string PerguntaFamiliasAntigas(IEnumerable<string> familias, int versao) =>
            "Este projeto tem famílias de chapas antigas (" + string.Join(", ", familias) + "). A versão atual é " + versao + ".\n\n"
            + "Sim = atualizar agora: recarrega essas famílias e refaz a forma de todas as chapas do projeto (os valores das peças ficam, inclusive PAG_Ref). O projeto é alterado.\n"
            + "Não = o projeto não é alterado. As chapas continuam como estão; para atualizar depois, clique em 'Família de chapas'. Recursos novos podem não funcionar nas chapas antigas.";

        // ---------------- 29/10/2026: furo que não tirou material ----------------
        /// <summary>Menor volume (pé cúbico do Revit) que um furo tem de tirar da peça para contar como aberto.</summary>
        public const double VOLUME_FURO_MIN = 1e-9;

        /// <summary>O corte tirou material? Antes o furo era dado como aberto se o resultado fosse um sólido válido com volume > 0: um
        /// cortador que não encosta na chapa devolve a própria chapa, e o furo sumia sem aviso (hipótese levantada em 28/10/2026).</summary>
        public static bool RemoveuMaterial(double volumeAntes, double volumeDepois) => volumeAntes - volumeDepois > VOLUME_FURO_MIN;

        public static string FuroSemMaterial(int numero) =>
            "Não foi possível abrir o furo " + numero + ": ele não atravessa a chapa (nenhum material foi removido). Confira a posição e o diâmetro em PAG_Furos / PAG_FurosSerie.";

        // ---------------- item 7: chapas com parte só em superfície ----------------
        /// <summary>Linha do resultado de uma chapa. partes = pedaços de sólido da forma; solidas = os que saíram como sólido fechado
        /// ("liso", com volume). O que não sai sólido é desenhado como superfície (faces), sem volume: aparece na vista, mas não
        /// recebe furos e não tem volume. Antes: "ok (1/2 lisas)", sem explicar.</summary>
        public static string ResultadoChapa(string peca, int solidas, int partes)
        {
            if (partes <= 0) return peca + " ok (forma em superfície)";
            if (solidas >= partes) return peca + " ok (" + partes + " de " + partes + " parte(s) em sólido)";
            int faces = partes - solidas;
            return peca + " AVISO: só " + solidas + " de " + partes + " parte(s) saiu(ram) em sólido; " + faces
                + " ficou(aram) só em superfície (faces), sem volume. A forma aparece, mas confira a peça na vista 3D e os parâmetros dela.";
        }
        public static bool EhAviso(string linha) => linha != null && linha.Contains(" AVISO: ");

        /// <summary>Resumo do "Atualizar chapas": quantas com AVISO (parte só em superfície).</summary>
        public static string ResumoChapas(int atualizadas, int total, bool todas, int comAviso) =>
            atualizadas + " de " + total + " chapa(s) atualizada(s)" + (todas ? " (todas do projeto)" : " (selecionadas)")
            + (comAviso > 0 ? "; " + comAviso + " com AVISO: parte da forma só em superfície (veja abaixo)." : ".");

        // ---------------- item 3: onde o plano é salvo ----------------
        /// <summary>Pasta inicial do diálogo "Salvar plano": a pasta do .rvt; projeto nunca salvo (ou na nuvem/servidor) = Documentos.
        /// Antes: Plugins\RVT_RM\planos (a pasta do código do plugin).</summary>
        public static string PastaInicialPlano(string caminhoRvt, string documentos)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(caminhoRvt) && Path.IsPathRooted(caminhoRvt))
                {
                    string dir = Path.GetDirectoryName(caminhoRvt);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) return dir;
                }
            }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            return documentos;
        }

        /// <summary>Nome padrão do plano: "&lt;Título&gt;_plano.json" (sem ".rvt" e sem caracteres que o Windows recusa).</summary>
        public static string NomePlano(string titulo)
        {
            string t = (titulo ?? "").Trim();
            if (t.EndsWith(".rvt", StringComparison.OrdinalIgnoreCase)) t = t.Substring(0, t.Length - 4);
            foreach (char c in Path.GetInvalidFileNameChars()) t = t.Replace(c, '_');
            if (t.Trim().Length == 0) t = "projeto";
            return t + "_plano.json";
        }

        // ---------------- item 8: exportação ----------------
        /// <summary>Resumo da exportação gravada. Com painéis selecionados, só eles vão no plano (corrimãos, chapas e marinheiros vão
        /// todos): isso agora é dito com a contagem do projeto. Marinheiros não são mais contados como "escada(s)" junto com os
        /// corrimãos.</summary>
        public static string ResumoExportacao(int paineis, bool soSelecionados, int paineisProjeto, int corrimaos, int marinheiros, int chapas, string arquivo)
        {
            string p = soSelecionados
                ? "Exportados só os " + paineis + " painéis SELECIONADOS (de " + paineisProjeto + " no projeto). Corrimãos, chapas e escadas marinheiro vão todos. Para levar todos os painéis, limpe a seleção e exporte de novo."
                : paineis + " painel(is) (todos do projeto).";
            return p + "\n" + corrimaos + " corrimão(s) de escada, " + marinheiros + " escada(s) marinheiro e " + chapas + " chapa(s) de caldeiraria.\n\nGravado em:\n" + arquivo
                + "\n\nNo Advance Steel, abra a aba AS RM 1.1 e escolha o mesmo arquivo no botão correspondente:\n"
                + "• Guarda-corpos e corrimãos: Plano do Revit.\n• Chapas: Chapas do Revit.\n• Escadas marinheiro: Escada marinheiro.";
        }

        // ---------------- item 9: painel Detalhamento oculto ----------------
        /// <summary>Painéis da aba "RVT RM 1.1" que ficam escondidos: o Detalhamento (outra DLL) a pedido do usuário em 24/10/2026, mesmo
        /// com o manifesto PAG_Detalhamento.addin instalado. Para mostrar de novo, tire o nome daqui.</summary>
        public static readonly string[] PaineisOcultos = { "Detalhamento" };
        public static bool PainelOculto(string titulo) => titulo != null && Array.IndexOf(PaineisOcultos, titulo) >= 0;

        // ---------------- item 10: avisos do Revit ----------------
        /// <summary>Um aviso do Revit tirado da tela no meio do comando (PagSemAvisos): texto + ids das peças.</summary>
        public static string AvisoRevit(string descricao, IEnumerable<long> ids)
        {
            var l = (ids ?? Enumerable.Empty<long>()).Distinct().ToList();
            string d = string.IsNullOrWhiteSpace(descricao) ? "(aviso sem descrição)" : descricao.Trim();
            return l.Count == 0 ? d : d + " (id " + string.Join(", ", l.Take(5)) + (l.Count > 5 ? " +" + (l.Count - 5) : "") + ")";
        }

        /// <summary>Bloco do relatório com os avisos do Revit do comando (iguais agrupados). Antes eles eram apagados e sumiam.</summary>
        public static List<string> AvisosRevit(IEnumerable<string> avisos, int max = 10)
        {
            var r = new List<string>();
            var g = (avisos ?? Enumerable.Empty<string>()).Where(a => !string.IsNullOrWhiteSpace(a)).GroupBy(a => a).ToList();
            if (g.Count == 0) return r;
            int n = g.Sum(x => x.Count());
            r.Add("Avisos do Revit neste comando (" + n + "): o comando seguiu; confira as peças indicadas.");
            foreach (var x in g.Take(max)) r.Add("• " + x.Key + (x.Count() > 1 ? " (" + x.Count() + "×)" : ""));
            if (g.Count > max) r.Add("• ... e mais " + (g.Count - max) + " tipo(s) de aviso.");
            return r;
        }

        // ---------------- Tubulação p/ Plant 3D (05/11/2026; fluxo em Plugins\Ferramentas\Plant3D_PAG\FLUXO_REVIT_PLANT3D.md) ----------------
        public const string TUBULACAO_SEM_PROJETO = "Abra o projeto (.rvt) da tubulação: este comando lê tubos, conexões e acessórios do projeto ativo.";
        public const string TUBULACAO_VAZIA = "Não achei tubos, conexões nem acessórios de tubo (na seleção ou no projeto). Nada foi gravado.";
        public const string TUBULACAO_ESCOLHA = "Escolha o conversor para gerar os PCF (um por linha) que o Plant 3D importa (faixa PAG Tubulação > Importar PCF). " +
            "O modelo do Revit não é alterado: o comando só lê.";
        public const string TUBULACAO_SO_JSON = "Só gravar a rede (.json)";
        public const string TUBULACAO_SO_JSON_DICA = "Converte depois (ou com outro conversor) a partir do arquivo gravado.";
        public const string TUBULACAO_PREFIXO = "Prefixo das linhas (área-código, ex.: 700-AUG). As linhas saem como <prefixo>-001, -002...";
        public const string TUBULACAO_PREFIXO_INVALIDO = "Prefixo inválido: use letras maiúsculas, números e hífen, como 700-AUG. Nada foi convertido; o .json ficou gravado.";

        public static string TubulacaoLida(int elementos, bool soSelecao, bool modificado, string json) =>
            elementos + " peça(s) lida(s) " + (soSelecao ? "da seleção" : "do projeto inteiro") + " e gravada(s) em:\n" + json +
            (modificado ? "\n\nATENÇÃO: o projeto tem alterações não salvas; a rede gravada é a da tela (salve o .rvt para ficar igual)." : "");

        public static string TubulacaoConvertida(int pcfs, string pasta) =>
            pcfs + " arquivo(s) PCF em " + pasta + ". No Plant 3D: faixa PAG Tubulação > Importar PCF e depois Ligar pontas.";

        public static string TubulacaoConversorFalhou(int codigo, string erro) =>
            "O conversor parou (código " + codigo + "). O .json ficou gravado; corrija e rode de novo." +
            (string.IsNullOrWhiteSpace(erro) ? "" : "\n\n" + (erro.Length > 1500 ? erro.Substring(erro.Length - 1500) : erro));

        /// <summary>Monta o conteúdo do relatório: até 40 linhas do comando e, sempre visíveis, os avisos do Revit.</summary>
        public static string ConteudoRelatorio(IEnumerable<string> linhas, IEnumerable<string> avisosRevit)
        {
            var l = (linhas ?? Enumerable.Empty<string>()).ToList();
            var a = AvisosRevit(avisosRevit);
            string txt = string.Join("\n", l.Take(40)) + (l.Count > 40 ? "\n... (+" + (l.Count - 40) + ")" : "");
            if (a.Count > 0) txt = (txt.Length > 0 ? txt + "\n\n" : "") + string.Join("\n", a);
            return txt;
        }
    }
}
