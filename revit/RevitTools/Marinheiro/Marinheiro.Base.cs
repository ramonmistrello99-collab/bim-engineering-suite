// =====================================================================================
// PAG_MarinheiroRevit.cs - escada marinheiro BIM Engineering Suite no Revit 2025 (aba "RVT RM 1.1", painel "Escadas") - 22/10/2026
//   Padrão = projeto PRJ0001 conferido com a NR-12 (Anexo III, itens 13 e 13.1).
//   Família PAG_Escada_Marinheiro (modelo genérico baseado em plano de trabalho): só parâmetros de instância + símbolo na origem.
//   Origem = face da estrutura, no eixo da escada, no piso de partida; Y da instância = da parede para quem sobe.
//   A forma (montantes, degraus, gaiola Ø 800, alçapão, plataforma) é um DirectShape "PAGEM:<UniqueId>" refeito sozinho
//   (IUpdater das chapas) - mesmas regras do gerador do AS (AdvanceSteel\RMV1\src\PAG_MarinheiroGerador.cs / Pecas.cs).
//   "Exportar para o AS" grava "marinheiros" no plano; no AS: aba AS RM 1.1 > Escada marinheiro (escada nativa + peças BIM Engineering Suite).
// =====================================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace PAGold.RevitTools
{
    static partial class Marinheiro
    {
        public const string FAMILIA = "PAG_Escada_Marinheiro", PREFIXO = "PAGEM:";
        public const int VERSAO = 5;   // 3 = último aro 1100; 4 = fixação de 2 chapas (altura/espaçamento) (22/10/2026)   // 2 = modelos direta / lateral / descanso (22/10/2026)   // 5 = início, espessura, largura da base e vigas da fixação (29/10/2026)
        const double PE = 304.8;
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        public static string Rfa => Path.Combine(Path.GetDirectoryName(Chapas.Rfa), "Escadas", FAMILIA + ".rfa");
        public static bool RfaEmDia() { try { return File.Exists(Rfa) && int.Parse(File.ReadAllText(Rfa + ".versao").Trim(), CI) >= VERSAO; } catch { return false; } }

        public static bool Eh(Element e) => e is FamilyInstance fi && fi.Symbol?.Family?.Name == FAMILIA;
        public static List<FamilyInstance> Todas(Document d) => new FilteredElementCollector(d).OfClass(typeof(FamilyInstance)).Where(Eh).Cast<FamilyInstance>().ToList();
        static IEnumerable<DirectShape> Formas(Document d) => new FilteredElementCollector(d).OfClass(typeof(DirectShape)).Cast<DirectShape>().Where(x => (x.ApplicationDataId ?? "").StartsWith(PREFIXO));

        // parâmetros (nome, tipo, padrão PRJ0001) - L = comprimento mm, T = texto, S = sim/não
        public static readonly (string nome, char tipo, string padrao, string dica)[] Pars =
        {
            ("PAG_Marca", 'T', "", "marca da escada (ex.: EM1)"),
            ("PAG_Altura", 'L', "6000", "piso de partida até o piso de chegada"),
            ("PAG_Largura", 'L', "600", "vão livre entre montantes - NR-12 13 e: 400 a 600"),
            ("PAG_Passo", 'L', "250", "passo dos degraus - 13 h: 250 a 300"),
            ("PAG_Afastamento", 'L', "200", "COMPRIMENTO da fixação: face da estrutura até o eixo do montante/degrau - 13 j: montante a >= 150"),
            ("PAG_Fixacao_Altura", 'L', "150", "altura das 2 chapas da fixação (afastamento + base com 2 furos)"),
            ("PAG_Fixacao_Espacamento", 'L', "2000", "espaçamento máximo entre fixações na estrutura"),
            ("PAG_Fixacao_Inicio", 'L', "300", "altura da 1ª fixação (centro da chapa) acima do piso de partida - onde só dá para parafusar mais alto, aumente"),
            ("PAG_Fixacao_Espessura", 'L', "9.525", "espessura das 2 chapas da fixação (afastamento e base) - 3/8\" = 9,525"),
            ("PAG_Fixacao_Largura", 'L', "100", "largura da chapa de base, a da frente, encostada na estrutura, que recebe o parafuso"),
            ("PAG_Fixacao_Vigas", 'T', "", "alturas (mm acima do piso de partida, separadas por ;) das vigas onde também há fixação - preenchido pelo botão 'Fixar na viga'"),
            ("PAG_Gaiola", 'T', "auto", "auto (a partir de 3000 - padrão BIM Engineering Suite) / sim / nao - NR-12 13 c: obrigatória acima de 3500"),
            ("PAG_Gaiola_Inicio", 'L', "2000", "piso até o 1º aro - 13 c: a partir de 2000"),
            ("PAG_Gaiola_Diametro", 'L', "800", "Ø interno - 13.1: 650 a 800"),
            ("PAG_Gaiola_Aros", 'L', "750", "espaçamento dos aros - 13.1 a: até 1500"),
            ("PAG_Gaiola_Topo", 'L', "1100", "último aro acima da chegada - 13 c: 1100 a 1200 (abaixo da curva do pescoço)"),
            ("PAG_Montantes_Acima", 'L', "1200", "montantes acima da chegada - 13 d: 1100 a 1200"),
            ("PAG_Modelo", 'T', "direta", "direta = sobe direto e sai pela frente na plataforma / lateral = o topo vira para a plataforma ao lado / descanso = lances alternados com plataformas de descanso"),
            ("PAG_Saida", 'T', "dir", "lateral: lado da plataforma; descanso: lado da 1ª plataforma (olhando a escada de frente) - dir / esq"),
            ("PAG_Saida_Topo", 'T', "frente", "descanso: saída do último lance - frente / dir / esq"),
            ("PAG_Lance_Max", 'L', "6000", "descanso: altura máxima de cada lance - 13 g: até 6000"),
            ("PAG_Deslocamento", 'L', "1100", "descanso: distância entre eixos dos lances - 13 g: >= 700 (PRJ0001: 1100)"),
            ("PAG_Alcapao", 'S', "1", "alçapão articulado com cadeado no começo da gaiola da 1ª escada (impede acesso não autorizado)"),
            ("PAG_Plat_Comprimento", 'L', "1375", "plataforma de descanso: ao longo da parede"),
            ("PAG_Plat_Largura", 'L', "890", "plataforma de descanso: da parede para fora (largura útil >= 600)"),
        };

        static double Mm(FamilyInstance fi, string n) { var p = fi.LookupParameter(n); return p == null || !p.HasValue ? double.NaN : p.AsDouble() * PE; }
        static string Txt(FamilyInstance fi, string n, string padrao) { var s = fi.LookupParameter(n)?.AsString(); return string.IsNullOrWhiteSpace(s) ? padrao : s.Trim().ToLowerInvariant(); }
        // 28/10/2026 (decisões do usuário): só o parâmetro vazio ou ausente (família antiga) vira o padrão; valor <= 0 segue como está e a
        // conferência (RegraMarinheiro.Confere) o recusa ("sem valor"), como no AS: a escada não é desenhada nem exportada. Vale para
        // PAG_Fixacao_Espacamento e PAG_Fixacao_Altura; o Pad (que trocava também o <= 0 pelo padrão) ficou sem uso e saiu.
        static double SeVazio(double v, double padrao) => double.IsNaN(v) ? padrao : v;
        static bool Sim(FamilyInstance fi, string n) => (fi.LookupParameter(n)?.AsInteger() ?? 0) == 1;

        public static string VigasTexto(IEnumerable<double> alturas) => string.Join("; ", alturas.OrderBy(x => x).Select(x => Math.Round(x).ToString("0", CI)));
    }
}
