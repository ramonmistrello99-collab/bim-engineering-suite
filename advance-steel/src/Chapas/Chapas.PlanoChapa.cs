using System;
using System.Text.Json;
using PAGold.Comum;

namespace PAGold.Chapas
{
    /// <summary>
    /// 28/10/2026 (decisão do usuário): "ref" e "raio" obrigatórios no plano Revit -> AS. Quando a chave falta onde se aplica,
    /// nenhum lado assume valor escondido (antes: "medio" - "externo" no perfil - e raio 750): a chapa é recusada com mensagem e o
    /// resto do plano segue. "ref" se aplica a todas as formas menos anel plano/disco (o contorno de/di é o real); "raio", à curva
    /// de gomos. Texto vazio conta como falta. O Revit sempre grava as duas (RVT_RM Chapas.Plano.cs: "ref" em toda chapa - PAG_Ref
    /// vazio vira o valor do tipo da família, "externo" -; "raio" na curva de gomos, que sem PAG_Raio nem é exportada).
    /// 28/10/2026 (decisão do usuário): "ref" fora de medio / externo / interno ("Externo", "médio", erro de digitação) também recusa a
    /// chapa, com o valor lido na mensagem (antes valia "medio" sem aviso). O Revit confere o PAG_Ref ao exportar (Exportacao.ConfereRef).
    /// Sem API do AS (testável offline).
    /// </summary>
    public static class PlanoChapa
    {
        public const string FaltaRef = "falta \"ref\" no plano (medio, externo ou interno): o Ø médio não é assumido; chapa não criada";
        public const string FaltaRaio = "falta \"raio\" no plano (raio da curva de gomos, mm, maior que zero): o raio não é assumido; chapa não criada";
        const string RefAntes = "\"ref\" \"", RefDepois = "\" desconhecido no plano (só medio, externo ou interno, em minúsculas e sem acento): o Ø médio não é assumido; chapa não criada";

        /// <summary>Recusa de "ref" fora de medio / externo / interno, com o valor lido.</summary>
        public static string RefDesconhecida(string valor) => RefAntes + valor + RefDepois;

        /// <summary>A mensagem é uma recusa da chapa pelo plano (falta de "ref"/"raio" ou "ref" desconhecido): quem gera a chapa
        /// (Gerador.GeraArquivo) não a cria, escreve "ERRO" + a mensagem e segue com o resto do plano.</summary>
        public static bool EhRecusa(string mensagem) => mensagem == FaltaRef || mensagem == FaltaRaio
            || (mensagem != null && mensagem.StartsWith(RefAntes, StringComparison.Ordinal) && mensagem.EndsWith(RefDepois, StringComparison.Ordinal));

        /// <summary>Formas em que "ref" não se aplica (anel plano e disco: de/di são o contorno real).</summary>
        public static bool SemRef(string tipo) => tipo == "anel_plano" || tipo == "disco";

        /// <summary>O que falta ou está errado nesta chapa do plano ("ref" faltando ou desconhecido onde se aplica; "raio" na curva de
        /// gomos) ou null.</summary>
        public static string Falta(JsonElement c)
        {
            string tipo = c.ValueKind == JsonValueKind.Object && c.TryGetProperty("tipo", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : "";
            if (!SemRef(tipo))
            {
                if (!TemRef(c)) return FaltaRef;
                string rf = c.GetProperty("ref").GetString();
                if (!LinhaMedia.RefConhecida(rf)) return RefDesconhecida(rf);
            }
            if (tipo == "curva_gomos" && !TemRaio(c)) return FaltaRaio;
            return null;
        }

        /// <summary>"ref" da chapa (medio | externo | interno). Sem a chave ou com outro texto: FormatException (a chapa não é criada).</summary>
        public static string Ref(JsonElement c)
        {
            if (!TemRef(c)) throw new FormatException(FaltaRef);
            string rf = c.GetProperty("ref").GetString();
            return LinhaMedia.RefConhecida(rf) ? rf : throw new FormatException(RefDesconhecida(rf));
        }

        /// <summary>"raio" da curva de gomos (mm, > 0). Sem a chave: FormatException (a chapa não é criada).</summary>
        public static double Raio(JsonElement c) => TemRaio(c) ? c.GetProperty("raio").GetDouble() : throw new FormatException(FaltaRaio);

        static bool TemRef(JsonElement c) => c.ValueKind == JsonValueKind.Object && c.TryGetProperty("ref", out var v)
            && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString());
        static bool TemRaio(JsonElement c) => c.ValueKind == JsonValueKind.Object && c.TryGetProperty("raio", out var v)
            && v.ValueKind == JsonValueKind.Number && double.IsFinite(v.GetDouble()) && v.GetDouble() > 0;
    }
}
