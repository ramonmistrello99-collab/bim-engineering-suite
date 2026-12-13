using System;
using System.Collections.Generic;
using System.Linq;

namespace PAGold.Chapas
{
    /// <summary>Validação das medidas das bocas antes de finalizar o cone nativo.</summary>
    public static class CalibracaoCone
    {
        /// <summary>A medição vem ordenada por tamanho; os fatores f1/f2 seguem as bocas d1/d2 do plano.</summary>
        public static (double boca1, double boca2) NaOrdemDoPlano(double maior, double menor, double alvo1, double alvo2)
        {
            if (!MedidasValidas(maior, menor, alvo1, alvo2) || maior < menor)
                return (double.NaN, double.NaN);
            return alvo1 < alvo2 ? (menor, maior) : (maior, menor);
        }
        public static bool MedidasValidas(double maior, double menor, double alvoMaior, double alvoMenor)
            => double.IsFinite(maior) && double.IsFinite(menor) && double.IsFinite(alvoMaior) && double.IsFinite(alvoMenor)
               && maior > 1e-6 && menor > 1e-6 && alvoMaior > 1e-6 && alvoMenor > 1e-6;
        public static bool Aprovada(double maior, double menor, double alvoMaior, double alvoMenor)
            => MedidasValidas(maior, menor, alvoMaior, alvoMenor)
               && Math.Abs(maior - alvoMaior) <= 0.5 && Math.Abs(menor - alvoMenor) <= 0.5;
        public static bool PodeRefazer(int tentativa, double maior, double menor, double alvoMaior, double alvoMenor)
            => tentativa < 3 && MedidasValidas(maior, menor, alvoMaior, alvoMenor);
        public static bool BocaTodaCurta(IEnumerable<double> comprimentos)
        {
            var trechos = comprimentos.ToArray();
            return trechos.Length > 0 && trechos.All(x => double.IsFinite(x) && x >= 0 && x < 30);
        }
    }
}
