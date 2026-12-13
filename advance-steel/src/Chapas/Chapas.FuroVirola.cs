using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.CADLink.Database;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AdvanceSteel.Modelling;
using AsPt = Autodesk.AdvanceSteel.Geometry.Point3d;
using AsVec = Autodesk.AdvanceSteel.Geometry.Vector3d;
using AsPlane = Autodesk.AdvanceSteel.Geometry.Plane;
using AsPoly = Autodesk.AdvanceSteel.Geometry.Polyline3d;
using AsMat2 = Autodesk.AdvanceSteel.Geometry.Matrix2d;
using AsVec2 = Autodesk.AdvanceSteel.Geometry.Vector2d;
using AsPt2 = Autodesk.AdvanceSteel.Geometry.Point2d;

namespace PAGold.Chapas
{

    /// <summary>Furos de tubo do plano (e o furo da boca de lobo no tubo principal): um PlateFeatContour por dobra, no plano dela
    /// (22/10/2026). 28/10/2026: FuraVirola/SelaBocaLobo (cópia antiga e sem uso do FuroTubo, com os seus Area/Aumenta/Recorta
    /// privados) foram removidos; o furo da sela é feito por FuraTubos com o cilindro do ramal (Gerador.TuboBocaLobo).</summary>
    public static class FuroVirola
    {
        /// <summary>Furos de tubo numa chapa dobrada: para cada dobra e cada tubo, contorno projetado pelo eixo no plano da dobra (só se cair
        /// no trecho do tubo), recortado pela janela da dobra aumentada de "folga" (passa da linha de dobra) -> PlateFeatContour.</summary>
        public static string FuraTubos(FoldedPlate fp, List<FuroTuboDef> furos, double folga = -1)
        {
            if (folga < 0) folga = Math.Max(1.0, fp.Thickness);
            var log = new List<string>();
            var facesEncontradas = new bool[furos.Count];
            foreach (PlateFold dobra in fp.GetAllFolds())
            {
                dobra.GetDefinitionPlaneCS().GetCoordSystem(out AsPt org, out AsVec vx, out AsVec vy, out AsVec vz);
                V3 o = V3.Of(org), ux = V3.Of(vx).Unit, uy = V3.Of(vy).Unit, nz = V3.Of(vz).Unit;
                dobra.GetBaseContourPolygon(0, out AsPt[] ret);
                var jan = FuroTubo.Aumenta(ret.Select(p => { V3 q = V3.Of(p) - o; return (q.Dot(ux), q.Dot(uy)); }).ToList(), folga);
                for (int i = 0; i < furos.Count; i++)
                {
                    var proj = FuroTubo.NaFace(furos[i], o, ux, uy, nz, fp.Thickness);
                    if (proj == null) continue;
                    var furo = FuroTubo.Recorta(proj, jan);
                    if (furo.Count < 3 || Math.Abs(FuroTubo.Area(furo)) < 1.0) continue;
                    if (FuroTubo.Area(furo) < 0) furo.Reverse();
                    bool inteiro = furo.Count == proj.Count && furo.All(a => proj.Any(b => Math.Abs(a.x - b.x) < 1e-7 && Math.Abs(a.y - b.y) < 1e-7));
                    var feat = inteiro && FuroTubo.CirculoNaFace(furos[i], o, ux, uy, nz, fp.Thickness, out double cx, out double cy)
                        ? new PlateFeatContour(new AsMat2().SetTranslation(new AsVec2(cx, cy)), furos[i].d / 2)
                        : new PlateFeatContour(new AsMat2(), furo.Select(q => new AsPt2(q.x, q.y)).ToArray());
                    int r = dobra.AddFeature(feat);
                    facesEncontradas[i] = true;
                    log.Add("tubo " + (i + 1) + " dobra " + dobra.Id + " (" + furo.Count + " pts, " + r + ")");
                }
            }
            try { fp.Update(); } catch (Exception ex) { throw new InvalidOperationException("falha ao atualizar a virola após criar furos", ex); }
            if (log.Count == 0) return "ERRO: nenhuma face cortada pelos tubos";
            var ausentes = Enumerable.Range(0, furos.Count).Where(i => !facesEncontradas[i]).Select(i => (i + 1).ToString(CultureInfo.InvariantCulture)).ToArray();
            if (ausentes.Length > 0) log.Add("ERRO: sem face correspondente para os furos " + string.Join(", ", ausentes));
            return string.Join("; ", log);
        }
        /// <summary>Furos de tubo numa chapa plana (anel plano, disco): mesmo princípio no plano de definição da chapa, sem recorte
        /// (furo na borda vira entalhe).</summary>
        public static string FuraPlana(Plate p, List<FuroTuboDef> furos)
        {
            // O AS pode fornecer uma caixa quadrada para a chapa circular. A caixa não
            // confirma que os recortes importados estão dentro da borda real.
            if (p.Radius > 0 && furos.Count > 0)
                throw new InvalidOperationException("Furos importados em chapa circular não foram aplicados: o contorno precisa ser validado no Advance Steel.");
            p.GetDefinitionPlaneCS().GetCoordSystem(out AsPt org, out AsVec vx, out AsVec vy, out AsVec vz);
            V3 o = V3.Of(org), ux = V3.Of(vx).Unit, uy = V3.Of(vy).Unit, nz = V3.Of(vz).Unit;
            p.GetBaseContourPolygon(0, out AsPt[] ct);
            var c2 = ct.Select(q => { V3 d = V3.Of(q) - o; return (x: d.Dot(ux), y: d.Dot(uy)); }).ToList();
            double x0 = c2.Min(q => q.x), x1 = c2.Max(q => q.x), y0 = c2.Min(q => q.y), y1 = c2.Max(q => q.y);
            var log = new List<string>();
            var ausentes = new List<int>();
            for (int i = 0; i < furos.Count; i++)
            {
                var proj = FuroTubo.NaFace(furos[i], o, ux, uy, nz, p.Thickness);
                if (proj == null || proj.Max(q => q.x) < x0 || proj.Min(q => q.x) > x1 || proj.Max(q => q.y) < y0 || proj.Min(q => q.y) > y1) { ausentes.Add(i + 1); continue; }
                if (FuroTubo.Area(proj) < 0) proj.Reverse();
                var feat = FuroTubo.CirculoNaFace(furos[i], o, ux, uy, nz, p.Thickness, out double cx, out double cy)
                    ? new PlateFeatContour(new AsMat2().SetTranslation(new AsVec2(cx, cy)), furos[i].d / 2)
                    : new PlateFeatContour(new AsMat2(), proj.Select(q => new AsPt2(q.x, q.y)).ToArray());
                int r = p.AddFeature(feat);
                log.Add("tubo " + (i + 1) + " (" + r + ")");
            }
            if (ausentes.Count > 0) log.Add("ERRO: sem face correspondente para os furos " + string.Join(", ", ausentes));
            return string.Join("; ", log);
        }
    }
}
