// =====================================================================================
// RegraMarinheiro.cs - regras partilhadas AS RM x RVT RM (Plugins/Comum, 28/10/2026): escada marinheiro BIM Engineering Suite (PRJ0001)
//   pela NR-12 (Anexo III, itens 13 e 13.1) e pelo padrão BIM Engineering Suite: limites, gaiola automática, divisão em lances e a
//   conferência. Antes eram cópias (AS PAGold.Marinheiro.Regras x Revit PAGold.RevitTools.Marinheiro): TemGaiola e Lances
//   iguais bit a bit (test-regras-duplicadas.ps1); a conferência divergia em 11 de 36 casos.
//   Decisão do usuário (28/10/2026), texto aprovado: "O AS passa a conferir também o topo da gaiola (1100–1200), a largura da
//   plataforma (≥ 600) e os valores ≤ 0, como o Revit já faz. A fórmula do afastamento fica a mesma nos dois lados."
//   Por isso a conferência é UMA só, a união das duas de antes:
//   - valores <= 0 (ou sem valor) = "sem valor" e nada mais é conferido (era só o Revit; o AS só conferia h);
//   - topo da gaiola 1100-1200 com gaiola e plataforma de descanso com largura >= 600 (eram só o Revit);
//   - Ø do degrau 25-38 (13 k; era só o AS): só onde o valor existe - o Revit não tem o parâmetro (desenha o tubo 1" fixo);
//   - afastamento >= 150 + raio do montante: a mais exigente, a do Revit (150 + 21,1 = 171,1; o AS fazia 150 + montante_larg/2
//     = 171,08). Se o plano trouxer um montante maior (montante_larg, só o AS tem), vale o raio dele;
//   - modelo "lance": o plano não pode trazer (o Revit já recusava); só o AS o usa por dentro, nos lances que ele mesmo divide.
//   Decisão do usuário (28/10/2026, item 1), texto aprovado: "Hoje passam pela conferência do AS. Com 0, o AS tentaria criar cerca
//   de 2 bilhões de lances ou níveis de fixação e travaria. Passam a ser 'sem valor', como as outras medidas." Por isso também são
//   "sem valor" quando <= 0: sup_max (espaçamento das fixações; no Revit PAG_Fixacao_Espacamento), em todos os modelos, e
//   lance_max (PAG_Lance_Max), só no modelo "descanso", o único que divide a altura por ele.
//   Decisão do usuário (28/10/2026), texto aprovado: "Igual ao espaçamento: nos dois plugins, valor <= 0 é 'sem valor' e a escada não
//   é gerada. Vazio ou ausente continua 150." Por isso fix_alt (altura das chapas de fixação; no Revit PAG_Fixacao_Altura) também
//   está nas OBRIGATORIAS, em todos os modelos (o padrão 150 para a chave ausente fica na leitura de cada plugin).
//   Mm; nomes das chaves do plano (classe Escada do AS = o que o Marinheiro.Json do Revit grava).
// =====================================================================================
using System;
using System.Collections.Generic;

namespace PAGold.Comum
{
    /// <summary>Uma escada para a conferência NR-12 (RegraMarinheiro.Confere), em mm, com as chaves do plano. NaN = sem valor.
    /// DegrauD e MontanteD só existem no AS (o Revit desenha os tubos fixos): NaN = este lado não tem o valor e a regra dele
    /// não se aplica.</summary>
    internal sealed class EscadaNr12
    {
        public double H = double.NaN, Largura = double.NaN, Passo = double.NaN, Afastamento = double.NaN;          // h, larg, passo, afast
        public double GaiolaInicio = double.NaN, GaiolaDiametro = double.NaN, Aros = double.NaN, GaiolaTopo = double.NaN; // gaiola_ini, gaiola_d, aro_max, gaiola_topo
        public double Montantes = double.NaN;                                                                       // ext (montantes acima da chegada)
        public double FixacaoEspacamento = double.NaN;                                                              // sup_max (AS) / PAG_Fixacao_Espacamento (Revit): espaçamento das fixações
        public double FixacaoAltura = double.NaN;                                                                   // fix_alt (AS) / PAG_Fixacao_Altura (Revit): altura das chapas de fixação (28/10/2026)
        // 29/10/2026 (pedido do usuário): 1ª fixação (fix_ini / PAG_Fixacao_Inicio), espessura das chapas (fix_esp / PAG_Fixacao_Espessura) e
        // largura da chapa de base, a que recebe o parafuso (fix_larg / PAG_Fixacao_Largura). NaN = o lado não informou: a regra não se aplica.
        public double FixacaoInicio = double.NaN, FixacaoEspessura = double.NaN, FixacaoLargura = double.NaN;
        public double LanceMax = double.NaN, Deslocamento = double.NaN, PlataformaLargura = double.NaN;              // lance_max, desloc, plataforma.larg (modelo "descanso")
        public double DegrauD = double.NaN, MontanteD = double.NaN;                                                  // degrau_d, montante_larg (só o AS)
        public string Gaiola = "", Modelo = "";                                                                     // gaiola (auto/sim/nao), modelo
    }

    /// <summary>Um lance da escada (RegraMarinheiro.Lances), no referencial local da escada: X = deslocamento ao longo da parede
    /// (x local), Z = nível do pé do lance. Descanso = veio da divisão do modelo "descanso" (K = 0, 1, ...; Plataforma = tem
    /// plataforma de descanso no topo, todos menos o último).</summary>
    internal readonly struct LanceMarinheiro
    {
        public readonly int K;
        public readonly bool Descanso, Alcapao, Plataforma;
        public readonly double H, X, Z;
        public readonly string Saida, Gaiola;
        public LanceMarinheiro(int k, bool descanso, double h, double x, double z, string saida, string gaiola, bool alcapao, bool plataforma)
        { K = k; Descanso = descanso; H = h; X = x; Z = z; Saida = saida; Gaiola = gaiola; Alcapao = alcapao; Plataforma = plataforma; }
    }

    internal static class RegraMarinheiro
    {
        public const double PASSO_MIN = 250, PASSO_MAX = 300;                    // 13 h: passo dos degraus
        public const double LARGURA_MIN = 400, LARGURA_MAX = 600;                // 13 e: vão livre entre montantes
        public const double AFAST_ESTRUTURA = 150;                               // 13 j: montante a >= 150 da estrutura
        public const double AFAST_RAIO_MONTANTE = 21.1;                          // raio do montante 1.1/4" SCH40 na conta do afastamento (a do Revit, a mais exigente)
        public const double DEGRAU_D_MIN = 25, DEGRAU_D_MAX = 38;                // 13 k: Ø do degrau
        public const double GAIOLA_D_MIN = 650, GAIOLA_D_MAX = 800;              // 13.1: Ø interno da gaiola
        public const double GAIOLA_INI_MIN = 2000;                               // 13 c: gaiola a partir de 2000 do piso
        public const double AROS_MAX = 1500;                                     // 13.1 a: espaçamento entre aros
        public const double EXT_MIN = 1100, EXT_MAX = 1200;                      // 13 d: montantes acima da chegada
        public const double GAIOLA_TOPO_MIN = 1100, GAIOLA_TOPO_MAX = 1200;      // 13 c: último aro acima da chegada
        public const double H_SEM_GAIOLA_MAX = 3500;                             // 13 c: acima disso a gaiola é obrigatória
        public const double LANCE_UNICO_MAX = 10000;                             // 13 f/g: acima disso, lances com plataforma (modelo "descanso")
        public const double LANCE_MAX = 6000, DESLOC_MIN = 700;                  // 13 g: lances de até 6000, eixos de lances consecutivos a >= 700
        public const double PLATAFORMA_LARG_MIN = 600;                           // item 10: largura útil da plataforma de descanso
        public const double GAIOLA_AUTO = 3000;                                  // padrão BIM Engineering Suite (usuário 22/10/2026): gaiola a partir de 3 m (NR-12 13 c: acima de 3,5 m)

        /// <summary>Chaves do plano que precisam de valor (> 0) em todos os modelos, na ordem das mensagens "sem valor". O lance_max
        /// também precisa, só no modelo "descanso" (mensagem depois destas). fix_alt desde 28/10/2026 (decisão do usuário).</summary>
        public static readonly string[] OBRIGATORIAS = { "h", "larg", "passo", "afast", "gaiola_ini", "gaiola_d", "aro_max", "gaiola_topo", "ext", "sup_max", "fix_alt" };

        /// <summary>Gaiola: "sim", "nao" ou automática (auto ou outro texto) a partir de GAIOLA_AUTO de altura.</summary>
        public static bool TemGaiola(string gaiola, double h) => gaiola == "sim" || (gaiola != "nao" && h >= GAIOLA_AUTO);

        /// <summary>Lances a gerar. "descanso" divide a altura em lances iguais de até lanceMax, alternados (eixos a desloc, para o
        /// lado da saída no 1º), com plataforma de descanso entre eles; o último sai por saidaTopo, a gaiola segue a altura TOTAL e
        /// o alçapão fica só no 1º. Outro modelo = um lance só: "direta" sai pela frente; "lateral" (ou modelo desconhecido, que a
        /// conferência recusa) sai pelo lado (esq; qualquer outro = dir).</summary>
        public static List<LanceMarinheiro> Lances(string modelo, double h, double lanceMax, double desloc, string saida, string saidaTopo, string gaiola, bool alcapao)
        {
            var r = new List<LanceMarinheiro>();
            if (modelo != "descanso") { r.Add(new LanceMarinheiro(0, false, h, 0, 0, modelo == "direta" ? "frente" : saida != "esq" ? "dir" : saida, gaiola, alcapao, false)); return r; }
            int n = Math.Max(1, (int)Math.Ceiling(h / lanceMax - 1e-6)); double hk = h / n; int s0 = saida == "esq" ? -1 : 1;
            bool comGaiola = TemGaiola(gaiola, h);
            for (int k = 0; k < n; k++)
            {
                bool ultimo = k == n - 1; int sk = k % 2 == 0 ? s0 : -s0;
                r.Add(new LanceMarinheiro(k, true, hk, k % 2 == 1 ? s0 * desloc : 0, k * hk, ultimo ? saidaTopo : (sk > 0 ? "dir" : "esq"), comGaiola ? "sim" : "nao", alcapao && k == 0, !ultimo));
            }
            return r;
        }

        /// <summary>Confere a escada pela NR-12 (Anexo III 13 / 13.1). Devolve as mensagens "q: ..." (vazia = dentro da norma).
        /// nome(chave do plano) = como cada lado chama o valor nas mensagens (AS: a chave; Revit: o parâmetro PAG_*).
        /// lanceInterno = conferindo um lance que o próprio AS dividiu do modelo "descanso" (modelo "lance"); o plano não pode
        /// trazer "lance". Valor sem valor (NaN) ou <= 0: só as mensagens "sem valor" (OBRIGATORIAS em todos os modelos; lance_max
        /// no "descanso").</summary>
        public static List<string> Confere(EscadaNr12 e, string q, Func<string, string> nome, bool lanceInterno = false)
        {
            var r = new List<string>();
            double[] obrig = { e.H, e.Largura, e.Passo, e.Afastamento, e.GaiolaInicio, e.GaiolaDiametro, e.Aros, e.GaiolaTopo, e.Montantes, e.FixacaoEspacamento, e.FixacaoAltura };
            for (int i = 0; i < obrig.Length; i++)
                if (double.IsNaN(obrig[i]) || obrig[i] <= 0) r.Add(q + ": " + nome(OBRIGATORIAS[i]) + " sem valor");
            // 28/10/2026: lance_max só no "descanso" (o Lances divide a altura por ele; direta e lateral não usam nem precisam do valor)
            if (e.Modelo == "descanso" && (double.IsNaN(e.LanceMax) || e.LanceMax <= 0)) r.Add(q + ": " + nome("lance_max") + " sem valor");
            // 29/10/2026: fixação (início, espessura, largura da base): só quando o lado informou o valor (NaN = não se aplica), e <= 0 = "sem valor"
            if (!double.IsNaN(e.FixacaoInicio) && e.FixacaoInicio <= 0) r.Add(q + ": " + nome("fix_ini") + " sem valor");
            if (!double.IsNaN(e.FixacaoEspessura) && e.FixacaoEspessura <= 0) r.Add(q + ": " + nome("fix_esp") + " sem valor");
            if (!double.IsNaN(e.FixacaoLargura) && e.FixacaoLargura <= 0) r.Add(q + ": " + nome("fix_larg") + " sem valor");
            if (r.Count > 0) return r;
            if (!double.IsNaN(e.FixacaoInicio))
            {
                if (e.FixacaoInicio < e.FixacaoAltura / 2) r.Add(q + ": " + nome("fix_ini") + " " + e.FixacaoInicio + " põe a chapa abaixo do piso de partida (mínimo " + e.FixacaoAltura / 2 + ", metade da altura da chapa)");
                if (e.FixacaoInicio > e.H - e.FixacaoAltura / 2) r.Add(q + ": " + nome("fix_ini") + " " + e.FixacaoInicio + " põe a chapa acima do piso de chegada (máximo " + (e.H - e.FixacaoAltura / 2) + ")");
            }
            if (!double.IsNaN(e.FixacaoEspessura) && !double.IsNaN(e.FixacaoLargura) && e.FixacaoLargura <= 2 * e.FixacaoEspessura)
                r.Add(q + ": " + nome("fix_larg") + " " + e.FixacaoLargura + " é estreita demais para a espessura " + e.FixacaoEspessura + " (precisa de mais de 2 vezes a espessura)");
            bool gaiola = TemGaiola(e.Gaiola, e.H);
            double raioMontante = double.IsNaN(e.MontanteD) ? AFAST_RAIO_MONTANTE : Math.Max(AFAST_RAIO_MONTANTE, e.MontanteD / 2);
            if (e.Passo < PASSO_MIN || e.Passo > PASSO_MAX) r.Add(q + ": passo " + e.Passo + " fora de 250-300 (NR-12 Anexo III 13 h)");
            if (e.Largura < LARGURA_MIN || e.Largura > LARGURA_MAX) r.Add(q + ": largura " + e.Largura + " fora de 400-600 (13 e)");
            if (e.Afastamento < AFAST_ESTRUTURA + raioMontante) r.Add(q + ": afastamento " + e.Afastamento + " deixa o montante a menos de 150 da estrutura (13 j)");
            if (!double.IsNaN(e.DegrauD) && (e.DegrauD < DEGRAU_D_MIN || e.DegrauD > DEGRAU_D_MAX)) r.Add(q + ": degrau Ø" + e.DegrauD + " fora de 25-38 (13 k)");
            if (e.GaiolaDiametro < GAIOLA_D_MIN || e.GaiolaDiametro > GAIOLA_D_MAX) r.Add(q + ": gaiola Ø" + e.GaiolaDiametro + " fora de 650-800 (13.1)");
            if (e.GaiolaInicio < GAIOLA_INI_MIN) r.Add(q + ": gaiola começando a " + e.GaiolaInicio + " (13 c: a partir de 2000)");
            if (e.Aros > AROS_MAX) r.Add(q + ": aros a " + e.Aros + " (13.1 a: máx. 1500)");
            if (e.Montantes < EXT_MIN || e.Montantes > EXT_MAX) r.Add(q + ": montantes " + e.Montantes + " acima da chegada (13 d: 1100-1200)");
            if (gaiola && (e.GaiolaTopo < GAIOLA_TOPO_MIN || e.GaiolaTopo > GAIOLA_TOPO_MAX)) r.Add(q + ": gaiola " + e.GaiolaTopo + " acima da chegada (13 c: 1100-1200)");
            if (!gaiola && e.H > H_SEM_GAIOLA_MAX) r.Add(q + ": altura " + e.H + " > 3500 exige gaiola (13 c)");
            if (e.Modelo != "direta" && e.Modelo != "lateral" && e.Modelo != "descanso" && !(lanceInterno && e.Modelo == "lance"))
                r.Add(q + ": " + nome("modelo") + " \"" + e.Modelo + "\" desconhecido - use direta / lateral / descanso");
            if (e.Modelo != "descanso" && e.H > LANCE_UNICO_MAX) r.Add(q + ": altura " + e.H + " > 10000 num lance só - use " + nome("modelo") + " = descanso (lances de até 6000 com plataforma, 13 f/g)");
            if (e.Modelo == "descanso" && (e.LanceMax > LANCE_MAX || double.IsNaN(e.Deslocamento) || e.Deslocamento < DESLOC_MIN))   // lance_max sem valor já saiu acima
                r.Add(q + ": lances de até " + e.LanceMax + " com eixos a " + e.Deslocamento + " (13 g: até 6000 e eixos a >= 700)");
            if (e.Modelo == "descanso" && (double.IsNaN(e.PlataformaLargura) || e.PlataformaLargura < PLATAFORMA_LARG_MIN))
                r.Add(q + ": plataforma com largura " + e.PlataformaLargura + " (item 10: útil >= 600)");
            return r;
        }
    }
}
