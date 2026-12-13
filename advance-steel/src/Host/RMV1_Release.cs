using System.Reflection;

[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]
[assembly: AssemblyInformationalVersion("2.0.0")]

namespace RMV1
{
    internal static class Release
    {
        // 1.1.0 (25/10/2026): release pública "AS RM 1.1". ProductCode/UpgradeCode, namespace, comandos,
        // Id da aba e nomes de configuração (.rmv1.fluxo.json/.rmv1.obra.json) permanecem os mesmos.
        // 1.1.1 (26/10/2026): correção dentro da família 1.1 (faixa continua "AS RM 1.1"). Identifica o build revisado sem
        // tela: guardas contra execução simultânea (comandos antigos RMV1P_/RMV1F_), Plano do Revit com identidade/escopo/
        // consentimento antes de apagar corrimãos, perfil obrigatório antes de gerar. Mesmos IDs, comandos e configurações.
        // 2.0.0 (07/11/2026): versão separada (Plugins\AS_RM2; a 1.1 fica intacta em Plugins\AS_RM). Mesmo plugin, mesmos comandos e
        // configurações, + MCP (src/Mcp: pipe local + mcp/asrm_mcp.py) e a aba "AS RM MCP". Faixa principal "AS RM 2.0".
        public const string Version="2.0.0";
    }
}
