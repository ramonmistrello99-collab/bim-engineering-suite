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

        // ---------- famílias (22/10/2026: uma por forma, só com os parâmetros que a forma usa) ----------
        public const string PREFIXO_FAMILIA = "PAG_Chapa_";
        public static string PastaFamilias => Path.Combine(Path.GetDirectoryName(Rfa), "Chapas");
        public static bool EhFamiliaChapa(string nome) => nome != null && nome.StartsWith(PREFIXO_FAMILIA);
        /// <summary>Família, PAG_Chapa_Tipo, parâmetros próprios e tipos ("PAG_X=valor;..." em mm / graus).</summary>
        public static readonly (string familia, string tipo, string[] pars, (string nome, string valores)[] tipos)[] Formas_ =
        {
            ("PAG_Chapa_Cone", "cone", new[] { "PAG_D1", "PAG_D2", "PAG_H", "PAG_X1", "PAG_Y1", "PAG_Inclinacao", "PAG_NDiv" },
                new[] { ("070 Tronco de cone excêntrico", "PAG_D1=1000;PAG_D2=500;PAG_H=875;PAG_X1=200;PAG_Y1=100;PAG_Inclinacao=10;PAG_Espessura=12.7;PAG_NDiv=16") }),
            ("PAG_Chapa_Virola", "anel", new[] { "PAG_Diametro", "PAG_Altura", "PAG_Abertura", "PAG_Ang0", "PAG_NDiv" },
                new[] { ("Virola (anel vertical)", "PAG_Diametro=3000;PAG_Altura=1500;PAG_Abertura=360;PAG_NDiv=64"),
                        ("Semi-anel vertical", "PAG_Diametro=2000;PAG_Altura=800;PAG_Abertura=120;PAG_NDiv=64") }),
            ("PAG_Chapa_Anel_Plano", "anel_plano", new[] { "PAG_De", "PAG_Di", "PAG_Abertura", "PAG_Ang0" },
                new[] { ("Anel plano", "PAG_De=3000;PAG_Di=2600;PAG_Abertura=360"), ("Semi-anel plano", "PAG_De=3000;PAG_Di=2600;PAG_Abertura=180"),
                        ("Disco / fundo plano", "PAG_De=1000;PAG_Di=0;PAG_Abertura=360") }),
            ("PAG_Chapa_Transicao", "transicao", new[] { "PAG_A", "PAG_B", "PAG_Diametro", "PAG_H", "PAG_X1", "PAG_Y1", "PAG_Inclinacao", "PAG_NDiv" },
                new[] { ("Transição retangular-redonda", "PAG_A=1000;PAG_B=800;PAG_Diametro=500;PAG_H=800;PAG_NDiv=4") }),
            ("PAG_Chapa_Tremonha", "tremonha", new[] { "PAG_A", "PAG_B", "PAG_A2", "PAG_B2", "PAG_H", "PAG_X1", "PAG_Y1" },
                new[] { ("Tremonha / moega", "PAG_A=1200;PAG_B=800;PAG_A2=400;PAG_B2=300;PAG_H=700") }),
            ("PAG_Chapa_Cilindro_Corte", "cilindro_corte", new[] { "PAG_Diametro", "PAG_Altura", "PAG_Ang1", "PAG_Ang2", "PAG_NDiv" },
                new[] { ("Cilindro com corte inclinado", "PAG_Diametro=500;PAG_Altura=600;PAG_Ang1=0;PAG_Ang2=30;PAG_NDiv=48") }),
            ("PAG_Chapa_Curva_Gomos", "curva_gomos", new[] { "PAG_Diametro", "PAG_Raio", "PAG_Abertura", "PAG_NGomos", "PAG_NDiv" },
                new[] { ("Curva de gomos", "PAG_Diametro=400;PAG_Raio=600;PAG_Abertura=90;PAG_NGomos=5;PAG_NDiv=48") }),
            ("PAG_Chapa_Boca_Lobo", "boca_lobo", new[] { "PAG_Diametro", "PAG_D_Principal", "PAG_Altura", "PAG_Ang1", "PAG_Excentricidade", "PAG_Comprimento", "PAG_NDiv" },
                new[] { ("Boca de lobo / derivação", "PAG_Diametro=300;PAG_D_Principal=800;PAG_Altura=900;PAG_Ang1=90;PAG_Excentricidade=0;PAG_Comprimento=1000;PAG_NDiv=48") }),
            ("PAG_Chapa_Perfil", "perfil", new[] { "PAG_Perfil", "PAG_Comprimento" },
                new[] { ("Perfil dobrado (U, L, Z, calha)", "PAG_Perfil=50,90,200,90,50;PAG_Comprimento=1000;PAG_Ref=externo") }),
        };
        public static string RfaDe(string familia) => Path.Combine(PastaFamilias, familia + ".rfa");

        /// <summary>Cria o .rfa de uma forma pelo modelo genérico métrico (baseado em plano de trabalho): comuns + parâmetros da forma + tipos.</summary>
        public static void CriaFamilia(Autodesk.Revit.ApplicationServices.Application app, int forma)
        {
            if (!File.Exists(Modelo)) throw new FileNotFoundException("modelo de família não encontrado", Modelo);
            var fz = Formas_[forma]; string rfa = RfaDe(fz.familia);
            Document fd = app.NewFamilyDocument(Modelo);
            try
            {
                using (var t = new Transaction(fd, "PAG - família de chapas"))
                {
                    t.Start();
                    fd.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_WORK_PLANE_BASED)?.Set(1);
                    // o modelo genérico vem com "Sempre vertical" = Sim: no plano vertical a peça ficava deitada (Z para cima) - teste 21/10/2026
                    fd.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_ALWAYS_VERTICAL)?.Set(0);
                    var fm = fd.FamilyManager;
                    var pars = new Dictionary<string, FamilyParameter>();
                    void P(string n, ForgeTypeId spec, bool inst = true, ForgeTypeId grupo = null) => pars[n] = fm.AddParameter(n, grupo ?? GroupTypeId.Geometry, spec, inst);
                    P("PAG_Chapa_Tipo", SpecTypeId.String.Text, false, GroupTypeId.IdentityData);
                    P("PAG_Item", SpecTypeId.String.Text, true, GroupTypeId.IdentityData);
                    P("PAG_Material", SpecTypeId.String.Text, true, GroupTypeId.Materials);
                    P("PAG_Ref", SpecTypeId.String.Text); P("PAG_Espessura", SpecTypeId.Length);
                    P("PAG_Furos", SpecTypeId.String.Text, true, GroupTypeId.Constraints);
                P("PAG_FurosSerie", SpecTypeId.String.Text, true, GroupTypeId.Constraints);   // 26/10/2026 (VERSAO 7): séries de furos (botão Furos em série), esquema PAGFS1 - RM_FurosSerie.cs
                    P("PAG_Versao", SpecTypeId.Int.Integer, false, GroupTypeId.IdentityData);   // versão da família: projeto com versão menor recarrega ao abrir   // furos de tubos (botão Furo na chapa): "x0,y0,z0,x1,y1,z1,diam;..." mm, eixos da instância
                    foreach (var n in fz.pars)
                        P(n, n == "PAG_NDiv" || n == "PAG_NGomos" ? SpecTypeId.Int.Integer : n == "PAG_Perfil" ? SpecTypeId.String.Text
                           : n == "PAG_Inclinacao" || n == "PAG_Abertura" || n == "PAG_Ang0" || n == "PAG_Ang1" || n == "PAG_Ang2" ? SpecTypeId.Angle : SpecTypeId.Length);

                    // cruz de 200 mm na origem (X, Y e Z) para achar/selecionar a instância; a chapa é o DirectShape
                    double c = 100 / PE;
                    var spXY = SketchPlane.Create(fd, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero));
                    var spXZ = SketchPlane.Create(fd, Plane.CreateByNormalAndOrigin(XYZ.BasisY, XYZ.Zero));
                    fd.FamilyCreate.NewModelCurve(Line.CreateBound(new XYZ(-c, 0, 0), new XYZ(c, 0, 0)), spXY);
                    fd.FamilyCreate.NewModelCurve(Line.CreateBound(new XYZ(0, -c, 0), new XYZ(0, c, 0)), spXY);
                    fd.FamilyCreate.NewModelCurve(Line.CreateBound(XYZ.Zero, new XYZ(0, 0, 2 * c)), spXZ);

                    void Valor(string n, string v)
                    {
                        if (!pars.TryGetValue(n, out var p)) return;
                        if (p.StorageType == StorageType.String) fm.Set(p, v);
                        else if (p.StorageType == StorageType.Integer) fm.Set(p, int.Parse(v, CI));
                        else { double d = double.Parse(v, CI); fm.Set(p, p.Definition.GetDataType() == SpecTypeId.Angle ? d * Math.PI / 180 : d / PE); }
                    }
                    foreach (var (nome, valores) in fz.tipos)
                    {
                        fm.NewType(nome);
                        Valor("PAG_Chapa_Tipo", fz.tipo); Valor("PAG_Item", ""); Valor("PAG_Material", "ASTMA36"); Valor("PAG_Ref", "externo");   // 23/10/2026: diâmetros e lados pela face EXTERNA (pedido do usuário)
                        Valor("PAG_Versao", VERSAO.ToString(CI)); Valor("PAG_Espessura", "6.35");
                        foreach (var n in fz.pars) if (pars[n].StorageType == StorageType.Double) Valor(n, "0");
                        foreach (var kv in valores.Split(';')) { int k = kv.IndexOf('='); Valor(kv.Substring(0, k), kv.Substring(k + 1)); }
                    }
                    t.Commit();
                }
                Directory.CreateDirectory(Path.GetDirectoryName(rfa));
                fd.SaveAs(rfa, new SaveAsOptions { OverwriteExistingFile = true });
                File.WriteAllText(rfa + ".versao", VERSAO.ToString(CI));
            }
            finally { fd.Close(false); }
        }
    }

    /// <summary>Recarga das famílias de chapas sobrescrevendo os valores dos TIPOS (padrões novos); os valores das instâncias ficam.</summary>
    public class OpcoesCargaChapas : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool emUso, out bool sobrescrever) { sobrescrever = true; return true; }
        public bool OnSharedFamilyFound(Family f, bool emUso, out FamilySource origem, out bool sobrescrever) { origem = FamilySource.Family; sobrescrever = true; return true; }
    }

    /// <summary>23/10/2026: projeto aberto com famílias PAG_Chapa_* de versão antiga (PAG_Versao &lt; VERSAO) recarrega as famílias
    /// atualizadas da pasta Plugins sozinho (no Idling seguinte, com o documento ativo) e refaz as formas. Valores das instâncias ficam.</summary>
    static class ChapasAtualizaFamilias
    {
        static readonly HashSet<string> pendentes = new HashSet<string>();
        static string Chave(Document d) => d.PathName + "|" + d.Title;
        public static void AoAbrir(object sender, Autodesk.Revit.DB.Events.DocumentOpenedEventArgs e)
        { try { var d = e.Document; if (d != null && !d.IsFamilyDocument) pendentes.Add(Chave(d)); } catch { } }
        public static void AoOcioso(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs e)
        {
            if (pendentes.Count == 0) return;
            var uiapp = sender as UIApplication; var d = uiapp?.ActiveUIDocument?.Document;
            if (d == null || !pendentes.Remove(Chave(d))) return;
            try
            {
                if (d.IsReadOnly || d.IsLinked) return;
                var velhas = new FilteredElementCollector(d).OfClass(typeof(Family)).Cast<Family>()
                    .Where(f => Chapas.Formas_.Any(fz => fz.familia == f.Name))
                    .Where(f => f.GetFamilySymbolIds().Select(id => d.GetElement(id) as FamilySymbol)
                        .Any(s => (s?.LookupParameter("PAG_Versao")?.AsInteger() ?? 0) < Chapas.VERSAO)).Select(f => f.Name).ToList();
                if (velhas.Count == 0) return;
                // 29/10/2026 (decisão do usuário, ensaio R-A6): antes recarregava sozinho e o projeto ficava alterado só por abrir; agora
                // pergunta e, sem o Sim, não faz nada (nem recria o .rfa nem abre transação). Não repete a pergunta neste projeto até reabri-lo.
                if (!Ui.Pergunta("Famílias de chapas", Mensagens.PerguntaFamiliasAntigas(velhas, Chapas.VERSAO))) return;
                var log = new List<string>(); PagSemAvisos av;
                // .rfa desatualizado: recria antes da transação (outro documento)
                for (int k = 0; k < Chapas.Formas_.Length; k++) if (velhas.Contains(Chapas.Formas_[k].familia) && !Chapas.RfaEmDia(Chapas.RfaDe(Chapas.Formas_[k].familia))) Chapas.CriaFamilia(uiapp.Application, k);
                using (var t = new Transaction(d, "PAG - atualizar famílias de chapas"))
                {
                    t.Start();
                    av = Nucleo.SemAvisos(t);
                    for (int k = 0; k < Chapas.Formas_.Length; k++)
                    {
                        var fz = Chapas.Formas_[k]; if (!velhas.Contains(fz.familia)) continue;
                        string rfa = Chapas.RfaDe(fz.familia);
                        if (d.LoadFamily(rfa, new OpcoesCargaChapas(), out Family _)) log.Add(fz.familia);
                    }
                    foreach (var fi in Chapas.Todas(d)) { try { Chapas.Atualiza(d, fi); DiagnosticoRevit.Resolvido(d, fi); } catch (Exception ex) { DiagnosticoRevit.Falha(d, fi, "atualizar a chapa", ex); } }
                    t.Commit();
                }
                if (log.Count > 0) Ui.Aviso("Famílias de chapas", "Famílias de chapas atualizadas para a versão " + Chapas.VERSAO + ":\n" + string.Join("\n", log)
                    + "\n\nAs peças já colocadas mantêm os valores delas (inclusive PAG_Ref)."
                    + (av.Avisos.Count > 0 ? "\n\n" + string.Join("\n", Mensagens.AvisosRevit(av.Avisos)) : ""));
            }
            catch (Exception ex) { DiagnosticoRevit.Falha(d, null, "carregar as famílias de chapas", ex); }
        }
    }
}
