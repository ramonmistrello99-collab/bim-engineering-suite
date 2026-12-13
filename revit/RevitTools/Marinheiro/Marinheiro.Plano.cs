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

        // ---------- plano para o AS ----------
        static string N(double v) => Math.Round(v, 3).ToString("0.###", CI);
        static string Js(string s) => Exportacao.Texto(s);

        /// <summary>Linhas "marinheiros" do plano (chaves = classe Escada do AS). Erro de NR-12 ou parâmetro vazio = plano não gravado.</summary>
        public static List<string> Json(Document d, List<string> erros)
        {
            var r = new List<string>();
            foreach (var fi in Todas(d))
            {
                var e = Le(fi); string q = "escada marinheiro " + (e.marca == "" ? "id " + fi.Id : e.marca);
                var err = Confere(e, q); if (err.Count > 0) { erros.AddRange(err); continue; }
                var t = fi.GetTotalTransform(); var y = new XYZ(t.BasisY.X, t.BasisY.Y, 0).Normalize(); var o = t.Origin;
                r.Add("    { \"id\": " + Js(fi.UniqueId) + ", \"marca\": " + Js(e.marca) + ", \"base\": [" + N(o.X * PE) + ", " + N(o.Y * PE) + ", " + N(o.Z * PE) + "], \"dir\": [" + N(y.X) + ", " + N(y.Y) + ", 0]"
                    + ", \"h\": " + N(e.h) + ", \"larg\": " + N(e.larg) + ", \"passo\": " + N(e.passo) + ", \"afast\": " + N(e.afast)
                    + ", \"gaiola\": " + Js(e.gaiola) + ", \"gaiola_ini\": " + N(e.gini) + ", \"gaiola_d\": " + N(e.gd) + ", \"aro_max\": " + N(e.aros) + ", \"gaiola_topo\": " + N(e.gtopo) + ", \"ext\": " + N(e.ext)
                    + ", \"modelo\": " + Js(e.modelo) + ", \"saida\": " + Js(e.saida) + ", \"saida_topo\": " + Js(e.stopo) + ", \"lance_max\": " + N(e.lmax) + ", \"desloc\": " + N(e.desl)
                    + ", \"alcapao\": " + (e.alc ? "true" : "false") + ", \"fix_alt\": " + N(e.falt) + ", \"sup_max\": " + N(e.fesp)
                    // 29/10/2026: 1ª fixação, espessura, largura da base e vigas (alturas do piso de partida), lidos pelo AS (Escada.fix_*)
                    + ", \"fix_ini\": " + N(e.fini) + ", \"fix_esp\": " + N(e.fetk) + ", \"fix_larg\": " + N(e.flarg)
                    + ", \"fix_vigas\": [" + string.Join(", ", e.vigas.Select(N)) + "]"
                    + ", \"plataforma\": { \"comp\": " + N(e.pcomp) + ", \"larg\": " + N(e.plarg) + " } }");
            }
            return r;
        }
    }
}
