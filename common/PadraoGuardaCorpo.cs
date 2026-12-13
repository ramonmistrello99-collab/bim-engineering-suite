// =====================================================================================
// PadraoGuardaCorpo.cs - regras partilhadas AS RM x RVT RM (Plugins/Comum, 28/10/2026): guarda-corpo BIM Engineering Suite em painéis
//   (PRJ0001) e corrimão de escada (PRJ0001). Antes eram cópias iguais bit a bit (test-regras-duplicadas.ps1): as 34 constantes
//   (AS RMV1.Base.GuardaCorpo.Padrao/Escada x Revit Nucleo), as estações dos balaústres da escada (AS Escada.Executa; Revit
//   Nucleo.GeraEscada e Nucleo.Exporta, duas cópias) e a largura da CH01 (AS Trans.Calcula e Escada.Executa; Revit GeraEscada).
//   Os plugins guardam os nomes de sempre (Padrao.CHL, Escada.POSTE_PE, CHL no Nucleo...) apontando para estas constantes.
//   O plano (Revit -> AS) grava os balaústres com 2 casas: o arredondamento continua na exportação (Nucleo.Exporta).
//   Mm.
// =====================================================================================
using System;
using System.Collections.Generic;
using System.Linq;

namespace PAGold.Comum
{
    /// <summary>Valores do padrão PRJ0001 usados nos painéis e no corrimão de escada (medidos no PDF, corte 1:10, + regras do usuário).</summary>
    internal static class PadraoGuardaCorpo
    {
        public const double RT = 21.082;                       // raio externo do tubo 1.1/4" SCH40
        public const double BCH = 63.5, BCT = 6.35;            // barra chata 1/4" x 2.1/2": altura e espessura
        public const double RODH = 203.2;                      // rodapé: chapa 1/4" x 8"
        public const double LA = 63.5;                         // aba da cantoneira do balaústre (L 2.1/2" x 1/4")
        public const double CHL = 120.0, CHH = 120.0, CHT = 6.35;   // CH01: largura padrão, altura e espessura
        public const double CHFB = 30.0, CHFT = 25.0, CHFP = 70.0, CHR = 20.0;   // CH01: furos (da borda, do topo, entre eles) e raio do canto
        public const double GRV = 6.43;                        // folga rodapé x face externa da viga (detalhe U6")
        public const double VAO = 1500.0;                      // vão máximo entre balaústres
        public const double PONTA = 300.0;                     // eixo da perna (fim do painel) até eixo do balaústre (Revit: PONTA_PAINEL)
        public const double FOLGA = 20.0;                      // folga entre painéis, face a face dos tubos (Revit: FOLGA_PAINEL)

        /// <summary>Largura da CH01 pela distância da face externa da viga/longarina até a face da alma (dTip): a padrão (CHL) se a
        /// sobra entre ela e a cantoneira + barra fica entre 0 e 10; senão alma + cantoneira + barra + GRV arredondado a 5 mm,
        /// nunca menos que alma + cantoneira + barra.</summary>
        public static double LarguraCh01(double dTip)
        {
            double chl = CHL, g = chl - (LA + BCT) - dTip;
            if (g < 0 || g > 10) chl = Math.Max(Math.Round((dTip + LA + BCT + GRV) / 5.0) * 5.0, dTip + LA + BCT);
            return chl;
        }
    }

    /// <summary>Corrimão de escada BIM Engineering Suite (PRJ0001) sobre a longarina: alturas VERTICAIS a partir da referência (topo da
    /// longarina ou bocel), afastamentos e pontas.</summary>
    internal static class CorrimaoEscada
    {
        public const double H_TUBO = 1200, H_INTERM = 700, H_RODAPE = 50;
        public const double INT_PERP = 180;                    // corrimão interno: 180 perpendicular abaixo do tubo externo
        public const double INT_ALEM = 4.1;                    // eixo do corrimão interno além da aba vertical do suporte (= 788 entre eixos na longarina U 6" com degrau de 800)
        public const double TDESL = 6.4;                       // eixo do tubo externo para fora da face do balaústre (936 entre eixos)
        public const double CH01_TOPO = 31;                    // topo da CH01 abaixo do topo da longarina
        public const double BOCEL = 6.05;                      // topo da longarina acima da linha de bocel (ELUIÇÃO)
        public const double POSTE_PE = 145, POSTE_TOPO = 105, PERNA_TOPO = 190;   // horizontais (perna a 190 do último balaústre: cabe a curva)
        // pontas do tubo externo (usuário 22/10/2026): curva de cima = SCH40 RAIO LONGO ANSI B16.9 (1,5 x NPS = 47,625 p/ 1.1/4";
        // antes R90); a alça do começo da escada continua com o raio maior R150 + volta R60 (pedido do usuário)
        public const double R_TOPO = 47.625, R_B1 = 150, R_B2 = 60, ALCA = 500;
        public const double INT_ANTES = 120, INT_DEPOIS = 120;                   // corrimão interno além dos balaústres
        public const double SUP_COMP = 50;                                       // suporte do corrimão interno (comprimento ao longo da rampa)

        /// <summary>Estações dos balaústres (s horizontal a partir do pé da longarina até o centro da aba paralela): do poste do pé
        /// (POSTE_PE) até Lh - POSTE_TOPO, igualmente espaçadas com vão ao longo da rampa <= VAO. Lh = comprimento horizontal da
        /// longarina; ct = cosseno da inclinação.</summary>
        public static List<double> Balaustres(double lh, double ct)
        {
            double c0 = POSTE_PE, c1 = lh - POSTE_TOPO;
            int m = Math.Max(1, (int)Math.Ceiling((c1 - c0) / ct / PadraoGuardaCorpo.VAO - 1e-9));
            return Enumerable.Range(0, m + 1).Select(i => c0 + i * (c1 - c0) / m).ToList();
        }
    }
}
