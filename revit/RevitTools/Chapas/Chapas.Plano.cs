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

        // ---------- plano para o AS ----------
        static string N(double v) => Math.Round(v, 3).ToString("0.###", CI);
        static string V(XYZ v, double k) => "[" + N(v.X * k) + ", " + N(v.Y * k) + ", " + N(v.Z * k) + "]";
        static string Js(string s) => Exportacao.Texto(s);
        /// <summary>Oblongo da série: "comp" + direção global "u" (redondo = "", item idêntico ao formato antigo).</summary>
        static string JsOblongo(FamilyInstance fi, Furo fu)
        {
            if (!(fu.Comp > fu.Diam) || fu.U == null) return "";
            Eixos(fi, out XYZ _, out XYZ ex, out XYZ ey, out XYZ ez); XYZ u = (ex * fu.U.X + ey * fu.U.Y + ez * fu.U.Z).Normalize();
            return FurosSerie.JsonOblongo(fu.Comp, new[] { u.X, u.Y, u.Z });
        }

        /// <summary>Linhas "chapas" do plano (mesmas chaves que o PAG_Chapas.cs do AS lê). Erros = parâmetro inválido.</summary>
        public static List<string> Json(Document d, List<string> erros)
        {
            var r = new List<string>();
            foreach (var fi in Todas(d))
            {
                string item = Txt(fi, "PAG_Item", ""), dono = "chapa " + (item == "" ? "id " + fi.Id : item);
                if (Geometria(fi, out string motivo) == null) { erros.Add(dono + ": " + motivo); continue; }
                // 28/10/2026 (decisão do usuário): PAG_Ref fora de medio / interno / externo (depois de passar para minúsculas, como o
                // plano grava) deixa a chapa fora do plano, com mensagem: o AS e o Python a recusariam. Vazio continua "externo".
                string tipo = Tipo(fi), rf = Txt(fi, "PAG_Ref", "externo"), erroRef = Exportacao.ConfereRef(tipo, rf);
                if (erroRef != null) { erros.Add(dono + ": " + erroRef); continue; }
                Eixos(fi, out XYZ o, out XYZ ex, out XYZ ey, out XYZ ez);
                string cab = "    { \"tipo\": " + Js(tipo) + ", \"id\": " + Js(fi.UniqueId) + ", \"item\": " + Js(item)
                    + ", \"e\": " + N(Mm(fi, "PAG_Espessura")) + ", \"mat\": " + Js(Txt(fi, "PAG_Material", "ASTMA36")) + ", \"ref\": " + Js(rf.ToLowerInvariant());
                string meio = tipo == "cone"
                    ? ", \"d1\": " + N(Mm(fi, "PAG_D1")) + ", \"d2\": " + N(Mm(fi, "PAG_D2")) + ", \"h\": " + N(Mm(fi, "PAG_H")) + ", \"x1\": " + N(Mm(fi, "PAG_X1")) + ", \"y1\": " + N(Mm(fi, "PAG_Y1"))
                      + ", \"inc\": " + N(Graus(fi, "PAG_Inclinacao")) + ", \"ndiv\": " + Int(fi, "PAG_NDiv", 16)
                    : tipo == "anel"
                    ? ", \"d\": " + N(Mm(fi, "PAG_Diametro")) + ", \"alt\": " + N(Mm(fi, "PAG_Altura")) + ", \"ang\": " + N(Graus(fi, "PAG_Abertura")) + ", \"ang0\": " + N(Ang0(fi)) + ", \"ndiv\": " + Int(fi, "PAG_NDiv", 64)
                    : tipo == "anel_plano"
                    ? ", \"de\": " + N(Mm(fi, "PAG_De")) + ", \"di\": " + N(Mm(fi, "PAG_Di")) + ", \"ang\": " + N(Graus(fi, "PAG_Abertura")) + ", \"ang0\": " + N(Ang0(fi))
                    : tipo == "transicao"
                    ? ", \"a\": " + N(Mm(fi, "PAG_A")) + ", \"b\": " + N(Mm(fi, "PAG_B")) + ", \"d\": " + N(Mm(fi, "PAG_Diametro")) + ", \"h\": " + N(Mm(fi, "PAG_H")) + ", \"x1\": " + N(Mm(fi, "PAG_X1")) + ", \"y1\": " + N(Mm(fi, "PAG_Y1"))
                      + ", \"inc\": " + N(Z(Graus(fi, "PAG_Inclinacao"))) + ", \"nfac\": " + Int(fi, "PAG_NDiv", 4)
                    : tipo == "tremonha"
                    ? ", \"a\": " + N(Mm(fi, "PAG_A")) + ", \"b\": " + N(Mm(fi, "PAG_B")) + ", \"a2\": " + N(Mm(fi, "PAG_A2")) + ", \"b2\": " + N(Mm(fi, "PAG_B2")) + ", \"h\": " + N(Mm(fi, "PAG_H")) + ", \"x1\": " + N(Mm(fi, "PAG_X1")) + ", \"y1\": " + N(Mm(fi, "PAG_Y1"))
                    : tipo == "cilindro_corte"
                    ? ", \"d\": " + N(Mm(fi, "PAG_Diametro")) + ", \"h\": " + N(Mm(fi, "PAG_Altura")) + ", \"ang1\": " + N(Z(Graus(fi, "PAG_Ang1"))) + ", \"ang2\": " + N(Z(Graus(fi, "PAG_Ang2"))) + ", \"ndiv\": " + Int(fi, "PAG_NDiv", 48)
                    : tipo == "curva_gomos"
                    ? ", \"d\": " + N(Mm(fi, "PAG_Diametro")) + ", \"raio\": " + N(Mm(fi, "PAG_Raio")) + ", \"ang\": " + N(Graus(fi, "PAG_Abertura")) + ", \"ngomos\": " + Int(fi, "PAG_NGomos", 5) + ", \"ndiv\": " + Int(fi, "PAG_NDiv", 48)
                    : tipo == "boca_lobo"
                    ? ", \"d\": " + N(Mm(fi, "PAG_Diametro")) + ", \"dp\": " + N(Mm(fi, "PAG_D_Principal")) + ", \"h\": " + N(Mm(fi, "PAG_Altura")) + ", \"ang\": " + N(Graus(fi, "PAG_Ang1") > 0 ? Graus(fi, "PAG_Ang1") : 90)
                      + ", \"exc\": " + N(Z(Mm(fi, "PAG_Excentricidade"))) + ", \"ndiv\": " + Int(fi, "PAG_NDiv", 48) + ", \"comp\": " + N(Z(Mm(fi, "PAG_Comprimento")))
                    : ", \"perfil\": " + Js(Txt(fi, "PAG_Perfil", "")) + ", \"comp\": " + N(Mm(fi, "PAG_Comprimento"));
                List<Furo> fs;   // 26/10/2026: individuais + série expandida; série inválida bloqueia ESTA chapa com mensagem (não exporta sem os furos)
                try { fs = Furos(fi); } catch (FormatException fex) { erros.Add(dono + ": " + fex.Message); continue; }
                string furosJs = fs.Count == 0 ? "" : ", \"furos\": [" + string.Join(", ", fs.Select(fu => "{ \"p0\": " + V(Global(fi, fu.P0), PE) + ", \"p1\": " + V(Global(fi, fu.P1), PE) + ", \"d\": " + N(fu.Diam) + JsOblongo(fi, fu) + " }")) + "]";
                // 28/10/2026 (decisão do usuário): direções ex/ez com 6 casas (Exportacao.Direcao); origem e pontos seguem com 3 (N)
                r.Add(cab + meio + furosJs + ", \"o\": " + V(o, PE) + ", \"ex\": " + Exportacao.Direcao(ex.X, ex.Y, ex.Z) + ", \"ez\": " + Exportacao.Direcao(ez.X, ez.Y, ez.Z) + " }");
            }
            return r;
        }
        static double Ang0(FamilyInstance fi) { double a = Graus(fi, "PAG_Ang0"); return double.IsNaN(a) ? 0 : a; }
        static double Z(double v) => double.IsNaN(v) ? 0 : v;
    }
}
