// =====================================================================================
// SerieFuros.cs - regras partilhadas AS RM x RVT RM (Plugins/Comum, 28/10/2026): posições dos furos em série.
//   Iguais nos dois lados (test-regras-duplicadas.ps1): o passo pela distância entre o 1º e o último CENTRO, o passo da volta
//   completa (sem repetir o furo da emenda) e a posição k = início + k x passo. Cada lado usa na sua unidade: o Revit em graus
//   (virola) e mm na fileira (perfil); o AS em mm no desenvolvimento (virola) e na linha (chapa reta). A conversão para o desenho
//   de cada lado (ângulo -> ponto no Revit; desenvolvimento -> ângulo no AS) continua em cada plugin.
//   O que cada lado recusa (quantidade 720 no Revit x 2000 no AS, volta com 1 furo...) também continua em cada plugin.
// =====================================================================================
namespace PAGold.Comum
{
    internal static class SerieFuros
    {
        /// <summary>Passo pelo comprimento entre o 1º e o último centro (n >= 2; quem chama confere n e o comprimento).</summary>
        public static double PassoPorComprimento(int n, double comprimento) => comprimento / (n - 1);

        /// <summary>Passo da volta completa: n furos sem repetir o da emenda (volta = 360° ou o perímetro desenvolvido).</summary>
        public static double PassoNaVolta(int n, double volta) => volta / n;

        /// <summary>Posição do furo k (0 = 1º furo): início + k x passo.</summary>
        public static double Posicao(double inicio, int k, double passo) => inicio + k * passo;
    }
}
