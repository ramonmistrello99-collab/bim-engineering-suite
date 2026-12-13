using System;
using System.Collections.Generic;
using System.Linq;
using RMV1.Materials;
namespace RMV1
{
    public static class ModelGeometry
    {
        // AS code 2 is exact weight; code 3 uses the fast body represented by Volume.
        // Verify units with like representations, then retain the native exact mass.
        public static double? BeamMassKg(double exactGrams,double fastGrams,double volumeMm3,double density)
        {
            if(!double.IsFinite(exactGrams)||exactGrams<=0||!double.IsFinite(fastGrams)||fastGrams<=0||
               !double.IsFinite(volumeMm3)||volumeMm3<=0||!double.IsFinite(density)||density<=0.0000001||density>=0.0001)return null;
            double volumeKg=volumeMm3*density,fastKg=fastGrams/1000;
            if(!double.IsFinite(volumeKg)||Math.Abs(volumeKg-fastKg)>Math.Max(0.002,volumeKg*0.02))return null;
            return exactGrams/1000;
        }
        // 30/10/2026 (tanque, ITEM 1000 = 3 cantoneiras curvas "MASSA PENDENTE"): numa viga CURVA o peso exato do AS (código 2) e o do corpo
        // rápido (código 3) divergem (medido: exato 10,605 kg x volume*densidade 10,876 kg = 2,5 %, acima dos 2 % de BeamMassKg), e a lista
        // ficava sem massa e travava a emissão. Para viga curva a massa continua sendo a NATIVA EXATA (código 2, nunca um valor inventado);
        // o volume*densidade só confere a ordem de grandeza (5 %), o que ainda barra erro de unidade (gramas x quilos) e peso zerado.
        // 04/11/2026 (alça da tampa = poliviga RB 3/8 em U, 276,4 mm desenvolvidos, inox 8E-6; ensaio limpo45): o AS deu exato 157,559 g = rápido
        // 157,559 g (= 71,26 mm2 x 276,4 mm x 8E-6, a conta física), mas Volume x densidade = 0,1388 kg (12 % abaixo: o Volume da poliviga curta
        // não é o do corpo). Então: se os DOIS pesos nativos (exato e rápido) concordam em 2 %, o exato vale com o volume na mesma ordem (20 %),
        // o que ainda barra unidade errada (1000x) e peso zero. Sem o peso rápido (NaN) vale só a regra dos 5 %.
        public const double BentNativeAgree=0.02,BentVolumeOrder=0.20;
        public static double? BentBeamMassKg(double exactGrams,double volumeMm3,double density)=>BentBeamMassKg(exactGrams,double.NaN,volumeMm3,density);
        public static double? BentBeamMassKg(double exactGrams,double fastGrams,double volumeMm3,double density)
        {
            if(!double.IsFinite(exactGrams)||exactGrams<=0||!double.IsFinite(volumeMm3)||volumeMm3<=0||!double.IsFinite(density)||density<=0.0000001||density>=0.0001)return null;
            double volumeKg=volumeMm3*density,exactKg=exactGrams/1000;
            if(!double.IsFinite(volumeKg))return null;
            if(Math.Abs(volumeKg-exactKg)<=Math.Max(0.002,volumeKg*0.05))return exactKg;
            bool agree=double.IsFinite(fastGrams)&&fastGrams>0&&Math.Abs(fastGrams-exactGrams)<=exactGrams*BentNativeAgree;
            if(agree&&Math.Abs(volumeKg-exactKg)<=Math.Max(0.002,volumeKg*BentVolumeOrder))return exactKg;
            return null;
        }
        // Chapa com furos de parafuso (30/10/2026, ensaio limpo19): ao ligar um parafuso à chapa a massa nativa EXATA (código 2, já sem o furo) passa a ser
        // menor que volume*densidade (corpo rápido, sem o furo) por mais de 2 % em chapa pequena (125x120x4,8 com furo Ø19+folga = 2,3 %), e a lista ficava sem massa
        // ("massa nativa não disponível em ITEM 1005") e travava a emissão. Aceita a massa EXATA também quando a diferença cabe nos furos ligados: o exato só pode
        // ser MENOR que o rápido, no máximo 15 % dele e no máximo (furos x área de Ø40 x espessura x densidade). Sem furo ligado vale só a regra dos 2 %.
        public static double? PlateMassKg(double? exactKg,double volumeMm3,double density,int connectedHoles,double thicknessMm)
        {
            if(!exactKg.HasValue||!double.IsFinite(exactKg.Value)||exactKg.Value<=0||!double.IsFinite(volumeMm3)||volumeMm3<=0||!double.IsFinite(density)||density<=0.0000001||density>=0.0001)return null;
            double volumeKg=volumeMm3*density,diff=volumeKg-exactKg.Value;
            if(Math.Abs(diff)<=Math.Max(0.002,volumeKg*0.02))return exactKg;
            if(connectedHoles>0&&diff>0&&thicknessMm>0)
            {
                double holesKg=connectedHoles*Math.PI/4*40*40*thicknessMm*density;
                if(diff<=Math.Min(volumeKg*0.15,holesKg))return exactKg;
            }
            return null;
        }
        // Native infinite construction beams have no usable fabrication length.
        // Reject them before numbering/drawing; never substitute an invented length.
        public static List<string> Issues(IEnumerable<MaterialInstance> inventory,IEnumerable<string> scope)
        {
            var handles=new HashSet<string>(scope,StringComparer.OrdinalIgnoreCase);
            return inventory.Where(p=>handles.Contains(p.Handle)&&p.Kind=="viga"&&
                (!p.LengthMm.HasValue||!double.IsFinite(p.LengthMm.Value)||p.LengthMm.Value<=0||p.LengthMm.Value>=1E15))
                .Select(p=>"ITEM "+p.Item+" (handle "+p.Handle+", "+p.NativeProfile+"): viga sem comprimento finito de fabricação. Defina os extremos no AS antes de gerar; a geometria foi preservada.")
                .ToList();
        }
    }
}
