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

    /// <summary>
    /// Formas gerais pelo comando nativo de chapa cônica do AS (aceita círculo, polilinha plana e polilinha 3D - teste 21/10/2026):
    /// cada item vira 2 contornos; o AS cria as facetas e planifica (NC/DXF). Polígonos com o raio aumentado pela corda.
    /// </summary>
    /// <summary>Furo de tubo do Revit ("furos" da chapa no plano): trecho p0-p1 do eixo do tubo e Ø d, em mm e coordenadas globais.</summary>
    public sealed class FuroTuboDef
    {
        public double[] p0 { get; set; } public double[] p1 { get; set; } public double d { get; set; }
        /// <summary>26/10/2026 (furos em série das famílias PAG_Chapa_* do Revit, PAG_FurosSerie): oblongo = comprimento total comp (> d)
        /// na direção u (global, perpendicular ao eixo). Ausentes/0 = redondo: planos antigos ficam idênticos.</summary>
        public double comp { get; set; } public double[] u { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public bool Oblongo => comp > d + 1e-6;
        [System.Text.Json.Serialization.JsonIgnore] public V3 P0 => new V3(p0[0], p0[1], p0[2]);
        [System.Text.Json.Serialization.JsonIgnore] public V3 P1 => new V3(p1[0], p1[1], p1[2]);
    }
    /// <summary>
    /// Geometria pura dos furos de tubo (sem AS): o círculo do tubo (raio d/2, plano perpendicular ao eixo) é projetado PELO EIXO do tubo
    /// no plano de cada face - dá a interseção exata do cilindro do tubo com a face (furo oval em face inclinada). A face só recebe o furo
    /// se o ponto projetado cair dentro do TRECHO do tubo (s = (q-p0).u entre -e e |p1-p0|+e): não fura a parede oposta.
    /// </summary>
    public static class FuroTubo
    {
        public static List<FuroTuboDef> Parse(JsonElement c)
        {
            if (c.ValueKind != JsonValueKind.Object || !c.TryGetProperty("furos", out var f) || f.ValueKind == JsonValueKind.Null) return new List<FuroTuboDef>();
            if (f.ValueKind != JsonValueKind.Array) throw new FormatException("lista de furos do plano inválida; furos não aplicados nesta chapa");
            return Parse(f.GetRawText());
        }
        public static List<FuroTuboDef> Parse(string json)
        {
            var l = string.IsNullOrWhiteSpace(json) ? new List<FuroTuboDef>() : (JsonSerializer.Deserialize<List<FuroTuboDef>>(json) ?? new List<FuroTuboDef>());
            // Validar a lista inteira antes de criar qualquer furo; não descartar entradas inválidas em silêncio.
            for (int i = 0; i < l.Count; i++)
            {
                var f = l[i];
                if (f == null || f.p0?.Length != 3 || f.p1?.Length != 3 || f.p0.Any(x => !double.IsFinite(x)) || f.p1.Any(x => !double.IsFinite(x)) || !double.IsFinite(f.d) || f.d <= 0 || (f.P1 - f.P0).Len < 1e-6)
                    throw new FormatException("furo " + (i + 1) + " do plano inválido (eixo ou diâmetro); furos do plano não aplicados nesta chapa");
                if (!double.IsFinite(f.comp) || f.comp < 0 || (f.comp > 0 && f.comp + 1e-6 < f.d))
                    throw new FormatException("furo " + (i + 1) + " do plano inválido (comprimento); furos do plano não aplicados nesta chapa");
                if (f.Oblongo && !OblongoValido(f)) throw new FormatException("furo oblongo " + (i + 1) + " do plano inválido (u ausente, nulo ou não perpendicular ao eixo); furos do plano não aplicados nesta chapa");
            }
            return l;
        }
        static bool OblongoValido(FuroTuboDef f)
        {
            if (f.u?.Length != 3 || f.u.Any(x => !double.IsFinite(x))) return false;
            V3 w = new V3(f.u[0], f.u[1], f.u[2]), ax = f.P1 - f.P0;
            return w.Len > 1e-9 && ax.Len > 1e-9 && Math.Abs(w.Unit.Dot(ax.Unit)) < 0.02;
        }
        /// <summary>JSON dos furos da chapa (para o estado dos comandos nativos); null quando não há.</summary>
        public static string Json(JsonElement c)
        {
            var validos = Parse(c);
            return validos.Count > 0 ? c.GetProperty("furos").GetRawText() : null;
        }
        /// <summary>Um furo redondo perpendicular à face deve ser um círculo analítico no AS.
        /// Projeções oblíquas são elipses e não podem ser substituídas por círculos.</summary>
        public static bool CirculoNaFace(FuroTuboDef f, V3 o, V3 ux, V3 uy, V3 nz, double e, out double x, out double y)
        {
            x = y = 0;
            if (f.Oblongo || !double.IsFinite(f.d) || f.d <= 0) return false;
            V3 ax = f.P1 - f.P0;
            double len = ax.Len;
            if (len < 1e-6 || Math.Abs(Math.Abs(ax.Unit.Dot(nz.Unit)) - 1) > 1e-10) return false;
            double s = (o - f.P0).Dot(nz) / ax.Unit.Dot(nz);
            if (s < -e || s > len + e) return false;
            V3 c = f.P0 + ax.Unit * s - o;
            x = c.Dot(ux); y = c.Dot(uy);
            return double.IsFinite(x) && double.IsFinite(y);
        }
        /// <summary>Contorno do furo no plano da face (2D nos eixos ux/uy com origem o; nz = normal); null se o tubo é paralelo à face ou
        /// nenhum ponto projetado cai no trecho do tubo.</summary>
        public static List<(double x, double y)> NaFace(FuroTuboDef f, V3 o, V3 ux, V3 uy, V3 nz, double e, int n = 96)
        {
            V3 p0 = f.P0, ax = f.P1 - p0; double L = ax.Len; if (L < 1e-6) return null;
            V3 u = ax.Unit; double un = u.Dot(nz); if (Math.Abs(un) < 0.05) return null;
            V3 a = (Math.Abs(u.Z) < 0.9 ? new V3(0, 0, 1) : new V3(1, 0, 0)).Cross(u).Unit, b = u.Cross(a);
            // 26/10/2026: oblongo (série do Revit) - seção = 2 semicírculos de Ø d com centros a ±(comp-d)/2 na direção u, mesma projeção pelo eixo
            double h = 0;
            if (f.Oblongo && f.u?.Length == 3) { V3 w = new V3(f.u[0], f.u[1], f.u[2]); w = w - u * w.Dot(u); if (w.Len > 1e-9) { a = w.Unit; b = u.Cross(a); h = (f.comp - f.d) / 2; } }
            int meia = Math.Max(4, n / 2), pontos = h > 0 ? 2 * meia + 2 : n;
            var r = new List<(double x, double y)>(); bool dentro = false;
            for (int k = 0; k < pontos; k++)
            {
                double ang = 2 * Math.PI * k / n; V3 cc = p0;
                if (h > 0) { bool um = k <= meia; ang = um ? -Math.PI / 2 + Math.PI * k / meia : Math.PI / 2 + Math.PI * (k - meia - 1) / meia; cc = p0 + a * (um ? h : -h); }
                V3 c = cc + (a * Math.Cos(ang) + b * Math.Sin(ang)) * (f.d / 2);
                double s = (o - c).Dot(nz) / un;                    // c + u s no plano da face; c-p0 é perpendicular a u: s = (q-p0).u
                if (s >= -e && s <= L + e) dentro = true;
                V3 q = c + u * s - o; r.Add((q.Dot(ux), q.Dot(uy)));
            }
            return dentro ? r : null;
        }
        // ---------- polígonos 2D ----------
        public static double Area(List<(double x, double y)> p) { double a = 0; for (int i = 0; i < p.Count; i++) { var q = p[i]; var w = p[(i + 1) % p.Count]; a += q.x * w.y - w.x * q.y; } return a / 2; }
        /// <summary>Polígono convexo aumentado de d (desloca cada lado para fora e intersecta os vizinhos).</summary>
        public static List<(double x, double y)> Aumenta(List<(double x, double y)> p, double d)
        {
            p = new List<(double x, double y)>(p); if (Area(p) < 0) p.Reverse();
            int n = p.Count; var r = new List<(double x, double y)>();
            for (int i = 0; i < n; i++)
            {
                var a = p[(i - 1 + n) % n]; var b = p[i]; var c = p[(i + 1) % n];
                (double x, double y) N(double dx, double dy) { double l = Math.Sqrt(dx * dx + dy * dy); return (dy / l, -dx / l); }
                var n1 = N(b.x - a.x, b.y - a.y); var n2 = N(c.x - b.x, c.y - b.y);
                double bx = n1.x + n2.x, by = n1.y + n2.y, k = d / Math.Max(0.2, (bx * n1.x + by * n1.y) / Math.Sqrt(bx * bx + by * by)) / Math.Sqrt(bx * bx + by * by);
                r.Add((b.x + bx * k, b.y + by * k));
            }
            return r;
        }
        /// <summary>Sutherland-Hodgman: recorta o polígono pela janela convexa anti-horária.</summary>
        public static List<(double x, double y)> Recorta(List<(double x, double y)> poli, List<(double x, double y)> jan)
        {
            var saida = poli;
            for (int i = 0; i < jan.Count && saida.Count > 0; i++)
            {
                var a = jan[i]; var b = jan[(i + 1) % jan.Count];
                double Lado((double x, double y) p) => (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
                var ent = saida; saida = new List<(double x, double y)>();
                for (int k = 0; k < ent.Count; k++)
                {
                    var p = ent[k]; var q = ent[(k + 1) % ent.Count]; double lp = Lado(p), lq = Lado(q);
                    if (lp >= 0) saida.Add(p);
                    if ((lp >= 0) != (lq >= 0)) { double t = lp / (lp - lq); saida.Add((p.x + (q.x - p.x) * t, p.y + (q.y - p.y) * t)); }
                }
            }
            return saida;
        }
    }
}
