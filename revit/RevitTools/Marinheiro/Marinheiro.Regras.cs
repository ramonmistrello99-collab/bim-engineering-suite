using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using PAGold.Comum;

namespace PAGold.RevitTools
{
    static partial class Marinheiro
    {
        // 28/10/2026 (fase 3): TemGaiola, Lances e a conferência NR-12 vêm de Plugins/Comum (PAGold.Comum.RegraMarinheiro), as
        // mesmas do AS; a conferência é a do Revit somada à do AS (decisão do usuário, ver lá).

        /// <summary>Valores da instância (mm) - mesmos nomes do plano JSON do AS.</summary>
        public sealed class E
        {
            public double h, larg, passo, afast, gini, gd, aros, gtopo, ext, pcomp, plarg, lmax, desl, falt = 150, fesp = 2000; public string gaiola, saida, marca, modelo, stopo; public bool alc, plat;
            // 29/10/2026 (pedido do usuário): 1ª fixação, espessura das chapas, largura da chapa de base e alturas das vigas (do piso de
            // partida da escada INTEIRA); zlance = nível do pé do lance (modelo "descanso"), para as vigas valerem em cada lance
            public double fini = 300, fetk = 9.525, flarg = 100, zlance; public double[] vigas = new double[0]; public string vigasErro;
            public bool TemGaiola => RegraMarinheiro.TemGaiola(gaiola, h);   // padrão BIM Engineering Suite: a partir de 3 m (NR-12: acima de 3,5 m)
            public E Copia() => (E)MemberwiseClone();
        }

        /// <summary>Lances com deslocamento local (x, z) - a regra comum com o AS (RegraMarinheiro.Lances).</summary>
        public static List<(E e, double x, double z)> Lances(E e)
        {
            var r = new List<(E, double, double)>();
            foreach (var l in RegraMarinheiro.Lances(e.modelo, e.h, e.lmax, e.desl, e.saida, e.stopo, e.gaiola, e.alc))
            {
                var c = e.Copia(); c.h = l.H; c.gaiola = l.Gaiola; c.alc = l.Alcapao; c.saida = l.Saida; c.plat = l.Plataforma; c.zlance = l.Z;
                r.Add((c, l.X, l.Z));
            }
            return r;
        }
        public static E Le(FamilyInstance fi) => new E
        {
            marca = fi.LookupParameter("PAG_Marca")?.AsString() ?? "", h = Mm(fi, "PAG_Altura"), larg = Mm(fi, "PAG_Largura"), passo = Mm(fi, "PAG_Passo"), afast = Mm(fi, "PAG_Afastamento"),
            gaiola = Txt(fi, "PAG_Gaiola", "auto"), gini = Mm(fi, "PAG_Gaiola_Inicio"), gd = Mm(fi, "PAG_Gaiola_Diametro"), aros = Mm(fi, "PAG_Gaiola_Aros"), gtopo = Mm(fi, "PAG_Gaiola_Topo"),
            ext = Mm(fi, "PAG_Montantes_Acima"), saida = Txt(fi, "PAG_Saida", "dir"), alc = Sim(fi, "PAG_Alcapao"), plat = false,
            pcomp = Mm(fi, "PAG_Plat_Comprimento"), plarg = Mm(fi, "PAG_Plat_Largura"),
            // 28/10/2026 (decisões do usuário): PAG_Fixacao_Espacamento vazio ou ausente = 2000 e PAG_Fixacao_Altura vazio ou ausente = 150;
            // <= 0 vai para a conferência ("sem valor"; antes o Pad trocava a altura <= 0 por 150)
            falt = SeVazio(Mm(fi, "PAG_Fixacao_Altura"), 150), fesp = SeVazio(Mm(fi, "PAG_Fixacao_Espacamento"), 2000),
            modelo = Txt(fi, "PAG_Modelo", "direta"), stopo = Txt(fi, "PAG_Saida_Topo", "frente"), lmax = Mm(fi, "PAG_Lance_Max"), desl = Mm(fi, "PAG_Deslocamento"),
            // 29/10/2026: família antiga (sem os parâmetros novos) = padrões de sempre (300, 9,525, 100, sem vigas)
            fini = SeVazio(Mm(fi, "PAG_Fixacao_Inicio"), 300), fetk = SeVazio(Mm(fi, "PAG_Fixacao_Espessura"), 9.525), flarg = SeVazio(Mm(fi, "PAG_Fixacao_Largura"), 100),
            vigas = FormaMarinheiro.AlturasVigas(fi.LookupParameter("PAG_Fixacao_Vigas")?.AsString()), vigasErro = FormaMarinheiro.ErroVigas(fi.LookupParameter("PAG_Fixacao_Vigas")?.AsString()),
        };

        /// <summary>NR-12 Anexo III 13 / 13.1: a MESMA conferência do Regras.Confere do AS (PAGold.Comum.RegraMarinheiro.Confere).
        /// Sem Ø do degrau nem Ø do montante: o Revit desenha os tubos fixos (RD, RT), e essas regras só valem onde o valor existe (no AS).
        /// Desde 28/10/2026 (decisão do usuário) PAG_Fixacao_Espacamento e, no "descanso", PAG_Lance_Max <= 0 também são "sem valor"; desde
        /// 28/10/2026 (decisão do usuário) o Le só troca o PAG_Fixacao_Espacamento vazio ou ausente por 2000 (antes também o <= 0). Desde
        /// 28/10/2026 (decisão do usuário: "Igual ao espaçamento") o mesmo vale para PAG_Fixacao_Altura (vazio ou ausente = 150).</summary>
        public static List<string> Confere(E e, string q)
        {
            var r = RegraMarinheiro.Confere(new EscadaNr12
            {
                H = e.h, Largura = e.larg, Passo = e.passo, Afastamento = e.afast, GaiolaInicio = e.gini, GaiolaDiametro = e.gd, Aros = e.aros,
                GaiolaTopo = e.gtopo, Montantes = e.ext, FixacaoEspacamento = e.fesp, FixacaoAltura = e.falt, LanceMax = e.lmax, Deslocamento = e.desl, PlataformaLargura = e.plarg, Gaiola = e.gaiola, Modelo = e.modelo,
                FixacaoInicio = e.fini, FixacaoEspessura = e.fetk, FixacaoLargura = e.flarg,
            }, q, Parametro);
            // 29/10/2026: texto de vigas com algo que não é número = mensagem que diz o que fazer (a escada não é exportada até corrigir)
            if (e.vigasErro != null) r.Add(q + ": PAG_Fixacao_Vigas tem \"" + e.vigasErro + "\", que não é número. Use alturas em mm separadas por ; (ex.: 1500; 3200) ou apague o valor.");
            return r;
        }

        /// <summary>Parâmetro da família para a chave do plano (nas mensagens da conferência).</summary>
        static string Parametro(string chave) => chave switch
        {
            "h" => "PAG_Altura", "larg" => "PAG_Largura", "passo" => "PAG_Passo", "afast" => "PAG_Afastamento", "gaiola_ini" => "PAG_Gaiola_Inicio",
            "gaiola_d" => "PAG_Gaiola_Diametro", "aro_max" => "PAG_Gaiola_Aros", "gaiola_topo" => "PAG_Gaiola_Topo", "ext" => "PAG_Montantes_Acima",
            "sup_max" => "PAG_Fixacao_Espacamento", "fix_alt" => "PAG_Fixacao_Altura", "fix_ini" => "PAG_Fixacao_Inicio", "fix_esp" => "PAG_Fixacao_Espessura", "fix_larg" => "PAG_Fixacao_Largura", "lance_max" => "PAG_Lance_Max", "modelo" => "PAG_Modelo", _ => chave,
        };
    }
}
