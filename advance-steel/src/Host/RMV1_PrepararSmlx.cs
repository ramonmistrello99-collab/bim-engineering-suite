// RMV1_PrepararSmlx.cs - AS RM 1.1: texto do resultado do comando RMV1_PREPARAR_SMLX (o comando está em RMV1_Comandos.Caldeiraria.cs).
// 28/10/2026 (ETAPAS.md, E-FRAGIL): o scripts/corrigir_smlx_chapas.py devolve, além das contagens, os "avisos" (chapa anel/cone do
// plano que ficou fora da conferência dos arcos: origem incompleta, eixo não vertical ou diâmetro inválido), na chave "avisos" do JSON
// e em linhas "AVISO: " do stderr. O diálogo mostrava só as contagens e a chapa ignorada passava sem aviso para quem usa o AS.
// Pura (sem AutoCAD/AS): testada offline pelo test-smlx-mensagem.ps1, inclusive com a saída real do script.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace RMV1
{
    public static class PrepararSmlx
    {
        /// <summary>Quantos avisos cabem no diálogo; a lista completa vai sempre para o histórico de comandos.</summary>
        public const int AVISOS_NO_DIALOGO = 10;

        public const string SEM_ANEL_CONE = "Este plano não tem chapas de anel/cone (virola, cone): não há nada a preparar no SMLX. Importe o SMLX original.";
        /// <summary>31/10/2026 (usuário: "o círculo calandrado era para ser em 360 graus, igual no Revit"): plano sem anel/cone (plataforma)
        /// ainda pode ter perfil curvo quase fechado (anel U 3" da abertura da escada marinheiro). Pergunta antes de desistir.</summary>
        public const string PERGUNTA_SO_ANEIS = "Este plano não tem chapas de anel/cone, então não há arcos de chapa a conferir.\n\n"
            + "Fechar em 360° os perfis curvos quase fechados (anel calandrado da plataforma: emenda de até 2 mm vinda do Revit)?\n\n"
            + "A cópia remove os dois cortes da emenda de cada anel. Confira as emendas e conexões depois de importar. O arquivo original será preservado.";
        /// <summary>28/10/2026 (ensaio de interface, item 20): a pessoa escolhia 3 arquivos e respondia às cantoneiras para só no fim ler
        /// "Não foi possível preparar a cópia: Plano sem eixos cilíndricos verticais para conferência.". Conferido logo depois de escolher o
        /// plano: sem chapa "anel"/"cone" (a mesma seleção do eixos_do_plano do script) = nada a preparar. null = segue.</summary>
        public static string ConferePlano(string planoJson)
        {
            try
            {
                using var doc = JsonDocument.Parse(planoJson ?? "");
                var r = doc.RootElement;
                if (r.ValueKind == JsonValueKind.Object && r.TryGetProperty("chapas", out var cs) && cs.ValueKind == JsonValueKind.Array)
                    foreach (var c in cs.EnumerateArray())
                        if (c.ValueKind == JsonValueKind.Object && c.TryGetProperty("tipo", out var t) && t.ValueKind == JsonValueKind.String && (t.GetString() == "anel" || t.GetString() == "cone")) return null;
                return SEM_ANEL_CONE;
            }
            catch (JsonException e) { return "O arquivo escolhido não é um plano JSON válido exportado do Revit (" + e.Message + "). Escolha o plano do mesmo projeto do SMLX. Nada foi feito."; }
        }

        /// <summary>Monta o texto do diálogo e o do histórico de comandos a partir da saída do corrigir_smlx_chapas.py (stdout = o JSON
        /// com arcos_corrigidos, cantoneiras_corrigidas e avisos; stderr = linhas "AVISO: "). Os avisos vêm da chave "avisos"; sem ela
        /// (script anterior a 28/10/2026), das linhas "AVISO: " do stderr. Sem aviso, o diálogo é o de antes. JSON sem as contagens:
        /// a exceção do JsonDocument/GetProperty sobe, como antes (o comando falha com a mensagem).</summary>
        public static (string Dialogo, string Historico) Mensagens(string arquivo, string stdout, string stderr)
        {
            int arcos, cantoneiras, parafusos = 0, aneis = 0; List<string> avisos = null;
            using (var doc = JsonDocument.Parse(stdout ?? ""))
            {
                var r = doc.RootElement;
                arcos = r.GetProperty("arcos_corrigidos").GetInt32(); cantoneiras = r.GetProperty("cantoneiras_corrigidas").GetInt32();
                if (r.TryGetProperty("parafusos_removidos", out var pr) && pr.ValueKind == JsonValueKind.Number) parafusos = pr.GetInt32();
                if (r.TryGetProperty("aneis_fechados", out var an) && an.ValueKind == JsonValueKind.Number) aneis = an.GetInt32();
                if (r.TryGetProperty("avisos", out var a) && a.ValueKind == JsonValueKind.Array)
                    avisos = a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString().Trim()).Where(x => x.Length > 0).ToList();
            }
            avisos ??= (stderr ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("AVISO: ", StringComparison.Ordinal))
                .Select(l => l.Substring(7).Trim()).Where(l => l.Length > 0).ToList();
            string contagens = "Arcos de chapas ajustados: " + arcos + "; cantoneiras ajustadas: " + cantoneiras + ".";
            // 29/10/2026: parafuso solto = sem peça ligada (gambiarra de furo no Revit); o AS o importaria como marca solta ao lado da peça.
            if (aneis > 0) contagens += " Anéis fechados em 360°: " + aneis + ".";
            if (parafusos > 0) contagens += " Parafusos soltos removidos: " + parafusos + " (sem peça ligada: entrariam no AS como parafusos soltos ao lado das peças).";
            var d = new StringBuilder("AS RM 1.1 — Preparar SMLX\nCópia preparada: " + arquivo + "\n" + contagens);
            var h = new StringBuilder("\nAS RM 1.1 Preparar SMLX: " + arquivo + "\n" + contagens + "\n");
            if (avisos.Count > 0)
            {
                d.Append("\nATENÇÃO: " + avisos.Count + " chapa(s) anel/cone do plano ficaram fora da conferência dos arcos (os arcos delas não foram conferidos nem ajustados):");
                foreach (var x in avisos.Take(AVISOS_NO_DIALOGO)) d.Append("\n- " + x);
                if (avisos.Count > AVISOS_NO_DIALOGO) d.Append("\n(e mais " + (avisos.Count - AVISOS_NO_DIALOGO) + "; a lista completa está no histórico de comandos)");
                d.Append("\n");
                foreach (var x in avisos) h.Append("AVISO: " + x + "\n");
            }
            else d.Append(" ");
            d.Append("Importe a cópia em um desenho de teste e confira posição, recortes e conexões antes de usar.");
            return (d.ToString(), h.ToString());
        }
    }
}
