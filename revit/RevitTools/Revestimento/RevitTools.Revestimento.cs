// R-REVESTIMENTO (11/12/2026, moega 100): painel "Caldeiraria" do RVT RM 1.1
//   "Chapa Steel da face"        - face plana de qualquer elemento (modelo no local, família...) -> chapa NATIVA do Revit Steel com o
//                                  contorno exato da face e a espessura medida até a face oposta (para dentro do elemento).
//   "Revestimento de desgaste"   - face de uma chapa do Revit Steel -> placas de revestimento (chapas Steel) distribuídas por
//                                  RM_Revestimento (395/195, desencontradas, recortadas no contorno) + parafusos nativos do Revit Steel
//                                  ligando cada placa à chapa. Rodar de novo na mesma face substitui o revestimento anterior.
// API do Revit Steel (Advance Steel dentro do Revit) por reflexão, como nos códigos do PRJ0001 e nos ensaios 01..03 da moega 100
// (Automação\Revit\Codigos_executados\2026-12-11_*): Plate(Plane, Point3d[], espessura), FinitRectScrewBoltPattern + Connect,
// FabricationTransaction(doc, false, nome, true) dentro da Transaction do Revit.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace PAGold.RevitTools
{
    /// <summary>Acesso ao Revit Steel por reflexão (sem referência de compilação às DLLs do Advance Steel). Coordenadas do AS em mm.</summary>
    static class SteelApi
    {
        static Type T(string n) { foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) { var t = a.GetType(n, false); if (t != null) return t; } return null; }
        static Type tPlate, tFT, tP, tV, tPl, tFO, tBP, tSU;
        public static bool Carrega()
        {
            tPlate = T("Autodesk.AdvanceSteel.Modelling.Plate"); tFT = T("Autodesk.SteelConnectionsDB.FabricationTransaction");
            tP = T("Autodesk.AdvanceSteel.Geometry.Point3d"); tV = T("Autodesk.AdvanceSteel.Geometry.Vector3d");
            tPl = T("Autodesk.AdvanceSteel.Geometry.Plane"); tFO = T("Autodesk.AdvanceSteel.CADAccess.FilerObject");
            tBP = T("Autodesk.AdvanceSteel.Modelling.FinitRectScrewBoltPattern"); tSU = T("Autodesk.AdvanceSteelLink.Application.Utils.SteelUtils");
            return tPlate != null && tFT != null && tP != null && tV != null && tPl != null && tFO != null && tBP != null && tSU != null;
        }
        static object P3(XYZ p) => Activator.CreateInstance(tP, p.X * Nucleo.PE, p.Y * Nucleo.PE, p.Z * Nucleo.PE);
        static object V3(XYZ v) => Activator.CreateInstance(tV, v.X, v.Y, v.Z);
        static double D(object o, string p) => Convert.ToDouble(o.GetType().GetProperty(p).GetValue(o));

        public static object Abre(Document doc, string nome) => Activator.CreateInstance(tFT, doc, false, nome, true);
        public static void Fecha(object ft) => tFT.GetMethod("Commit").Invoke(ft, null);
        public static void Cancela(object ft) { try { tFT.GetMethod("CancelTransaction").Invoke(ft, null); } catch { } }

        /// <summary>Chapa do elemento Revit (null se não for chapa do Revit Steel).</summary>
        public static object ChapaDe(Document doc, Element e)
        {
            try { var fo = tSU.GetMethod("GetFilerObject", new[] { typeof(Document), typeof(Reference) }).Invoke(null, new object[] { doc, new Reference(e) }); return fo != null && tPlate.IsInstanceOfType(fo) ? fo : null; }
            catch { return null; }
        }
        /// <summary>Face da chapa do Revit Steel lida do próprio objeto do Steel (contorno base + plano de cima/baixo), do lado do ponto
        /// clicado. Numa sessão recém-aberta a chapa Steel não devolve geometria ao Revit nem com a vista (ensaio 17, 11/12/2026).
        /// null = não é chapa do Revit Steel.</summary>
        public static FacePlana FaceDe(Document doc, Element e, XYZ ponto)
        {
            using (var t = new Transaction(doc, "RVT RM - ler chapa"))
            {
                t.Start(); var ft = Abre(doc, "ler chapa");
                try
                {
                    var pl = ChapaDe(doc, e); if (pl == null) return null;
                    var m = tPlate.GetMethods().First(x => x.Name == "GetBaseContourPolygon" && x.GetParameters().Length == 2 && x.GetParameters()[1].ParameterType.GetElementType() == tP.MakeArrayType());
                    var a = new object[] { 0.0, null }; m.Invoke(pl, a);
                    var base0 = ((Array)a[1]).Cast<object>().Select(q => new XYZ(D(q, "x"), D(q, "y"), D(q, "z")) / Nucleo.PE).ToList();
                    XYZ Pt(object q) => new XYZ(D(q, "x"), D(q, "y"), D(q, "z"));
                    // o lado clicado: o plano (de cima ou de baixo) para onde o ponto está mais "à frente"
                    var lados = new[] { "UpperPlane", "LowerPlane" }.Select(nm => tPlate.GetProperty(nm).GetValue(pl))
                        .Select(x => (o: Pt(tPl.GetProperty("Origin").GetValue(x)) / Nucleo.PE, n: Pt(tPl.GetProperty("Normal").GetValue(x)).Normalize())).ToList();
                    var lado = lados.OrderByDescending(l => (ponto - l.o).DotProduct(l.n)).First();
                    var pts = base0.Select(q => q - lado.n * (q - lado.o).DotProduct(lado.n)).ToList();
                    if (pts.Count < 3) return null;
                    return new FacePlana { Elemento = e, N = lado.n, Contorno = pts, Org = pts.Aggregate(XYZ.Zero, (s1, b) => s1 + b) / pts.Count, EspMm = Convert.ToDouble(tPlate.GetProperty("Thickness").GetValue(pl)), Lacos = 1 };
                }
                finally { Cancela(ft); t.RollBack(); }
            }
        }

        /// <summary>Chapa plana com o contorno dado (pés, mundo), espessura em mm, toda do lado +n (paraFora) ou -n do plano da face.
        /// O lado é conferido pelos planos de cima/baixo da própria chapa depois de gravada (o Portioning do AS não diz o lado).</summary>
        public static object Chapa(IList<XYZ> pts, XYZ org, XYZ ex, XYZ ey, double espMm, bool paraFora)
        {
            var arr = Array.CreateInstance(tP, pts.Count); for (int i = 0; i < pts.Count; i++) arr.SetValue(P3(pts[i]), i);
            var p = Activator.CreateInstance(tPlate, Activator.CreateInstance(tPl, P3(org), V3(ex), V3(ey)), arr, espMm);
            tPlate.GetProperty("Portioning").SetValue(p, 0.0);
            tPlate.GetMethod("WriteToDb", Type.EmptyTypes).Invoke(p, null);
            if (Meio(p, org, ex.CrossProduct(ey)) > 0 != paraFora) tPlate.GetProperty("Portioning").SetValue(p, 1.0);
            return p;
        }
        /// <summary>Posição (mm, ao longo de n) do plano médio da chapa em relação a org.</summary>
        public static double Meio(object p, XYZ org, XYZ n)
        {
            var up = tPlate.GetProperty("UpperPlane").GetValue(p); var lo = tPlate.GetProperty("LowerPlane").GetValue(p);
            double S(object pl) { var o = tPl.GetProperty("Origin").GetValue(pl); return (D(o, "x") / Nucleo.PE - org.X) * n.X + (D(o, "y") / Nucleo.PE - org.Y) * n.Y + (D(o, "z") / Nucleo.PE - org.Z) * n.Z; }
            return (S(up) + S(lo)) / 2 * Nucleo.PE;
        }

        /// <summary>Padrão de parafusos nx x ny (passo dx, dy) ligando a placa à chapa; p1/p2 = furos dos cantos opostos. Devolve o
        /// erro ao gravar norma/classe/montagem (o banco do Revit Steel recusa nome que não tem) ou null.</summary>
        public static string Parafusos(object placa, object chapa, XYZ p1, XYZ p2, XYZ ex, XYZ ey, int nx, int ny, double dx, double dy, ConfigRev c)
        {
            var bp = Activator.CreateInstance(tBP, P3(p1), P3(p2), V3(ex), V3(ey));
            tBP.GetProperty("Nx").SetValue(bp, nx); tBP.GetProperty("Ny").SetValue(bp, ny);
            tBP.GetProperty("Dx").SetValue(bp, dx); tBP.GetProperty("Dy").SetValue(bp, dy);
            string erro = null;
            foreach (var kv in new[] { ("Standard", c.Norma), ("Grade", c.Classe), ("BoltAssembly", c.Montagem) })
                if (kv.Item2.Length > 0) try { tBP.GetProperty(kv.Item1).SetValue(bp, kv.Item2); } catch (Exception ex2) { erro = kv.Item1 + " \"" + kv.Item2 + "\": " + (ex2.InnerException ?? ex2).Message; }
            tBP.GetProperty("ScrewDiameter").SetValue(bp, c.Parafuso);
            tBP.GetProperty("BindingLengthAddition").SetValue(bp, c.RoscaExtra);
            // gravar ANTES de ligar: Connect num padrão fora do banco não liga nada e as chapas ficam sem furo (ensaios 10/11, 11/12/2026)
            tBP.GetMethod("WriteToDb", Type.EmptyTypes).Invoke(bp, null);
            var mCon = tBP.GetMethods().First(m => m.Name == "Connect" && m.GetParameters().Length == 2);
            var arr = Array.CreateInstance(tFO, 2); arr.SetValue(placa, 0); arr.SetValue(chapa, 1);
            mCon.Invoke(bp, new object[] { arr, Enum.Parse(mCon.GetParameters()[1].ParameterType, "kOnSite") });
            // furo como a placa original (PRJ0001, dono 11/12/2026): na placa (elemento 0) escareado Ø Furo com cabeça Ø Cabeca e o ângulo
            // dado (profundidade = o cone do Ø da cabeça ao Ø do furo); na chapa (elemento 1) furo passante Ø Furo
            try
            {
                var mGet = tBP.GetMethod("GetHoleDefinition"); var mSet = tBP.GetMethod("SetHoleDefinition");
                for (int i = 0; i < 2; i++)
                {
                    var hd = mGet.Invoke(bp, new object[] { i }); var th = hd.GetType();
                    th.GetProperty("ChangedByUser").SetValue(hd, 1);   // sem isso o furo escareado volta ao padrão do parafuso (ensaio 22)
                    th.GetProperty("HoleTolerance").SetValue(hd, c.Furo - c.Parafuso);
                    th.GetProperty("HoleDiameter")?.SetValue(hd, c.Furo);   // no escareado o Steel refaz a tolerância (1/16") ao gravar; o Ø dado fica (ensaio 23)
                    if (i == 0) { th.GetProperty("HeadDiameter").SetValue(hd, c.Cabeca); th.GetProperty("Alpha_e").SetValue(hd, c.Angulo); th.GetProperty("SunkDepth").SetValue(hd, (c.Cabeca - c.Furo) / 2 / Math.Tan(c.Angulo * Math.PI / 360)); }
                    mSet.Invoke(bp, new object[] { i, hd });
                }
            }
            catch (Exception ex3) { erro = erro ?? "furo (Ø" + c.Furo + ", cabeça Ø" + c.Cabeca + "): " + (ex3.InnerException ?? ex3).Message; }
            return erro;
        }
    }

    /// <summary>Faces já revestidas do modelo (uma por etiqueta PAGREV), para o encontro entre revestimentos (dono 11/12/2026).</summary>
    static class EncontrosRev
    {
        public sealed class Item { public string Etq; public FacePlana Fp; public XYZ U, V; public List<P2> Plano; public FaceRev R; }
        static string Com(Element e) => e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "";
        public static string Etq(Element e) { var s = Com(e); int i = s.IndexOf("PAGREV:"); return i < 0 ? null : s.Substring(i); }
        public static Item De(FacePlana fp, string etq)
        {
            fp.Eixos(out XYZ u, out XYZ v);
            var plano = fp.Contorno.Select(p => new P2((p - fp.Org).DotProduct(u) * Nucleo.PE, (p - fp.Org).DotProduct(v) * Nucleo.PE)).ToList();
            double[] A(XYZ x, double k) => new[] { x.X * k, x.Y * k, x.Z * k };
            return new Item { Etq = etq, Fp = fp, U = u, V = v, Plano = plano, R = new FaceRev { O = A(fp.Org, Nucleo.PE), U = A(u, 1), V = A(v, 1), N = A(fp.N, 1), Contorno = plano, Chave = etq } };
        }
        /// <summary>Lê a face de uma etiqueta "PAGREV:uid:nx,ny,nz" pelo Revit Steel; null se a chapa sumiu ou o Steel não devolveu.</summary>
        public static Item Le(Document doc, string etq)
        {
            var p = etq.Split(':'); var nn = p.Length == 3 ? p[2].Split(',') : new string[0];
            var b = p.Length == 3 ? doc.GetElement(p[1]) : null; if (b == null || nn.Length != 3) return null;
            var n = new XYZ(double.Parse(nn[0], Nucleo.CI), double.Parse(nn[1], Nucleo.CI), double.Parse(nn[2], Nucleo.CI)).Normalize();
            var fp = SteelApi.FaceDe(doc, b, n * 1e5);
            return fp == null || fp.N.DotProduct(n) < 0.99 ? null : De(fp, etq);
        }
        /// <summary>Todas as faces revestidas do modelo, menos a etiqueta 'exceto'.</summary>
        public static List<Item> DoModelo(Document doc, string exceto)
            => new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructConnectionPlates).WhereElementIsNotElementType().Select(Etq)
                .Where(x => x != null && x != exceto).Distinct().OrderBy(x => x, StringComparer.Ordinal).Select(x => Le(doc, x)).Where(x => x != null).ToList();
    }

    /// <summary>Face plana escolhida, em coordenadas do mundo, com o contorno externo e a espessura até a face paralela oposta.</summary>
    sealed class FacePlana
    {
        public Element Elemento; public XYZ N, Org; public List<XYZ> Contorno; public double EspMm; public int Lacos;
        public static FacePlana De(Document doc, Reference r)
        {
            var e = doc.GetElement(r); var alvo = r.GlobalPoint;
            var faces = new List<PlanarFace>();
            void Anda(GeometryElement ge) { if (ge == null) return; foreach (var go in ge) { if (go is Solid s && s.Volume > 1e-9) { foreach (Face f in s.Faces) if (f is PlanarFace pf) faces.Add(pf); } else if (go is GeometryInstance gi) Anda(gi.GetInstanceGeometry()); } }
            Anda(e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine }));
            // chapa do Revit Steel: get_Geometry sem vista = null; com a vista ativa vem o sólido (ensaio 08, 11/12/2026)
            if (faces.Count == 0 && doc.ActiveView != null) Anda(e.get_Geometry(new Options { View = doc.ActiveView }));
            // chapa do Revit Steel sem geometria no get_Geometry (visto no ensaio 01 de 11/12/2026): a face vem da própria referência
            if (faces.Count == 0 && !(e is FamilyInstance) && e.GetGeometryObjectFromReference(r) is PlanarFace pr0) faces.Add(pr0);
            // a face clicada = a face plana (em coordenadas do mundo) que contém o ponto do clique
            PlanarFace fc = null; double melhor = double.MaxValue;
            foreach (var f in faces) { var pr = f.Project(alvo); if (pr != null && pr.Distance < melhor) { melhor = pr.Distance; fc = f; } }
            if (fc == null || melhor > 0.01) return null;
            var laco = fc.GetEdgesAsCurveLoops().OrderByDescending(l => l.GetExactLength()).First();
            var pts = new List<XYZ>(); foreach (var cv in laco) { var t = cv.Tessellate(); for (int i = 0; i < t.Count - 1; i++) pts.Add(t[i]); }
            double esp = double.MaxValue;
            foreach (var o in faces) if (o.FaceNormal.DotProduct(fc.FaceNormal) < -0.999) { double d = (o.Origin - fc.Origin).DotProduct(fc.FaceNormal); if (d < -1e-6 && -d < esp) esp = -d; }
            return new FacePlana { Elemento = e, N = fc.FaceNormal, Contorno = pts, Org = pts.Aggregate(XYZ.Zero, (a, b) => a + b) / pts.Count, EspMm = esp == double.MaxValue ? 0 : esp * Nucleo.PE, Lacos = fc.GetEdgesAsCurveLoops().Count };
        }
        /// <summary>Eixos da face: u horizontal, v subindo a face (face horizontal: u = 1ª aresta).</summary>
        public void Eixos(out XYZ u, out XYZ v)
        {
            u = Math.Abs(N.Z) > 0.999 ? (Contorno[1] - Contorno[0]).Normalize() : XYZ.BasisZ.CrossProduct(N).Normalize();
            v = N.CrossProduct(u);
            if (v.Z < -1e-9) { u = -u; v = -v; }
        }
    }

    static class RevestimentoUi
    {
        public static string Arquivo => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RVT RM", "revestimento.txt");
        public static ConfigRev Ultima() { try { return ConfigRev.DeTexto(File.ReadAllText(Arquivo)); } catch { return new ConfigRev(); } }
        static readonly Dictionary<string, string> Rotulo = new Dictionary<string, string> {
            { "Grande", "Placa grande (mm)" }, { "Pequena", "Placa pequena (mm)" }, { "Espessura", "Espessura da placa (mm)" },
            { "Folga", "Folga entre placas (mm)" }, { "Borda", "Folga na borda da chapa (mm)" }, { "PassoFuro", "Distância entre furos (mm)" },
            { "MargemFuro", "Furo até a borda, mínimo (mm)" }, { "Parafuso", "Diâmetro do parafuso (mm; 3/4\" = 19,05)" },
            { "RoscaExtra", "Rosca a mais além da porca (mm)" }, { "AreaMin", "Sobra mínima que vira placa (mm²)" }, { "LarguraMin", "Recorte mais estreito que isso não existe (mm)" }, { "Furo", "Furo da placa e da chapa (mm)" }, { "Cabeca", "Cabeça escareada, Ø na face (mm)" }, { "Angulo", "Ângulo do escareado (°)" }, { "Norma", "Norma do parafuso (ASTM A325 CSK = escareado)" },
            { "Classe", "Classe do parafuso (vazio = padrão)" }, { "Montagem", "Montagem (MuS = porca + arruela, NaW)" }, { "Material", "Material das placas" } };

        /// <summary>Janela com os valores (últimos usados). null = cancelado.</summary>
        public static ConfigRev Pede(string comando)
        {
            var c = Ultima();
            using (var f = new System.Windows.Forms.Form { Text = Mensagens.TituloJanela(comando), FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen, AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi })
            {
                var caixas = new Dictionary<string, System.Windows.Forms.TextBox>(); int y = 12;
                foreach (var k in ConfigRev.Campos)
                {
                    f.Controls.Add(new System.Windows.Forms.Label { Text = Rotulo[k], Left = 12, Top = y + 3, Width = 300 });
                    var tb = new System.Windows.Forms.TextBox { Text = c.Le(k), Left = 318, Top = y, Width = 190 }; f.Controls.Add(tb); caixas[k] = tb; y += 28;
                }
                var ok = new System.Windows.Forms.Button { Text = "Gerar", Left = 318, Top = y + 6, Width = 90, DialogResult = System.Windows.Forms.DialogResult.OK };
                var no = new System.Windows.Forms.Button { Text = "Cancelar", Left = 418, Top = y + 6, Width = 90, DialogResult = System.Windows.Forms.DialogResult.Cancel };
                f.Controls.Add(ok); f.Controls.Add(no); f.AcceptButton = ok; f.CancelButton = no; f.ClientSize = new System.Drawing.Size(522, y + 44);
                while (true)
                {
                    if (f.ShowDialog() != System.Windows.Forms.DialogResult.OK) return null;
                    var n = new ConfigRev();
                    var erros = ConfigRev.Campos.Select(k => n.Grava(k, caixas[k].Text)).Where(e => e != null).ToList();
                    var conf = erros.Count == 0 ? n.Confere() : null; if (conf != null) erros.Add(conf);
                    if (erros.Count > 0) { Ui.Aviso(comando, string.Join("\n", erros)); continue; }
                    try { Directory.CreateDirectory(Path.GetDirectoryName(Arquivo)); File.WriteAllText(Arquivo, n.Texto()); } catch { }
                    return n;
                }
            }
        }
    }

    class FiltroChapaSteel : ISelectionFilter
    {
        public bool AllowElement(Element e) => e.Category != null && e.Category.Id.Value == (long)BuiltInCategory.OST_StructConnectionPlates;
        public bool AllowReference(Reference r, XYZ p) => true;
    }

    [Transaction(TransactionMode.Manual)]
    public class CmdChapaSteelFace : IExternalCommand
    {
        const string T = "Chapa Steel da face";
        const string COMO = "Clique numa face plana (ex.: parede da moega no modelo no local) e rode de novo. Se o Revit Steel estiver calculando em segundo plano, espere alguns segundos.";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els) => Ui.Executa(T, COMO, () => Corpo(c));
        static Result Corpo(ExternalCommandData c)
        {
            var uidoc = c.Application.ActiveUIDocument; var doc = uidoc.Document;
            if (!SteelApi.Carrega()) { Ui.Aviso(T, "O Revit Steel (Advance Steel Extension / Steel Connections) não está carregado neste Revit. Nada foi alterado."); return Result.Cancelled; }
            Reference r;
            try { r = uidoc.Selection.PickObject(ObjectType.Face, "Clique na face da chapa do lado onde vai o revestimento. A chapa Steel nasce para dentro do elemento. Esc cancela."); }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (Exception ex) { Ui.Aviso(T, Mensagens.FalhaEscolha("na face", COMO, ex.Message)); return Result.Cancelled; }
            var fp = FacePlana.De(doc, r);
            if (fp == null) { Ui.Aviso(T, "A face clicada não é plana. Nada foi alterado."); return Result.Cancelled; }
            if (fp.EspMm <= 0 || fp.EspMm > 200) { Ui.Aviso(T, "Não achei a face oposta (paralela) para medir a espessura" + (fp.EspMm > 200 ? " (deu " + fp.EspMm.ToString("0") + " mm)" : "") + ". Clique na face de uma parede de chapa. Nada foi alterado."); return Result.Cancelled; }
            fp.Eixos(out XYZ u, out XYZ v);
            var linhas = new List<string>();
            using (var t = new Transaction(doc, T))
            {
                t.Start(); var av = Nucleo.SemAvisos(t);
                var ft = SteelApi.Abre(doc, T);
                try { SteelApi.Chapa(fp.Contorno, fp.Org, u, v, Math.Round(fp.EspMm, 2), false); SteelApi.Fecha(ft); }
                catch { SteelApi.Cancela(ft); throw; }
                t.Commit();
                linhas.Add("Chapa de " + fp.EspMm.ToString("0.##") + " mm com " + fp.Contorno.Count + " vértices, feita da face de " + fp.Elemento.Name + " (id " + fp.Elemento.Id.Value + ").");
                if (fp.Lacos > 1) linhas.Add("A face tinha " + (fp.Lacos - 1) + " abertura(s): a chapa saiu cheia (furos/aberturas: fazer no Revit Steel).");
                linhas.Add("O elemento original continua no modelo: oculte ou apague quando conferir.");
                Ui.Relatorio(T, "Chapa do Revit Steel criada.", linhas, av.Avisos);
            }
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class CmdRevestimentoDesgaste : IExternalCommand
    {
        const string T = "Revestimento de desgaste";
        const string COMO = "Clique na face de uma chapa do Revit Steel (se a chapa for modelo no local, use antes 'Chapa Steel da face') e rode de novo. Se o Revit Steel estiver calculando em segundo plano, espere alguns segundos.";
        const string ETQ = "PAGREV:";
        public Result Execute(ExternalCommandData c, ref string msg, ElementSet els) => Ui.Executa(T, COMO, () => Corpo(c));
        static Result Corpo(ExternalCommandData c)
        {
            var uidoc = c.Application.ActiveUIDocument; var doc = uidoc.Document;
            if (!SteelApi.Carrega()) { Ui.Aviso(T, "O Revit Steel (Advance Steel Extension / Steel Connections) não está carregado neste Revit. Nada foi alterado."); return Result.Cancelled; }
            Reference r;
            try { r = uidoc.Selection.PickObject(ObjectType.Face, new FiltroChapaSteel(), "Clique na face da chapa do Revit Steel que recebe o revestimento (lado interno). Esc cancela."); }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (Exception ex) { Ui.Aviso(T, Mensagens.FalhaEscolha("na face da chapa", COMO, ex.Message)); return Result.Cancelled; }
            var fp = SteelApi.FaceDe(doc, doc.GetElement(r), r.GlobalPoint);
            if (fp == null) { Ui.Aviso(T, "Esse elemento não é uma chapa do Revit Steel. " + COMO); return Result.Cancelled; }
            var cfg = RevestimentoUi.Pede(T); if (cfg == null) return Result.Cancelled;
            return Gera(doc, fp, cfg, m => Ui.Pergunta(T, m), (resumo, linhas, avisos) => { if (linhas == null) Ui.Aviso(T, resumo); else Ui.Relatorio(T, resumo, linhas, avisos); });
        }

        /// <summary>Gera o revestimento da face, sem janelas (ensaios por script): pergunta = sim/não; relatorio(resumo, null, null) = aviso.</summary>
        internal static Result Gera(Document doc, FacePlana fp, ConfigRev cfg, Func<string, bool> pergunta, Action<string, List<string>, IEnumerable<string>> relatorio)
        {
            string etq = ETQ + fp.Elemento.UniqueId + ":" + fp.N.X.ToString("0.###", Nucleo.CI) + "," + fp.N.Y.ToString("0.###", Nucleo.CI) + "," + fp.N.Z.ToString("0.###", Nucleo.CI);
            // encontro com o revestimento de outras faces (dono 11/12/2026): Folga entre as placas das duas, só uma é recortada (Encontro.Decide)
            var eu = EncontrosRev.De(fp, etq); var u = eu.U; var v = eu.V;
            var modelo = EncontrosRev.DoModelo(doc, etq); var cortar = new List<FaceRev>();
            var pecas = Revestimento.Distribui(Encontro.Efetivo(eu.R, modelo.Select(m => m.R), cfg, cortar), cfg, out int descartadas);
            if (pecas.Count == 0) { relatorio("A face é pequena demais para uma placa. Nada foi alterado.", null, null); return Result.Cancelled; }
            // as faces vizinhas que esta obriga a recortar são refeitas junto, com o contorno delas recortado
            var trabalhos = new List<(FacePlana fp, XYZ u, XYZ v, List<PecaRev> pecas, string etq)> { (fp, u, v, pecas, etq) };
            foreach (var m in modelo.Where(m => cortar.Contains(m.R)))
                trabalhos.Add((m.Fp, m.U, m.V, Revestimento.Distribui(Encontro.Efetivo(m.R, modelo.Where(x => x != m).Select(x => x.R).Concat(new[] { eu.R }), cfg), cfg, out int _), m.Etq));

            // rodar de novo na mesma face: substitui o revestimento anterior (placas e parafusos com a mesma etiqueta)
            var cats = new[] { BuiltInCategory.OST_StructConnectionPlates, BuiltInCategory.OST_StructConnectionBolts };
            List<Element> Todos() => cats.SelectMany(k => new FilteredElementCollector(doc).OfCategory(k).WhereElementIsNotElementType()).ToList();
            string Com(Element e) => e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "";
            var velhos = Todos().Where(e => Com(e).EndsWith(etq)).Select(e => e.Id).ToList();
            if (velhos.Count > 0 && !pergunta("Esta face já tem revestimento gerado (" + velhos.Count + " placa(s)/parafuso(s)). Apagar e gerar de novo?")) return Result.Cancelled;
            string NomeBase(FacePlana f) { var mk = (f.Elemento.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "").Trim(); return mk.Length > 0 ? mk : "id " + f.Elemento.Id.Value; }
            if (trabalhos.Count > 1 && !pergunta("Esta face encontra o revestimento da(s) chapa(s) " + string.Join(", ", trabalhos.Skip(1).Select(j => NomeBase(j.fp))) + ". Para as placas não se sobreporem (folga de " + cfg.Folga.ToString("0.#") + " mm), o revestimento dela(s) é que é recortado no encontro: cortar esta face deixaria um degrau onde a outra não chega. Refazer o revestimento dela(s) também?")) return Result.Cancelled;
            var outrosVelhos = Todos().Where(e => trabalhos.Skip(1).Any(j => Com(e).EndsWith(j.etq))).Select(e => e.Id).ToList();

            var linhas = new List<string>(); string erroParafuso = null;
            using (var t = new Transaction(doc, T))
            {
                t.Start(); var av = Nucleo.SemAvisos(t);
                if (velhos.Count + outrosVelhos.Count > 0) { doc.Delete(velhos.Concat(outrosVelhos).ToList()); doc.Regenerate(); }
                var mat = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>().FirstOrDefault(m => m.Name == cfg.Material)?.Id
                          ?? Material.Create(doc, cfg.Material);
                string esp = Math.Abs(cfg.Espessura - 19.05) < 0.01 ? "3/4\"" : cfg.Espessura.ToString("0.##", Nucleo.CI) + " mm";
                foreach (var j in trabalhos)
                {
                    XYZ Mundo(P2 p) => j.fp.Org + j.u * (p.U / Nucleo.PE) + j.v * (p.V / Nucleo.PE);
                    var antes = new HashSet<long>(Todos().Select(e => e.Id.Value));
                    var ft = SteelApi.Abre(doc, T);
                    try
                    {
                        var chapa = SteelApi.ChapaDe(doc, j.fp.Elemento) ?? throw new InvalidOperationException("o Revit Steel não devolveu a chapa " + NomeBase(j.fp) + ".");
                        foreach (var p in j.pecas)
                        {
                            var placa = SteelApi.Chapa(p.Contorno.Select(Mundo).ToList(), j.fp.Org, j.u, j.v, cfg.Espessura, true);
                            if (p.Furos.Count == 4 && p.Inteira)
                            { var e1 = SteelApi.Parafusos(placa, chapa, Mundo(p.Furos[0]), Mundo(p.Furos[3]), j.u, j.v, 2, 2, cfg.PassoFuro, cfg.PassoFuro, cfg); erroParafuso = erroParafuso ?? e1; }
                            else foreach (var h in p.Furos)   // 1 x 1 por furo (placa recortada)
                            { var e1 = SteelApi.Parafusos(placa, chapa, Mundo(h), Mundo(h), j.u, j.v, 1, 1, cfg.PassoFuro, cfg.PassoFuro, cfg); erroParafuso = erroParafuso ?? e1; }
                        }
                        SteelApi.Fecha(ft);
                    }
                    catch { SteelApi.Cancela(ft); throw; }
                    doc.Regenerate();
                    // marca, comentário (com a etiqueta) e material nas peças novas; as chapas saem na ordem de criação (ids crescentes)
                    var novos = Todos().Where(e => !antes.Contains(e.Id.Value)).OrderBy(e => e.Id.Value).ToList();
                    var marcas = Revestimento.Marcas(j.pecas, cfg);
                    var novasCh = novos.Where(e => e.Category.Id.Value == (long)BuiltInCategory.OST_StructConnectionPlates).ToList();
                    for (int i = 0; i < novasCh.Count && i < j.pecas.Count; i++)
                    {
                        var e = novasCh[i];
                        e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.Set(marcas[i]);
                        e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set("PLACA DE DESGASTE " + esp + " - " + cfg.Material + " " + j.etq);
                        var pm = e.LookupParameter("Material estrutural") ?? e.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM);
                        if (pm != null && !pm.IsReadOnly) pm.Set(mat);
                    }
                    foreach (var e in novos.Where(e => e.Category.Id.Value == (long)BuiltInCategory.OST_StructConnectionBolts))
                        e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set("PARAFUSO DO REVESTIMENTO " + j.etq);
                    if (novasCh.Count != j.pecas.Count) linhas.Add("ATENÇÃO (" + NomeBase(j.fp) + "): criadas " + novasCh.Count + " chapas para " + j.pecas.Count + " placas; confira marcas e material.");
                    if (j.etq != etq) linhas.Add("Revestimento da chapa " + NomeBase(j.fp) + " refeito, recortado no encontro com esta face (" + j.pecas.Count + " placas). Refaça as folhas dela.");
                }
                t.Commit();
                if (erroParafuso != null) linhas.Add("Parafuso: o Revit Steel recusou " + erroParafuso + ". Ficou o padrão do banco; corrija o nome na janela e gere de novo.");
                if (velhos.Count > 0) linhas.Add("Revestimento anterior desta face apagado (" + velhos.Count + " elementos).");
                linhas.Add("Marcas: RV-" + cfg.Grande.ToString("0", Nucleo.CI) + " e RV-" + cfg.Pequena.ToString("0", Nucleo.CI) + " inteiras; RV-R01, RV-R02... recortes (recortes iguais = mesma marca, para o desenho de corte); RV-SP.. sem parafuso.");
                linhas.Add("Valores desta geração ficam para a próxima: " + RevestimentoUi.Arquivo);
                relatorio(Revestimento.Resumo(pecas, descartadas, cfg), linhas, av.Avisos);
            }
            return Result.Succeeded;
        }
    }
}
