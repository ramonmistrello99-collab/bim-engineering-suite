using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using PAGold.Comum;

namespace PAGold.RevitTools
{
    // Sem dependências da API Revit: mesmas regras na exportação e nos testes offline.
    public static class Exportacao
    {
        public static string Texto(string valor) => JsonSerializer.Serialize(valor ?? "");

        /// <summary>28/10/2026 (decisão do usuário): confere o PAG_Ref da chapa antes de gravar "ref" no plano. O plano grava o PAG_Ref
        /// sem espaços nas pontas e em minúsculas ("Externo" sai "externo"); depois disso só valem medio, interno ou externo
        /// (LinhaMedia.RefConhecida, a mesma lista do AS e do Python, que recusam outro texto). Outro texto ("médio", "ext", erro de
        /// digitação) deixa a chapa fora do plano com esta mensagem: corrige-se no Revit antes de ir ao AS. O anel plano e o disco não
        /// usam a referência (de/di são o contorno real) e não conferem. O desenho no Revit não muda (lá o texto desconhecido vale
        /// "medio"). pagRef = o texto lido do parâmetro, já sem espaços nas pontas (vazio = "externo", o valor do tipo da família).
        /// null = pode gravar.</summary>
        public static string ConfereRef(string tipo, string pagRef)
        {
            if (tipo == "anel_plano" || tipo == "disco") return null;
            return LinhaMedia.RefConhecida((pagRef ?? "").ToLowerInvariant()) ? null
                : "PAG_Ref \"" + pagRef + "\" desconhecido. Use medio, interno ou externo (sem acento nem abreviação): o AS recusaria esta chapa.";
        }

        /// <summary>28/10/2026 (decisão do usuário): direção (vetor unitário: "ex"/"ez" das chapas) no plano com 6 casas. Com 3 casas,
        /// os eixos de uma peça girada saíam com erro de até ~0,0007 rad, e o AS (que monta a chapa com eles e revalida os furos em
        /// série com tolerância de 0,002 mm) podia recusar uma série exatamente no limite por centésimos de mm (Ø1000 girada 30°:
        /// 0,006 mm). A origem e os pontos (mm) continuam com 3 casas.</summary>
        public static string Direcao(double x, double y, double z) => "[" + Casas6(x) + ", " + Casas6(y) + ", " + Casas6(z) + "]";
        static string Casas6(double v) => Math.Round(v, 6).ToString("0.######", CultureInfo.InvariantCulture);

        public static List<double[]> LeFuros(string texto)
        {
            var resultado = new List<double[]>();
            foreach (string linha in (texto ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] campos = linha.Split(',');
                var valores = new double[7];
                bool valido = campos.Length == 7;
                if (valido)
                    for (int k = 0; k < valores.Length; k++)
                        if (!double.TryParse(campos[k].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out valores[k]) || !double.IsFinite(valores[k]))
                        { valido = false; break; }
                if (!valido || valores[6] <= 0 || Enumerable.Range(0, 3).All(k => Math.Abs(valores[k] - valores[k + 3]) < 1e-9))
                    throw new FormatException("PAG_Furos: furo " + (resultado.Count + 1) + " inválido. Use x0,y0,z0,x1,y1,z1,diâmetro, com eixo não nulo, números finitos e diâmetro positivo.");
                resultado.Add(valores);
            }
            return resultado;
        }

        /// <summary>26/10/2026: plano sem nenhum painel, corrimão de escada, chapa ou escada marinheiro não é gravado.
        /// No AS, "Plano do Revit" apaga os corrimãos de escada vindos do Revit que não estão no plano: um plano vazio
        /// (projeto errado, vista/projeto sem os elementos) removeria todos. null = pode gravar.</summary>
        public static string ConteudoVazio(int paineis, int escadas, int chapas)
            => paineis + escadas + chapas > 0 ? null
            : "Nada para exportar neste projeto: nenhum painel de guarda-corpo PAG, corrimão de escada gerado, chapa de caldeiraria ou escada marinheiro. "
              + "Confira se este é o projeto certo (no AS, importar um plano vazio removeria os corrimãos de escada já gerados a partir do Revit). O arquivo anterior, se houver, não foi alterado.";

        /// <summary>26/10/2026 (AS RM 1.1.1): origem do plano - identidade do projeto do Revit (ProjectInformation.UniqueId,
        /// a mesma do fluxo de detalhamento), título/arquivo e o escopo exportado (escadas: sempre todas do documento;
        /// painéis: todos ou só os selecionados). O AS usa para nunca apagar corrimãos de outro projeto e pedir
        /// confirmação antes de apagar. Planos antigos, sem "origem", continuam aceitos no AS.</summary>
        public static string Origem(string documento, string titulo, string arquivo, bool paineisSelecionados)
            => "{ \"documento\": " + Texto(documento) + ", \"titulo\": " + Texto(titulo) + ", \"arquivo\": " + Texto(arquivo)
               + ", \"escadas\": \"documento\", \"paineis\": " + Texto(paineisSelecionados ? "selecao" : "documento") + " }";

        public static void GravaPlano(string destino, string json)
        {
            // Valida o conteúdo antes de tocar no destino e publica por renomeação
            // no mesmo volume. O arquivo anterior permanece se a escrita falhar.
            using var documento = JsonDocument.Parse(json);
            if (documento.RootElement.ValueKind != JsonValueKind.Object)
                throw new FormatException("O plano precisa ser um objeto JSON.");
            string caminho = Path.GetFullPath(destino);
            string temporario = caminho + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(json);
                using (var stream = new FileStream(temporario, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { stream.Write(bytes); stream.Flush(true); }
                File.Move(temporario, caminho, true);
            }
            finally
            {
                try { if (File.Exists(temporario)) File.Delete(temporario); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
