// =====================================================================================
// PAG_Chapas.cs - chapas de caldeiraria BIM Engineering Suite para Advance Steel 2027 (API .NET)
//
//   cone : tronco de cone excêntrico (CaldSoft 070) como CHAPA DOBRADA de triângulos planos -
//          mesma triangulação do CaldSoft (N div); o AS desdobra chapa dobrada de faces planas
//          sem aproximação -> planificação no desenho de peça e no DXF/NC.
//   anel : virola (chapa VERTICAL calandrada, 360°) ou semi-anel com ângulo de abertura - chapa dobrada de
//          faces retangulares planas; planifica num retângulo de comprimento pi x Dm x ang/360.
//   anel_plano : anel / setor em chapa plana horizontal (fundo, anel de reforço).
//
// Entrada = JSON (mesmo formato do plano exportado pelo Revit), em mm e graus:
//   {"tipo":"cone","d1":1000,"d2":500,"h":875,"x1":200,"y1":100,"inc":10,"e":12.7,"ndiv":16,
//    "ref":"medio","emenda":0,"o":[0,0,0],"mat":"ASTMA36","id":"teste"}
//   {"tipo":"anel","de":3000,"di":2600,"ang":360,"ang0":0,"e":6.35,"o":[0,0,0],"n":[0,0,1],"mat":"ASTMA36","id":"teste"}
// inc = inclinação do topo em graus (0 = topo paralelo à base; CaldSoft Ang = 90 - inc); o topo
// desce para +X. ref = como D1/D2 foram medidos: "medio" (linha média), "interno" ou "externo".
// Teste (dev): (PAG_DEV "PAG_Chapas_Dev.dll" "PAGold.Chapas.Gerador" "Gera" "<json>")
// Versão 0.1 - 2026-10-21
// =====================================================================================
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
using PAGold.Comum;

namespace PAGold.Chapas
{
    public readonly struct V3
    {
        public readonly double X, Y, Z;
        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator *(V3 a, double k) => new V3(a.X * k, a.Y * k, a.Z * k);
        public double Dot(V3 b) => X * b.X + Y * b.Y + Z * b.Z;
        public V3 Cross(V3 b) => new V3(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public double Len => Math.Sqrt(Dot(this));
        public V3 Unit => Len > 1e-12 ? this * (1.0 / Len) : this;
        public AsPt P => new AsPt(X, Y, Z);
        public AsVec V => new AsVec(X, Y, Z);
        public static V3 Of(AsPt p) => new V3(p.x, p.y, p.z);
        public static V3 Of(AsVec v) => new V3(v.x, v.y, v.z);
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "({0:0.##}, {1:0.##}, {2:0.##})", X, Y, Z);
    }

    /// <summary>Sistema de eixos local da peça (do Revit: X = largura da família, Y = frente, Z = para cima da instância).</summary>
    public readonly struct Ref3
    {
        public readonly V3 X, Y, Z;
        public Ref3(V3 x, V3 y, V3 z) { X = x.Unit; Y = y.Unit; Z = z.Unit; }
        public V3 L(V3 v) => X * v.X + Y * v.Y + Z * v.Z;
        public static readonly Ref3 Global = new Ref3(new V3(1, 0, 0), new V3(0, 1, 0), new V3(0, 0, 1));
        /// <summary>Só o eixo Z conhecido (ex.: "n" antigo): X horizontal perpendicular a Z (ou X global se Z vertical).</summary>
        public static Ref3 DeZ(V3 z) { z = z.Unit; V3 x = Math.Abs(z.Z) < 0.99 ? new V3(0, 0, 1).Cross(z).Unit : (new V3(1, 0, 0) - z * z.X).Unit; return new Ref3(x, z.Cross(x), z); }
    }

    /// <summary>Superfície facetada (faces planas em corrente: Faces[i] vizinha de Faces[i+1] pela Aresta[i]).</summary>
    public abstract class Facetado
    {
        public List<V3[]> Tri = new List<V3[]>();     // faces planas (triângulos no cone, retângulos na virola)
        public List<V3[]> Aresta = new List<V3[]>();  // aresta comum entre Tri[i] e Tri[i+1]
        public abstract V3 Normal(V3[] f);            // normal da face para FORA

        // Ø médio pela referência: PAGold.Comum.LinhaMedia.Medio (28/10/2026; antes Facetado.Medio, cópia igual à do Revit)
        // faces planas encurtam o perímetro (16 div em Ø1000: 3121 em vez de 3142); o raio do polígono é aumentado para que
        // a soma das cordas seja igual ao arco da linha média -> planificação com o comprimento certo (21/10/2026)
        public static double FatorPerimetro(double angPorFace) => angPorFace < 1e-9 ? 1 : (angPorFace / 2) / Math.Sin(angPorFace / 2);
    }

    /// <summary>Geometria do tronco de cone (sem AS): pontos das bocas e triângulos na ordem da corrente.</summary>
    public sealed class ConeGeo : Facetado
    {
        public V3[] B, T;                       // pontos da base e do topo (polígono de perímetro igual ao da linha média)
        public V3 O, Ct, Nt, Zax;

        public ConeGeo(V3 o, double d1, double d2, double h, double x1, double y1, double incGraus, double e, int n, string rf, double emendaGraus)
            : this(o, d1, d2, h, x1, y1, incGraus, e, n, rf, emendaGraus, Ref3.Global) { }
        public ConeGeo(V3 o, double d1, double d2, double h, double x1, double y1, double incGraus, double e, int n, string rf, double emendaGraus, Ref3 f)
        {
            if (n < 4) throw new ArgumentException("ndiv deve ser >= 4");
            double fp = FatorPerimetro(2 * Math.PI / n);
            double r1 = LinhaMedia.Medio(d1, e, rf) / 2 * fp, r2 = LinhaMedia.Medio(d2, e, rf) / 2 * fp, inc = incGraus * Math.PI / 180;
            O = o; Ct = o + f.L(new V3(x1, y1, h)); Zax = f.Z;
            Nt = f.L(new V3(Math.Sin(inc), 0, Math.Cos(inc)));            // normal do topo: inclina em torno de Y local, desce para +X local
            V3 ut = f.L(new V3(Math.Cos(inc), 0, -Math.Sin(inc))), vt = f.Y;
            B = new V3[n]; T = new V3[n];
            for (int k = 0; k < n; k++)
            {
                double a = emendaGraus * Math.PI / 180 + 2 * Math.PI * k / n;
                B[k] = o + f.L(new V3(Math.Cos(a), Math.Sin(a), 0)) * r1;
                T[k] = Ct + ut * (r2 * Math.Cos(a)) + vt * (r2 * Math.Sin(a));
            }
            // cada quadrilátero Bk Bk+1 Tk+1 Tk vira 2 triângulos pela diagonal mais curta (como o CaldSoft);
            // a geratriz B0-T0 fica aberta = emenda da planificação
            for (int k = 0; k < n; k++)
            {
                int j = (k + 1) % n;
                bool d1curta = (B[k] - T[j]).Len <= (B[j] - T[k]).Len;
                V3[] t1, t2; V3[] comum;
                if (d1curta) { t1 = new[] { B[k], T[j], T[k] }; t2 = new[] { B[k], B[j], T[j] }; comum = new[] { B[k], T[j] }; }
                else { t1 = new[] { B[k], B[j], T[k] }; t2 = new[] { B[j], T[j], T[k] }; comum = new[] { B[j], T[k] }; }
                if (Tri.Count > 0) Aresta.Add(new[] { B[k], T[k] });   // geratriz entre o quadrilátero anterior e este
                Tri.Add(t1); Aresta.Add(comum); Tri.Add(t2);
            }
        }

        /// <summary>Normal do triângulo apontando para fora do eixo.</summary>
        public override V3 Normal(V3[] t)
        {
            V3 nr = (t[1] - t[0]).Cross(t[2] - t[0]).Unit;
            V3 c = (t[0] + t[1] + t[2]) * (1.0 / 3);
            double f = Math.Max(0, Math.Min(1, (c - O).Dot(Zax) / Math.Max(1e-9, (Ct - O).Dot(Zax))));
            V3 eixo = O + (Ct - O) * f;
            return nr.Dot(c - eixo) >= 0 ? nr : nr * -1;
        }
    }

    /// <summary>Virola (anel vertical de tanque) ou segmento com ângulo de abertura: faces retangulares planas.</summary>
    public sealed class VirolaGeo : Facetado
    {
        public V3 O, Eixo;
        public double Dev;   // comprimento desenvolvido na linha média (mm)

        public VirolaGeo(V3 o, V3 eixo, double d, double alt, double angGraus, double ang0Graus, double e, int ndiv, string rf)
            : this(o, Ref3.DeZ(eixo), d, alt, angGraus, ang0Graus, e, ndiv, rf) { }
        public VirolaGeo(V3 o, Ref3 f, double d, double alt, double angGraus, double ang0Graus, double e, int ndiv, string rf) : this(o, f, d, alt, angGraus, ang0Graus, e, ndiv, rf, 0) { }
        /// <param name="desloc">desloca a face de referência (z=0 da chapa) em relação à linha média (mm, + para fora)</param>
        public VirolaGeo(V3 o, Ref3 f, double d, double alt, double angGraus, double ang0Graus, double e, int ndiv, string rf, double desloc)
        {
            O = o; Eixo = f.Z;
            double sw = Math.Min(360, angGraus) * Math.PI / 180, a0 = ang0Graus * Math.PI / 180;
            int m = Math.Max(2, (int)Math.Round(ndiv * sw / (2 * Math.PI)));
            double rm = LinhaMedia.Medio(d, e, rf) / 2, r = (rm + desloc) * FatorPerimetro(sw / m);
            Dev = rm * sw;
            V3 ux = f.X, uy = f.Y;
            V3 P(int k) { double a = a0 + sw * k / m; return o + ux * (r * Math.Cos(a)) + uy * (r * Math.Sin(a)); }
            for (int k = 0; k < m; k++)
            {
                V3 b0 = P(k), b1 = P(k + 1);
                Tri.Add(new[] { b0, b1, b1 + Eixo * alt, b0 + Eixo * alt });
                if (k + 1 < m) Aresta.Add(new[] { b1, b1 + Eixo * alt });
            }
        }

        public override V3 Normal(V3[] f)
        {
            V3 nr = (f[1] - f[0]).Cross(f[3] - f[0]).Unit;
            V3 c = (f[0] + f[1]) * 0.5 - O;
            V3 rad = c - Eixo * c.Dot(Eixo);
            return nr.Dot(rad) >= 0 ? nr : nr * -1;
        }
    }

    /// <summary>Perfil dobrado reto (U, L, Z, calha, saia): faces retangulares ao longo de Y local; "perfil" = "lado,ângulo,lado,...".</summary>
    public sealed class PerfilGeo : Facetado
    {
        readonly V3 eixoY;
        /// <param name="perfil">comprimentos (mm) e ângulos de dobra (graus, + vira para +Z local) alternados, ex.: "50,90,200,90,50"</param>
        public PerfilGeo(V3 o, Ref3 f, string perfil, double comp, double e, string rf) : this(o, f, perfil, comp, e, rf, 0) { }
        /// <param name="desloc">desloca a linha de referência (face z=0 da chapa) em relação à linha média, ao longo da normal das faces</param>
        public PerfilGeo(V3 o, Ref3 f, string perfil, double comp, double e, string rf, double desloc)
        {
            var v = perfil.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToList();
            if (v.Count % 2 == 0 || v.Count < 1) throw new ArgumentException("perfil: lado,ângulo,lado,... (nº ímpar de valores)");
            int nl = v.Count / 2 + 1; eixoY = f.Y;
            // linha média: cota externa/interna perde/ganha e/2 em cada ponta dobrada (exato em 90°) - lados e direções pela regra
            // partilhada com o Revit (PAGold.Comum.LinhaMedia, 28/10/2026; mesma conta, mesma ordem)
            var lados = LinhaMedia.LadosPerfil(v, e, rf); var ang = LinhaMedia.DirecoesPerfil(v);
            // linha média (cantos vivos) e depois a paralela deslocada: vértices pela interseção das retas deslocadas
            var pts = new List<V3> { o }; var dirs = new List<V3>();
            for (int i = 0; i < nl; i++)
            {
                V3 u = f.L(new V3(Math.Cos(ang[i]), 0, Math.Sin(ang[i]))); dirs.Add(u);
                pts.Add(pts[pts.Count - 1] + u * lados[i]);
            }
            if (Math.Abs(desloc) > 1e-9)
            {
                V3 Nrm(V3 u) => u.Cross(f.Y).Unit;
                var q = new List<V3>();
                for (int i = 0; i <= nl; i++)
                {
                    if (i == 0) { q.Add(pts[0] + Nrm(dirs[0]) * desloc); continue; }
                    if (i == nl) { q.Add(pts[nl] + Nrm(dirs[nl - 1]) * desloc); continue; }
                    V3 n1 = Nrm(dirs[i - 1]), n2 = Nrm(dirs[i]), b = (n1 + n2).Unit;          // bissetriz
                    q.Add(pts[i] + b * (desloc / Math.Max(0.2, b.Dot(n1))));
                }
                pts = q;
            }
            for (int i = 0; i < nl; i++)
            {
                V3 p = pts[i], qq = pts[i + 1];
                Tri.Add(new[] { p, qq, qq + f.Y * comp, p + f.Y * comp });
                if (i > 0) Aresta.Add(new[] { p, p + f.Y * comp });
            }
        }
        public override V3 Normal(V3[] t) => (t[1] - t[0]).Unit.Cross(eixoY).Unit;   // sempre do mesmo lado da chapa
    }
}
