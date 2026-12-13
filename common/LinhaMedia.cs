// =====================================================================================
// LinhaMedia.cs - regras partilhadas AS RM x RVT RM (Plugins/Comum, 28/10/2026): medidas na linha média (fibra média) da chapa.
//   Ø (ou lado de retângulo) médio pela referência e poligonal média do perfil dobrado. Antes havia uma cópia em cada plugin
//   (AS Facetado.Medio / Loft.Itens.Lr / PerfilGeo; Revit Chapas.Medio / Chapas.Geometria.Lr / FurosSerie.PerfilPontos), iguais
//   bit a bit (test-regras-duplicadas.ps1). A aritmética e a ordem das operações são as mesmas das cópias: o resultado não muda.
//   O Python do fluxo (gerar_folhas_planificacao.py, medio()) tem a sua cópia; o test-regras-duplicadas confere que segue igual.
//   28/10/2026 (decisão do usuário): RefConhecida - as referências aceitas no plano Revit -> AS (o AS e o Python recusam outro
//   texto; o Revit confere o PAG_Ref ao exportar). O Medio continua tratando outro texto como "medio" (o desenho do Revit não muda).
// =====================================================================================
using System;
using System.Collections.Generic;

namespace PAGold.Comum
{
    internal static class LinhaMedia
    {
        /// <summary>Medida na linha média a partir da medida pela referência: "interno" + e, "externo" - e, qualquer outro texto
        /// ("medio") = a própria medida. Vale para o Ø (cone, virola, gomos, boca de lobo, transição) e para o lado do retângulo
        /// (transição/tremonha): a face fica a e/2 da linha média dos dois lados.</summary>
        public static double Medio(double d, double e, string rf) =>
            rf == "interno" ? d + e : rf == "externo" ? d - e : d;

        /// <summary>28/10/2026 (decisão do usuário): as únicas referências aceitas no plano Revit -> AS, exatamente assim (minúsculas,
        /// sem acento, sem espaços): "medio", "externo" e "interno". Outro texto ("Externo", "médio", "ext") é recusado: o AS não cria
        /// a chapa (PlanoChapa), o Python reprova a marca (gerar_folhas_planificacao.py, com a sua cópia REFS) e o Revit deixa a chapa
        /// fora da exportação (Exportacao.ConfereRef, depois de passar o PAG_Ref para minúsculas, como o plano grava). Antes valia
        /// "medio" sem aviso, como no Medio acima, que continua igual.</summary>
        public static bool RefConhecida(string rf) => rf == "medio" || rf == "externo" || rf == "interno";

        /// <summary>Lados do perfil dobrado na linha média; v = lado, ângulo, lado, ... (mm e graus, nº ímpar de valores). Cota
        /// externa/interna perde/ganha e/2 em cada ponta dobrada (exato em 90°).</summary>
        public static double[] LadosPerfil(IList<double> v, double e, string rf)
        {
            int nl = v.Count / 2 + 1;
            var lados = new double[nl];
            for (int i = 0; i < nl; i++)
            {
                int dobras = (i > 0 ? 1 : 0) + (i < nl - 1 ? 1 : 0);
                lados[i] = v[2 * i] + (rf == "externo" ? -1 : rf == "interno" ? 1 : 0) * dobras * e / 2;
            }
            return lados;
        }

        /// <summary>Direção de cada lado (rad, no plano XZ local a partir de +X): soma dos ângulos de dobra até ele (+ vira para +Z).</summary>
        public static double[] DirecoesPerfil(IList<double> v)
        {
            int nl = v.Count / 2 + 1;
            var dir = new double[nl]; double a = 0;
            for (int i = 0; i < nl; i++)
            {
                if (i > 0) a += v[2 * i - 1] * Math.PI / 180;
                dir[i] = a;
            }
            return dir;
        }

        /// <summary>Poligonal média do perfil no plano XZ local (mm): (0, 0) e o fim de cada lado. O AS monta a mesma poligonal em 3D
        /// (PerfilGeo, com LadosPerfil e DirecoesPerfil); o Revit desenha e fura com estes pontos.</summary>
        public static List<double[]> PontosPerfil(IList<double> v, double e, string rf)
        {
            var lados = LadosPerfil(v, e, rf); var dir = DirecoesPerfil(v);
            var pts = new List<double[]> { new[] { 0.0, 0.0 } };
            for (int i = 0; i < lados.Length; i++)
            {
                var p = pts[pts.Count - 1];
                pts.Add(new[] { p[0] + Math.Cos(dir[i]) * lados[i], p[1] + Math.Sin(dir[i]) * lados[i] });
            }
            return pts;
        }
    }
}
