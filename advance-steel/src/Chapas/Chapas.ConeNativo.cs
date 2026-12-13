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

    /// <summary>
    /// Cone pelo COMANDO NATIVO do AS (_AstM4CommCrConicalFoldedPlate): a API não cria chapa cônica, mas a chapa feita pelo
    /// comando é desdobrada pelo AS (NC/DXF com contorno completo, testado 21/10/2026). O plugin desenha as duas bocas
    /// (círculos, o topo pode ser inclinado), aciona o comando e uma thread preenche o diálogo "Placas de cone..." e clica OK.
    /// Precisa de contexto de COMANDO (Editor.Command) - chamar de um CommandMethod, nunca de função LISP.
    /// </summary>
    public static partial class ConeNativo
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, EnumProc p, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, string l);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, StringBuilder l);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
        delegate bool EnumProc(IntPtr h, IntPtr l);
        struct RECT { public int L, T, R, B; }
        static string Txt(IntPtr h) { var s = new StringBuilder(256); GetWindowText(h, s, 256); return s.ToString(); }
        static string Cls(IntPtr h) { var s = new StringBuilder(64); GetClassName(h, s, 64); return s.ToString(); }

        // ------------------------------------------------------------------------------------------------------------
        // Fluxo encadeado (o comando de chapa cônica só cria a peça como comando PRINCIPAL, não dentro de outro comando):
        //   ConeIniciar(plano)  -> desenha as bocas do 1º cone pendente, liga a thread do diálogo, enfileira o comando do AS
        //                          e depois "PAGCH_EXEC ... ConePos estado.json"
        //   ConePos(estado)     -> acha a chapa nova, mede a planificação (GetOuterContour), corrige o raio de cada boca na
        //                          proporção medida e refaz (até 3x) ou finaliza (material, etiqueta, apaga as bocas) e segue
        // O estado fica em <plano>.cones.json porque cada PAGCH_EXEC relê a DLL do disco (estáticos não sobrevivem).
        // ------------------------------------------------------------------------------------------------------------
        public sealed class ItemCone
        {
            public string id { get; set; } public string mat { get; set; } public double[] o { get; set; }
            public double d1 { get; set; } public double d2 { get; set; } public double h { get; set; } public double x1 { get; set; } public double y1 { get; set; }
            public double inc { get; set; } public double e { get; set; } public int ndiv { get; set; } public string rf { get; set; }
            public double f1 { get; set; } public double f2 { get; set; } public int iter { get; set; } public int esperas { get; set; }
            public string circB { get; set; } public string circT { get; set; } public List<string> antes { get; set; } public string chapa { get; set; }
            public double alvo1 { get; set; } public double alvo2 { get; set; } public string medidas { get; set; }
            public double[] ex { get; set; } public double[] ez { get; set; }      // eixos locais (nulos = globais)
            public string nota { get; set; }                                       // "item" do plano (vazio = descrição padrão)
            // formas gerais (Loft): os 2 contornos prontos (JSON do Contorno), valores do diálogo e descrição padrão
            public string contA { get; set; } public string contB { get; set; } public string facetas { get; set; } public string padrao { get; set; }
            public string just { get; set; }     // justificação no diálogo do comando nativo (posição da chapa em relação ao contorno)
            public double jrel { get; set; } = -1;   // < 0 = não mexe. Mudar a justificação das relações DESLOCA as faces das chapas do comando (medido 22/10)
            public bool torcida { get; set; }   // true = comando de chapa torcida (contornos abertos); false = chapa cônica
            public bool movida { get; set; }
            public double[] xf { get; set; }    // contornos feitos na posição padrão: origem + eixos X, Y, Z para levar a chapa ao lugar
            public string furos { get; set; }   // furos de tubo do plano (JSON de FuroTuboDef) - aplicados quando a chapa fica pronta
            public Ref3 Eixos() => ex == null || ez == null ? Ref3.Global
                : new Ref3(new V3(ex[0], ex[1], ex[2]), new V3(ez[0], ez[1], ez[2]).Cross(new V3(ex[0], ex[1], ex[2])), new V3(ez[0], ez[1], ez[2]));
        }
        public sealed class EstadoCones
        {
            public string dll { get; set; } public string arquivo { get; set; } public List<ItemCone> itens { get; set; } = new List<ItemCone>(); public List<string> feitos { get; set; } = new List<string>();
            /// <summary>Comando que roda a etapa seguinte (ex.: "RMV1_CHAPAS_POS"); vazio = hospedeiro de teste PAGCH_EXEC.</summary>
            public string continuacao { get; set; }
            /// <summary>28/10/2026 (ensaio, item 6): linhas das chapas feitas pela API e recusas, para o resumo final por ITEM.</summary>
            public List<string> api { get; set; } = new List<string>();
            /// <summary>28/10/2026 (ensaio, item 1): o modelo já tinha alterações não salvas antes do comando (então não salva no fim).</summary>
            public bool sujoAntes { get; set; }
            public string Pos() => string.IsNullOrEmpty(continuacao) ? "PAGCH_EXEC\n" + dll + "|PAGold.Chapas.ConeNativo|ConePos|" + arquivo + "\n" : continuacao + "\n" + arquivo + "\n";
        }

        static void Salva(EstadoCones s) => System.IO.File.WriteAllText(s.arquivo, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
        static EstadoCones Le(string arq) => JsonSerializer.Deserialize<EstadoCones>(System.IO.File.ReadAllText(arq));

        static Autodesk.AutoCAD.DatabaseServices.ObjectId Circulo(Autodesk.AutoCAD.DatabaseServices.Database db, V3 c, V3 n, double r)
        {
            using var tr = db.TransactionManager.StartTransaction();
            var ms = (Autodesk.AutoCAD.DatabaseServices.BlockTableRecord)tr.GetObject(Autodesk.AutoCAD.DatabaseServices.SymbolUtilityServices.GetBlockModelSpaceId(db), Autodesk.AutoCAD.DatabaseServices.OpenMode.ForWrite);
            var ci = new Autodesk.AutoCAD.DatabaseServices.Circle(new Autodesk.AutoCAD.Geometry.Point3d(c.X, c.Y, c.Z), new Autodesk.AutoCAD.Geometry.Vector3d(n.X, n.Y, n.Z), r);
            var id = ms.AppendEntity(ci); tr.AddNewlyCreatedDBObject(ci, true); tr.Commit(); return id;
        }
        static void ApagaEnt(Autodesk.AutoCAD.DatabaseServices.Database db, params string[] handles)
        {
            using var tr = db.TransactionManager.StartTransaction();
            foreach (var h in handles)
            {
                if (string.IsNullOrEmpty(h)) continue;
                try { var id = db.GetObjectId(false, new Autodesk.AutoCAD.DatabaseServices.Handle(Convert.ToInt64(h, 16)), 0); tr.GetObject(id, Autodesk.AutoCAD.DatabaseServices.OpenMode.ForWrite).Erase(); } catch { }
            }
            tr.Commit();
        }

        /// <summary>Desenha as bocas do item, liga a thread do diálogo e enfileira o comando do AS + ConePos.</summary>
        static void Dispara(EstadoCones st, ItemCone it)
        {
            var doc = Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument; var db = doc.Database;
            if (it.contA != null)
            {
                ApagaEnt(db, it.circB, it.circT);
                using (var ja = JsonDocument.Parse(it.contA)) it.circB = Contorno(db, ja.RootElement).Handle.ToString();
                using (var jb = JsonDocument.Parse(it.contB)) it.circT = Contorno(db, jb.RootElement).Handle.ToString();
                using (new DocumentAccess(null, true)) it.antes = Dobradas().ToList();
                it.esperas = 0; Salva(st);
                var lg = new StringBuilder(); var fm = new System.Threading.ManualResetEventSlim(false);
                new System.Threading.Thread(() => Dialogo(it.facetas ?? "1", it.e.ToString("0.###", CultureInfo.InvariantCulture), it.just ?? "1", lg, fm)) { IsBackground = true }.Start();
                doc.SendStringToExecute(it.torcida
                    ? "_AstM4CommCrTwistedFoldedPlate\n(handent \"" + it.circB + "\")\n(handent \"" + it.circT + "\")\n" + st.Pos()
                    : "_AstM4CommCrConicalFoldedPlate\n\n(handent \"" + it.circB + "\")\n\n\n(handent \"" + it.circT + "\")\n\n" + st.Pos(), true, false, false);
                return;
            }
            double r1 = LinhaMedia.Medio(it.d1, it.e, it.rf) / 2 * it.f1, r2 = LinhaMedia.Medio(it.d2, it.e, it.rf) / 2 * it.f2, inc = it.inc * Math.PI / 180;
            var f = it.Eixos();
            var o = new V3(it.o[0], it.o[1], it.o[2]); var ct = o + f.L(new V3(it.x1, it.y1, it.h)); var nt = f.L(new V3(Math.Sin(inc), 0, Math.Cos(inc)));
            ApagaEnt(db, it.circB, it.circT);
            var idB = Circulo(db, o, f.Z, r1); var idT = Circulo(db, ct, nt, r2);
            it.circB = idB.Handle.ToString(); it.circT = idT.Handle.ToString();
            using (new DocumentAccess(null, true)) it.antes = Dobradas().ToList();
            it.esperas = 0; Salva(st);
            var log = new StringBuilder(); var fim = new System.Threading.ManualResetEventSlim(false);
            var th = new System.Threading.Thread(() => Dialogo(it.ndiv.ToString(CultureInfo.InvariantCulture), it.e.ToString("0.###", CultureInfo.InvariantCulture), it.just ?? "0.5", log, fim)) { IsBackground = true };
            th.Start();
            doc.SendStringToExecute("_AstM4CommCrConicalFoldedPlate\n\n(handent \"" + it.circB + "\")\n\n\n(handent \"" + it.circT + "\")\n\n" + st.Pos(), true, false, false);
        }

        /// <summary>Etapa 1: lê o plano (cones com "metodo":"nativo") e dispara o primeiro.</summary>
        public static string ConeIniciar(string plano) => ConeIniciarCom(plano, null);
        public static string ConeIniciarCom(string plano, string continuacao) => ConeIniciarCom(plano, continuacao, null, false);
        /// <param name="logApi">resultado das chapas feitas pela API (GeraArquivo), guardado para o resumo final</param>
        public static string ConeIniciarCom(string plano, string continuacao, string logApi, bool sujoAntes)
        {
            using var jd = JsonDocument.Parse(System.IO.File.ReadAllText(plano));
            var raiz = jd.RootElement;
            var st = new EstadoCones { dll = raiz.TryGetProperty("dll", out var dl) ? dl.GetString() : "PAG_Chapas.dll", arquivo = plano + ".cones.json", continuacao = continuacao, sujoAntes = sujoAntes,
                api = (logApi ?? "").Replace("\r\n", "\n").Split('\n').Where(l => l.Trim().Length > 0).ToList() };
            try { System.IO.File.Delete(st.arquivo + ".fim.txt"); } catch { }
            var lista = Gerador.Lista(raiz);
            var recusadas = new List<string>();   // 28/10/2026: chapa sem "ref"/"raio" no plano ou com "ref" desconhecido não entra (nada escondido); o resto segue
            foreach (var c in lista)
            {
                if (!(c.TryGetProperty("tipo", out var t) && t.GetString() == "cone")) continue;
                if (c.TryGetProperty("metodo", out var mt) && mt.GetString() != "nativo") continue;
                double D(string n, double p) => c.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : p;
                string S(string n, string p) => c.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : p;
                string falta = PlanoChapa.Falta(c);
                if (falta != null) { recusadas.Add("cone " + S("id", "cone") + ": ERRO " + falta); continue; }
                var o = c.TryGetProperty("o", out var ov) ? ov.EnumerateArray().Select(x => x.GetDouble()).ToArray() : new double[] { 0, 0, 0 };
                int n = (int)D("ndiv", 16); double e = D("e", 6.35); string rf = PlanoChapa.Ref(c);
                double fp0 = Facetado.FatorPerimetro(2 * Math.PI / n);    // vértices das facetas sobre o círculo: corrige a corda
                var fr = Gerador.Eixos(c);
                st.itens.Add(new ItemCone { furos = FuroTubo.Json(c), ex = new[] { fr.X.X, fr.X.Y, fr.X.Z }, ez = new[] { fr.Z.X, fr.Z.Y, fr.Z.Z }, nota = S("item", ""), just = S("just_dlg", null), jrel = D("just_rel", -1), id = S("id", "cone"), mat = S("mat", "ASTMA36"), o = o, d1 = D("d1", 1000), d2 = D("d2", 500), h = D("h", 875), x1 = D("x1", 0), y1 = D("y1", 0), inc = D("inc", 0), e = e, ndiv = n, rf = rf, f1 = fp0, f2 = fp0,
                    alvo1 = Math.PI * LinhaMedia.Medio(D("d1", 1000), e, rf), alvo2 = Math.PI * LinhaMedia.Medio(D("d2", 500), e, rf) });
            }
            // demais formas pelo mesmo comando nativo com contornos quaisquer (transição, tremonha, cilindro cortado, gomos, boca de lobo)
            foreach (var c in lista)
            {
                string tp = c.TryGetProperty("tipo", out var t2) ? t2.GetString() : "";
                if (!Loft.Tipos.Contains(tp)) continue;
                string falta = PlanoChapa.Falta(c);
                if (falta != null) { recusadas.Add(tp + " " + (c.TryGetProperty("id", out var ci) && ci.ValueKind == JsonValueKind.String ? ci.GetString() : tp) + ": ERRO " + falta); continue; }
                st.itens.AddRange(Loft.Itens(c));
            }
            string recusa = recusadas.Count == 0 ? "" : string.Join(Environment.NewLine, recusadas) + Environment.NewLine;
            st.api.AddRange(recusadas);
            if (st.itens.Count == 0) return recusa + "nenhum cone nativo no plano";
            using (var da = new DocumentAccess(null, false)) { foreach (var id in st.itens.Select(i => i.id.Split('#')[0]).Distinct()) Gerador.ApagaTag(id); da.Commit(); }
            Dispara(st, st.itens[0]);
            return recusa + "disparado " + st.itens[0].id + " (" + st.itens.Count + " cone(s))";
        }

        /// <summary>Etapa 2: confere a chapa criada, calibra as bocas (refaz até 3x) ou finaliza e segue para o próximo cone.</summary>
        public static string ConePos(string arquivoEstado)
        {
            var st = Le(arquivoEstado); if (st.itens.Count == 0) return "nada pendente";
            var it = st.itens[0]; var doc = Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument; var db = doc.Database;
            string novo = null;
            using (new DocumentAccess(null, true)) { var d = Dobradas(); d.ExceptWith(it.antes ?? new List<string>()); novo = d.FirstOrDefault(); }
            if (novo == null)
            {
                // o diálogo ainda não foi confirmado: tenta de novo em seguida (até ~30 vezes)
                if (++it.esperas > 30) { st.feitos.Add(it.id + ": a chapa não foi criada (diálogo?)"); ApagaEnt(db, it.circB, it.circT); st.itens.RemoveAt(0); Salva(st); return Proximo(st); }
                Salva(st); System.Threading.Thread.Sleep(500);
                doc.SendStringToExecute(st.Pos(), true, false, false);
                return "esperando a chapa (" + it.esperas + ")";
            }
            (double maior, double menor, double em1, double em2, int n) m;
            bool aprovado = false; string pendencia = "bocas fora da tolerância ou medição indisponível";
            using (var da = new DocumentAccess(null, false))
            {
                var fp = (FoldedPlate)FilerObject.GetFilerObjectByHandle(novo);
                if (it.xf != null && !it.movida)
                {
                    var xf = it.xf; var mt = new Autodesk.AdvanceSteel.Geometry.Matrix3d();
                    mt.SetCoordSystem(new AsPt(xf[0], xf[1], xf[2]), new AsVec(xf[3], xf[4], xf[5]), new AsVec(xf[6], xf[7], xf[8]), new AsVec(xf[9], xf[10], xf[11]));
                    fp.TransformBy(mt); it.movida = true;
                }
                if (it.jrel >= 0) foreach (var rel in fp.GetAllFoldRelations()) { try { rel.Justification = it.jrel; } catch { } }
                try { m = Gerador.MedePlanificacao(fp); } catch { m = default; }
                var bocas = CalibracaoCone.NaOrdemDoPlano(m.maior, m.menor, it.alvo1, it.alvo2);
                it.medidas = $"iter {it.iter}: bocas d1/d2 {bocas.boca1:0.0}/{bocas.boca2:0.0} (alvo {it.alvo1:0.0}/{it.alvo2:0.0}) emendas {m.em1:0.0}/{m.em2:0.0}";
                if (it.contA != null) it.medidas = $"{fp.GetAllFolds().Length} faces";   // forma geral: sem calibração das bocas
                bool ok = it.contA != null || CalibracaoCone.Aprovada(bocas.boca1, bocas.boca2, it.alvo1, it.alvo2);
                aprovado = ok;
                if (!ok && CalibracaoCone.PodeRefazer(it.iter, bocas.boca1, bocas.boca2, it.alvo1, it.alvo2))
                {
                    fp.DelFromDb(); da.Commit();
                    it.f1 *= it.alvo1 / bocas.boca1; it.f2 *= it.alvo2 / bocas.boca2; it.iter++;
                    st.feitos.Add(it.id + " " + it.medidas + " -> refaz");
                    Salva(st); Dispara(st, it);
                    return "refazendo " + it.id + " (" + it.medidas + ")";
                }
                if (!string.IsNullOrEmpty(it.furos))
                {
                    if (!ok) it.medidas += " | furos não aplicados: bocas fora da tolerância ou medição indisponível";
                    else try
                    {
                        string resultadoFuros = FuroVirola.FuraTubos(fp, FuroTubo.Parse(it.furos));
                        it.medidas += " | furos: " + resultadoFuros;
                        if (resultadoFuros.IndexOf("ERRO", StringComparison.OrdinalIgnoreCase) >= 0) { aprovado = false; pendencia = "há furos solicitados sem face correspondente"; }
                    }
                    catch (Exception ex) { aprovado = false; pendencia = "erro ao aplicar furos"; it.medidas += " | furos ERRO " + ex.Message; }
                }
                Gerador.PropsPublico(fp, it.mat, it.id, string.IsNullOrEmpty(it.nota) ? (it.padrao ?? "TRONCO CONE EXC") : it.nota);
                it.chapa = novo; da.Commit();
            }
            ApagaEnt(db, it.circB, it.circT);
            st.feitos.Add(it.id + (aprovado ? " OK chapa " : " PENDENTE: " + pendencia + "; não usar para fabricação. Chapa ") + novo + " | " + it.medidas);
            st.itens.RemoveAt(0); Salva(st);
            return Proximo(st);
        }

        static string Proximo(EstadoCones st)
        {
            if (st.itens.Count == 0) { System.IO.File.WriteAllText(st.arquivo + ".fim.txt", string.Join(Environment.NewLine, st.api.Concat(st.feitos))); return "concluído: " + string.Join(" || ", st.feitos); }
            Dispara(st, st.itens[0]); return "próximo: " + st.itens[0].id;
        }

        /// <summary>28/10/2026 (ensaio, item 6): dados do fim da cadeia para o resumo por ITEM (plano, linhas de resultado, arquivo
        /// .fim.txt) e se o modelo já estava sujo antes do comando.</summary>
        public static (string Plano, List<string> Linhas, string Detalhe, bool SujoAntes) Fim(string arquivoEstado)
        {
            var st = Le(arquivoEstado); string plano = st.arquivo.EndsWith(".cones.json", StringComparison.OrdinalIgnoreCase) ? st.arquivo.Substring(0, st.arquivo.Length - ".cones.json".Length) : st.arquivo;
            return (plano, st.api.Concat(st.feitos).ToList(), st.arquivo + ".fim.txt", st.sujoAntes);
        }
        /// <summary>true = o resultado do ProcessaPlano disparou a cadeia nativa (o resumo final vem do RMV1_CHAPAS_POS).</summary>
        public static bool Encadeou(string resultado) => (resultado ?? "").Contains("disparado ");

        /// <summary>Espera o diálogo do cone, preenche facetas / espessura / justificação e clica OK.</summary>
        static void Dialogo(string facetas, string esp, string just, StringBuilder log, System.Threading.ManualResetEventSlim fim)
        {
            uint meu = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            var t0 = DateTime.Now;
            while ((DateTime.Now - t0).TotalSeconds < 40)
            {
                IntPtr dlg = IntPtr.Zero;
                EnumWindows((h, l) => { GetWindowThreadProcessId(h, out uint p); string t = IsWindowVisible(h) && Cls(h) == "#32770" ? Txt(h) : ""; if (p == meu && (t.IndexOf("cone", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("conic", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("torcid", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("twist", StringComparison.OrdinalIgnoreCase) >= 0)) { dlg = h; return false; } return true; }, IntPtr.Zero);
                if (dlg != IntPtr.Zero)
                {
                    System.Threading.Thread.Sleep(300);
                    var edits = new List<(IntPtr h, int y)>(); IntPtr ok = IntPtr.Zero;
                    EnumChildWindows(dlg, (c, l) => { string k = Cls(c); if (k == "Edit" && IsWindowVisible(c)) { GetWindowRect(c, out RECT r); edits.Add((c, r.T)); } else if (k == "Button" && Txt(c) == "OK") ok = c; return true; }, IntPtr.Zero);
                    edits.Sort((a, b) => a.y.CompareTo(b.y));
                    var vals = new[] { facetas, esp, just };
                    for (int i = 0; i < Math.Min(3, edits.Count); i++)
                    {
                        SendMessage(edits[i].h, 0x000C, IntPtr.Zero, vals[i]);                     // WM_SETTEXT
                        IntPtr pai = GetParent(edits[i].h); int idc = GetDlgCtrlID(edits[i].h);
                        PostMessage(pai, 0x0111, (IntPtr)((0x0300 << 16) | (idc & 0xFFFF)), edits[i].h);   // WM_COMMAND EN_CHANGE
                    }
                    System.Threading.Thread.Sleep(200);
                    var lidos = edits.Take(3).Select(e => { var s = new StringBuilder(64); SendMessage(e.h, 0x000D, (IntPtr)64, s); return s.ToString(); });
                    log.Append(" | diálogo: " + string.Join(" / ", lidos));
                    if (ok != IntPtr.Zero) PostMessage(ok, 0x00F5, IntPtr.Zero, IntPtr.Zero);   // BM_CLICK
                    fim.Set();
                    return;
                }
                System.Threading.Thread.Sleep(150);
            }
            log.Append(" | diálogo NÃO apareceu em 40 s");
            fim.Set();
        }

        static Autodesk.AutoCAD.DatabaseServices.ObjectId Contorno(Autodesk.AutoCAD.DatabaseServices.Database db, JsonElement c)
        {
            V3 Vv(string n, V3 p) { if (!c.TryGetProperty(n, out var v)) return p; var a = v.EnumerateArray().Select(x => x.GetDouble()).ToArray(); return new V3(a[0], a[1], a[2]); }
            Autodesk.AutoCAD.Geometry.Point3d Pt(V3 v) => new Autodesk.AutoCAD.Geometry.Point3d(v.X, v.Y, v.Z);
            Autodesk.AutoCAD.Geometry.Vector3d Vc(V3 v) => new Autodesk.AutoCAD.Geometry.Vector3d(v.X, v.Y, v.Z);
            using var tr = db.TransactionManager.StartTransaction();
            var ms = (Autodesk.AutoCAD.DatabaseServices.BlockTableRecord)tr.GetObject(Autodesk.AutoCAD.DatabaseServices.SymbolUtilityServices.GetBlockModelSpaceId(db), Autodesk.AutoCAD.DatabaseServices.OpenMode.ForWrite);
            Autodesk.AutoCAD.DatabaseServices.Entity ent;
            string tipo = c.GetProperty("tipo").GetString();
            if (tipo == "circulo") ent = new Autodesk.AutoCAD.DatabaseServices.Circle(Pt(Vv("c", default)), Vc(Vv("n", new V3(0, 0, 1)).Unit), c.GetProperty("r").GetDouble());
            else if (tipo == "elipse") ent = new Autodesk.AutoCAD.DatabaseServices.Ellipse(Pt(Vv("c", default)), Vc(Vv("n", new V3(0, 0, 1)).Unit), Vc(Vv("maior", new V3(1, 0, 0))), c.GetProperty("razao").GetDouble(), 0, 2 * Math.PI);
            else if (tipo == "poli3d")
            {
                var col = new Autodesk.AutoCAD.Geometry.Point3dCollection();
                foreach (var p in c.GetProperty("pts").EnumerateArray()) { var a = p.EnumerateArray().Select(x => x.GetDouble()).ToArray(); col.Add(new Autodesk.AutoCAD.Geometry.Point3d(a[0], a[1], a[2])); }
                ent = new Autodesk.AutoCAD.DatabaseServices.Polyline3d(Autodesk.AutoCAD.DatabaseServices.Poly3dType.SimplePoly, col, !c.TryGetProperty("fechada", out var f3) || f3.GetBoolean());
            }
            else
            {
                var pts = c.GetProperty("pts").EnumerateArray().Select(p => { var a = p.EnumerateArray().Select(x => x.GetDouble()).ToArray(); return new V3(a[0], a[1], a[2]); }).ToList();
                // polilinha plana: monta no XY de um sistema do próprio plano e leva para o lugar
                V3 o = pts[0], u = (pts[1] - pts[0]).Unit, nz = default;
                for (int i = 2; i < pts.Count && nz.Len < 1e-6; i++) nz = (pts[1] - pts[0]).Cross(pts[i] - pts[0]);
                nz = nz.Unit; V3 vv = nz.Cross(u);
                var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                for (int i = 0; i < pts.Count; i++) { V3 d = pts[i] - o; pl.AddVertexAt(i, new Autodesk.AutoCAD.Geometry.Point2d(d.Dot(u), d.Dot(vv)), 0, 0, 0); }
                pl.Closed = !c.TryGetProperty("fechada", out var fe) || fe.GetBoolean();
                pl.TransformBy(Autodesk.AutoCAD.Geometry.Matrix3d.AlignCoordinateSystem(Autodesk.AutoCAD.Geometry.Point3d.Origin, Autodesk.AutoCAD.Geometry.Vector3d.XAxis, Autodesk.AutoCAD.Geometry.Vector3d.YAxis, Autodesk.AutoCAD.Geometry.Vector3d.ZAxis, Pt(o), Vc(u), Vc(vv), Vc(nz)));
                ent = pl;
            }
            var id = ms.AppendEntity(ent); tr.AddNewlyCreatedDBObject(ent, true); tr.Commit(); return id;
        }

        static HashSet<string> Dobradas()
        {
            var r = new HashSet<string>();
            DatabaseManager.GetModelObjectIds(out ObjectId[] ids);
            foreach (var oid in ids) if (DatabaseManager.Open(oid) is FoldedPlate fp) r.Add(fp.Handle);
            return r;
        }
    }
}
