// =====================================================================================
// PAG_ChapasRevit.cs - chapas de caldeiraria no Revit 2025 (aba "RVT RM 1.1", painel "Caldeiraria") - 21/10/2026
//   Família PAG_Chapa_Caldeiraria (modelo genérico baseado em plano de trabalho): só leva os parâmetros e uma cruz na origem.
//   A forma EXATA da chapa é um DirectShape "PAGCH:<UniqueId da instância>" refeito sozinho (IUpdater) quando a instância é
//   colocada, movida ou tem um parâmetro mudado. "Exportar para o AS" grava as chapas no plano; no AS o botão "Chapas do Revit"
//   (AS RM 1.1, antes R.M.V1) cria as chapas com planificação nativa (cone pelo comando de chapa cônica do AS, virolas/anéis pela API).
//   Tipos: cone (CaldSoft 070 - tronco de cone excêntrico), anel (virola vertical / semi-anel com abertura), anel_plano.
//   Eixos: X/Y/Z da instância = eixos locais da peça no AS ("o", "ex", "ez" no plano).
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
    static partial class Chapas
    {
        public const string FAMILIA = "PAG_Chapa_Caldeiraria";
        public const string PREFIXO = "PAGCH:";
        public const int VERSAO = 7;   // muda quando as famílias ganham tipos/parâmetros: recria os .rfa e o projeto recarrega sozinho ao abrir (3 = uma família por forma, 4 = PAG_Furos, 5 = Ref externo, 6 = PAG_Versao, 7 = PAG_FurosSerie)
        public static bool RfaEmDia(string rfa) { try { return File.Exists(rfa) && int.Parse(File.ReadAllText(rfa + ".versao").Trim(), CI) >= VERSAO; } catch { return false; } }
        const double PE = 304.8;
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        public static string Rfa => Path.Combine(Nucleo.Raiz, "Familias", "PAG_Chapa_Caldeiraria.rfa");
        public static string Modelo = @"C:\ProgramData\Autodesk\RVT 2025\Family Templates\Portuguese\Modelo genérico métrico.rft";

        public static bool EhChapa(Element e) => e is FamilyInstance fi && EhFamiliaChapa(fi.Symbol?.Family?.Name);   // PAG_Chapa_<forma> e a antiga PAG_Chapa_Caldeiraria
        /// <summary>A forma visível é um DirectShape separado da família que contém os parâmetros.</summary>
        public static FamilyInstance ChapaDaSelecao(Document d, Element e)
        {
            if (EhChapa(e)) return (FamilyInstance)e;
            if (e is DirectShape forma && forma.ApplicationId == "PAG_Chapas"
                && (forma.ApplicationDataId ?? "").StartsWith(PREFIXO, StringComparison.Ordinal))
            {
                try { var origem = d.GetElement(forma.ApplicationDataId.Substring(PREFIXO.Length)); return EhChapa(origem) ? (FamilyInstance)origem : null; }
                catch (Autodesk.Revit.Exceptions.ArgumentException) { }
            }
            return null;
        }
        public static List<FamilyInstance> Todas(Document d) => new FilteredElementCollector(d).OfClass(typeof(FamilyInstance)).Where(EhChapa).Cast<FamilyInstance>().ToList();
        static List<DirectShape> Formas(Document d) => new FilteredElementCollector(d).OfClass(typeof(DirectShape)).Cast<DirectShape>().Where(x => (x.ApplicationDataId ?? "").StartsWith(PREFIXO)).ToList();

        // ---------- leitura dos parâmetros (mm / graus) ----------
        public static string Tipo(FamilyInstance fi) => (fi.Symbol.LookupParameter("PAG_Chapa_Tipo")?.AsString() ?? "").Trim().ToLowerInvariant();
        static double Mm(FamilyInstance fi, string n) { var p = fi.LookupParameter(n); return p == null || !p.HasValue ? double.NaN : p.AsDouble() * PE; }
        static double Graus(FamilyInstance fi, string n) { var p = fi.LookupParameter(n); return p == null || !p.HasValue ? double.NaN : p.AsDouble() * 180 / Math.PI; }
        static int Int(FamilyInstance fi, string n, int padrao) { var p = fi.LookupParameter(n); return p == null || !p.HasValue ? padrao : p.AsInteger(); }
        static string Txt(FamilyInstance fi, string n, string padrao) { var s = fi.LookupParameter(n)?.AsString(); return string.IsNullOrWhiteSpace(s) ? padrao : s.Trim(); }
        // Ø médio pela referência: PAGold.Comum.LinhaMedia.Medio (28/10/2026; antes Chapas.Medio, cópia igual à do AS)

        /// <summary>Eixos da peça: X e Z da instância; Y = Z x X (destro, como no AS - instância espelhada não inverte a peça).</summary>
        static void Eixos(FamilyInstance fi, out XYZ o, out XYZ ex, out XYZ ey, out XYZ ez)
        {
            var t = fi.GetTotalTransform();
            o = t.Origin; ez = t.BasisZ.Normalize(); ex = (t.BasisX - ez * t.BasisX.DotProduct(ez)).Normalize(); ey = ez.CrossProduct(ex);
        }
    }
}
