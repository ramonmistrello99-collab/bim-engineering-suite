// =====================================================================================
// RMV1_FurosAS.cs - AS RM 1.1 "Furos em série": leitura da chapa, janela, escrita única e conferência no Advance Steel.
//
// Chamadas usadas (todas existentes nos metadados do SDK AS2027 e já usadas em produção no R.M.V1):
//   DatabaseManager.GetFilerObjectId(new CADLink ObjectId(OldIdPtr), false) + DatabaseManager.Open  (PAG_FluxosNative / PAG_GuardaCorpo)
//   PlateBase.GetDefinitionPlaneCS().GetCoordSystem / GetBaseContourPolygon(0, out Point3d[])         (PAG_Chapas.FuroVirola)
//   FoldedPlate.GetAllFolds / GetAllFoldRelations (DriverPlate/DrivenPlate/Radius) / Update            (PAG_Chapas; metadados)
//   PlateFeatContour(Matrix2d.SetTranslation, raio) e PlateFeatContour(Matrix2d, Point2d[]) + AddFeature (PAG_MarinheiroPecas, FuroVirola)
//   AtomicElement.NumFeatures, PlateFeatContour.GetContourPolygon(0)                                   (conferência)
//   DocumentAccess(null,false).Commit / DiscardAllChanges                                              (PAG_ASTools; metadados)
// NÃO usa ConnectionHolePlate/SlottedHole/RectangularArranger (furo nativo de ligação): existem no SDK, mas a semântica da
// matriz/profundidade não está documentada localmente -> PENDENTE de ensaio no host (ver RELATORIO_FUROS.md).
// =====================================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AdvanceSteel.Modelling;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;
using AsId = Autodesk.AdvanceSteel.CADLink.Database.ObjectId;
using AsPt = Autodesk.AdvanceSteel.Geometry.Point3d;
using AsVec = Autodesk.AdvanceSteel.Geometry.Vector3d;
using AsMat2 = Autodesk.AdvanceSteel.Geometry.Matrix2d;
using AsVec2 = Autodesk.AdvanceSteel.Geometry.Vector2d;
using AsPt2 = Autodesk.AdvanceSteel.Geometry.Point2d;

[assembly: CommandClass(typeof(RMV1.Furos.ComandosFuros))]
namespace RMV1.Furos
{
    public sealed class ComandosFuros
    {
        /// <summary>Furos passantes em série (redondos/oblongos) em chapa reta ou virola, com prévia antes de gravar.</summary>
        [CommandMethod("RMV1", "RMV1_FUROS_SERIE", CommandFlags.Modal | CommandFlags.UsePickSet)]
        public void FurosSerie()
        {
            try { FurosAS.Executar(); }
            catch (System.Exception e) { AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nAS RM 1.1 furos em série: " + e.Message + "\n"); AcApp.ShowAlertDialog("AS RM 1.1 — Furos em série\n" + e.Message); }
        }
    }

    public static class FurosAS
    {
        static readonly CultureInfo Ci = CultureInfo.InvariantCulture;
        static Pedido ultimoReta, ultimoVirola;      // memória da sessão (não grava arquivo)
        static W3 W(AsPt p) => new W3(p.x, p.y, p.z);
        static W3 W(AsVec v) => new W3(v.x, v.y, v.z);

        /// <summary>Chapa lida + impressão digital para conferir, antes de gravar, que nada mudou desde a prévia.</summary>
        sealed class Alvo
        {
            public string Handle = ""; public bool Virola; public ChapaRetaInfo Reta; public VirolaInfo Vir; public ModeloVirola Modelo;
            public W3 O, Ux, Uy; public string Digital = ""; public string Descricao = ""; public double Espessura; public int Existentes;
        }

        public static void Executar()
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument; if (doc == null) return; var ed = doc.Editor;
            RMV1.PlatformExecutor.GuardIdle();
            var acId = Selecionar(ed); if (acId.IsNull) { ed.WriteMessage("\nFuros em série: nenhuma chapa selecionada.\n"); return; }
            Alvo alvo;
            using (var leitura = new DocumentAccess(null, true)) alvo = Ler(DatabaseManager.Open(DatabaseManager.GetFilerObjectId(new AsId(acId.OldIdPtr), false)));
            if (alvo.Virola && alvo.Modelo.Erros.Count > 0) throw new InvalidOperationException(string.Join("\n", alvo.Modelo.Erros));
            // 28/10/2026 (ensaio, item 16): a trava da virola é conferida ANTES da janela (antes vinha só depois de montar a série)
            string soPrevia = FurosSerie.AvisoVirolaSoPrevia(alvo.Virola, Environment.GetEnvironmentVariable("RMV1_FUROS_VIROLA_ENSAIO"));
            if (soPrevia != null && System.Windows.Forms.MessageBox.Show(soPrevia, "AS RM 1.1 — Furos em série (experimental)", System.Windows.Forms.MessageBoxButtons.OKCancel,
                    System.Windows.Forms.MessageBoxIcon.Information, System.Windows.Forms.MessageBoxDefaultButton.Button1) != System.Windows.Forms.DialogResult.OK)
            { ed.WriteMessage("\nFuros em série: cancelado. Nada foi alterado.\n"); return; }
            Func<Pedido, Plano> planejar = p => alvo.Virola ? FurosSerie.PlanejarVirola(p, alvo.Modelo) : FurosSerie.PlanejarReta(p, alvo.Reta);
            var pedido = (alvo.Virola ? ultimoVirola : ultimoReta)?.Copia();
            Plano previsto;
            while (true)
            {
                using var janela = new JanelaFurosSerie(alvo.Descricao, alvo.Virola, alvo.Espessura, planejar, alvo.Modelo, pedido);
                var r = AcApp.ShowModalDialog(janela);
                pedido = janela.Pedido;
                if (r == System.Windows.Forms.DialogResult.Retry)
                {
                    if (!IndicarLinha(ed, alvo, pedido)) pedido.Direcao = DirecaoReta.LadoMaior;
                    continue;
                }
                if (r != System.Windows.Forms.DialogResult.OK || janela.Plano == null || !janela.Plano.Ok) { ed.WriteMessage("\nFuros em série: cancelado. Nada foi alterado.\n"); return; }
                previsto = janela.Plano; break;
            }
            if (alvo.Virola) ultimoVirola = pedido.Copia(); else ultimoReta = pedido.Copia();
            // Revisão 1.1.1 (26/10/2026): ferramenta EXPERIMENTAL até o ensaio no host (ROTEIRO_ENSAIO_HOST.md).
            // Virola: gravação desligada por padrão (recortes por dobra em sistema local ainda não conferidos no AS); prévia e
            // tabela continuam disponíveis. Ensaio autorizado: variável RMV1_FUROS_VIROLA_ENSAIO=1 antes de abrir o AS.
            if (soPrevia != null) { ed.WriteMessage("\n" + FurosSerie.SoPrevia + "\n"); AcApp.ShowAlertDialog("AS RM 1.1 — Furos em série\n" + FurosSerie.SoPrevia); return; }
            // 26/10/2026 - proveniência: furo feito aqui é edição LOCAL do AS. Não há sincronização de volta para a família do Revit;
            // "Chapas do Revit" recria a chapa pelo plano e o furo local some. Confirmação explícita antes de gravar (não silencioso).
            if (System.Windows.Forms.MessageBox.Show("Estes furos ficam SÓ neste modelo do AS.\n\nSe esta chapa/virola veio do Revit (plano / 'Chapas do Revit'), reimportar o plano RECRIA a chapa e estes furos se perdem: eles NÃO voltam para a família do Revit.\nPara furos que acompanham a família e a reimportação, use 'Furos em série' no Revit (RVT RM) e exporte de novo.\n\nGravar mesmo assim como edição local?",
                    "AS RM 1.1 — Furos em série (experimental)", System.Windows.Forms.MessageBoxButtons.YesNo, System.Windows.Forms.MessageBoxIcon.Warning, System.Windows.Forms.MessageBoxDefaultButton.Button2) != System.Windows.Forms.DialogResult.Yes)
                return;   // Não: nada foi alterado
            // Furos/recortes já existentes não entram na verificação de sobreposição: só grava com confirmação explícita.
            if (alvo.Existentes > 0 && System.Windows.Forms.MessageBox.Show("Esta chapa já tem " + alvo.Existentes + " recorte(s)/furo(s). A ferramenta NÃO confere sobreposição com eles (só com o contorno externo).\n\nConfira na prévia e no modelo. Gravar os " + previsto.Furos.Count + " furo(s) novos mesmo assim?\n(Desfazer: U logo em seguida — conferir no ensaio)",
                    "AS RM 1.1 — Furos em série (experimental)", System.Windows.Forms.MessageBoxButtons.YesNo, System.Windows.Forms.MessageBoxIcon.Warning, System.Windows.Forms.MessageBoxDefaultButton.Button2) != System.Windows.Forms.DialogResult.Yes)
            { ed.WriteMessage("\nFuros em série: cancelado (chapa com recortes existentes). Nada foi alterado.\n"); return; }
            string relatorio = Gravar(alvo, pedido, previsto);
            ed.WriteMessage("\nAS RM 1.1 furos em série:\n" + relatorio + "\n");
            AcApp.ShowAlertDialog("AS RM 1.1 — Furos em série\n" + relatorio.Split('\n').First() + "\nPara desfazer use U / Ctrl+Z (conferir no ensaio do host).");
        }

        static Autodesk.AutoCAD.DatabaseServices.ObjectId Selecionar(Editor ed)
        {
            var impl = ed.SelectImplied();
            if (impl.Status == PromptStatus.OK && impl.Value.Count == 1) { ed.SetImpliedSelection(new Autodesk.AutoCAD.DatabaseServices.ObjectId[0]); return impl.Value.GetObjectIds()[0]; }
            var o = new PromptEntityOptions("\nSelecione a chapa reta ou a virola (chapa dobrada) que receberá os furos: ");
            var r = ed.GetEntity(o); return r.Status == PromptStatus.OK ? r.ObjectId : Autodesk.AutoCAD.DatabaseServices.ObjectId.Null;
        }

        static Alvo Ler(FilerObject obj)
        {
            var a = new Alvo();
            if (obj is PlateFold) throw new InvalidOperationException("Foi selecionada uma dobra isolada. Selecione a chapa dobrada (virola) inteira.");
            if (obj is FoldedPlate fp)
            {
                a.Virola = true; a.Handle = fp.Handle; a.Espessura = fp.Thickness;
                var v = new VirolaInfo { Handle = fp.Handle, Espessura = fp.Thickness }; var dig = new StringBuilder("FP|" + fp.Handle + "|" + R(fp.Thickness) + "|" + R(fp.Portioning));
                foreach (PlateFold dobra in fp.GetAllFolds())
                {
                    dobra.GetDefinitionPlaneCS().GetCoordSystem(out AsPt org, out AsVec vx, out AsVec vy, out AsVec vz);
                    dobra.GetBaseContourPolygon(0, out AsPt[] ct);
                    var fi = new FaceInfo { Id = dobra.Id.ToString(Ci), Origem = W(org), Ux = W(vx), Uy = W(vy), Normal = W(vz), Contorno = (ct ?? new AsPt[0]).Select(W).ToList(),
                                            FibraMedia = FibraMedia(dobra, W(org), W(vz), fp.Thickness) };
                    a.Existentes += dobra.NumFeatures(); v.Faces.Add(fi); dig.Append("|F" + fi.Id + ":" + dobra.NumFeatures() + ":" + R(fi.FibraMedia) + ":" + string.Join(";", fi.Contorno.Select(q => R(q.X) + "," + R(q.Y) + "," + R(q.Z))));
                }
                try
                {
                    foreach (var rel in fp.GetAllFoldRelations() ?? new PlateFoldRelation[0])
                    {
                        if (rel?.DriverPlate == null || rel.DrivenPlate == null) continue;
                        v.Vizinhos.Add((rel.DriverPlate.Id.ToString(Ci), rel.DrivenPlate.Id.ToString(Ci))); v.RaioDobraMax = Math.Max(v.RaioDobraMax, rel.Radius);
                    }
                }
                catch (System.Exception ex) { v.Vizinhos.Clear(); a.Descricao = "(relações de dobra não lidas: " + ex.Message + ") "; }
                a.Vir = v; a.Modelo = FurosSerie.AnalisarVirola(v); a.Digital = dig.ToString();
                var m = a.Modelo;
                a.Descricao += m.Erros.Count > 0 ? "Chapa dobrada " + fp.Handle + " não reconhecida como virola cilíndrica." :
                    string.Format(CultureInfo.GetCultureInfo("pt-BR"), "Virola {0}: {1} faces, Ø superfície de definição {2:0.#} mm, espessura {3:0.##} mm, altura {4:0.#} mm, {5}, perímetro desenvolvido {6:0.#} mm{7}.",
                        fp.Handle, m.Faces.Count, 2 * m.Raio, fp.Thickness, m.Zmax - m.Zmin, m.Fechada ? "volta fechada" : string.Format(CultureInfo.GetCultureInfo("pt-BR"), "arco aberto de {0:0.#}°", m.AFim * 180 / Math.PI), m.Perimetro,
                        double.IsNaN(m.DeslocFibraMedia) ? " (lado da espessura não lido: folga e ponte medidas na superfície de definição)"
                            : string.Format(CultureInfo.GetCultureInfo("pt-BR"), "; folga e ponte medidas na fibra média (Ø {0:0.#} mm, perímetro {1:0.#} mm)", 2 * m.RaioFibraMedia, m.Perimetro * m.EscalaFibraMedia));
                return a;
            }
            if (obj is Plate p)
            {
                // No AS 2027 uma chapa circular pode retornar a caixa quadrada como contorno
                // de base. Não usar essa caixa para validar folgas ou gravar furos.
                if (p.Radius > 0)
                    throw new InvalidOperationException("Furos em série em chapa circular ainda não está disponível: o contorno retornado pelo Advance Steel precisa ser validado. Nada foi alterado.");
                p.GetDefinitionPlaneCS().GetCoordSystem(out AsPt org, out AsVec vx, out AsVec vy, out AsVec vz);
                p.GetBaseContourPolygon(0, out AsPt[] ct);
                a.O = W(org); a.Ux = W(vx).Unit; a.Uy = W(vy).Unit; a.Handle = p.Handle; a.Espessura = p.Thickness; a.Existentes = p.NumFeatures();
                var c2 = (ct ?? new AsPt[0]).Select(q => { var d = W(q) - a.O; return new P2(d.Dot(a.Ux), d.Dot(a.Uy)); }).ToList();
                a.Reta = new ChapaRetaInfo { Handle = p.Handle, Espessura = p.Thickness, Contorno = c2 };
                a.Digital = "PL|" + p.Handle + "|" + R(p.Thickness) + "|" + p.NumFeatures() + "|" + string.Join(";", c2.Select(q => R(q.X) + "," + R(q.Y)));
                double lx = c2.Count > 0 ? c2.Max(q => q.X) - c2.Min(q => q.X) : 0, ly = c2.Count > 0 ? c2.Max(q => q.Y) - c2.Min(q => q.Y) : 0;
                a.Descricao = string.Format(CultureInfo.GetCultureInfo("pt-BR"), "Chapa reta {0}: {1} vértices, envolvente {2:0.#} x {3:0.#} mm, espessura {4:0.##} mm.", p.Handle, c2.Count, Math.Max(lx, ly), Math.Min(lx, ly), p.Thickness);
                return a;
            }
            throw new InvalidOperationException("O objeto selecionado não é chapa do Advance Steel (" + (obj?.GetType().Name ?? "nulo") + ").");
        }
        static string R(double v) => Math.Round(v, 4).ToString("0.####", Ci);

        /// <summary>28/10/2026 (furos medidos na fibra média): onde fica o meio da espessura da dobra em relação ao plano de definição,
        /// ao longo de vz (mm). A espessura pode crescer para qualquer lado do plano de definição (Portioning; na virola do gerador
        /// a face de definição é a de dentro e a espessura cresce para fora - medido em 22/10/2026). Em vez de supor a convenção do
        /// Portioning, mede as faces de cima e de baixo da dobra (UpperPlane/LowerPlane), como o R.M.V1 já confere o lado da espessura
        /// das chapas (GuardaCorpo.Construtor, PAG_Ligacoes, Marinheiro.Pecas). NaN se a leitura falhar ou não bater com a espessura:
        /// então a virola é medida na superfície de definição, com aviso. Não ensaiado no AS (só depois de reinstalar).</summary>
        static double FibraMedia(PlateBase dobra, W3 org, W3 vz, double esp)
        {
            try
            {
                W3 n = vz.Unit; double cu = (W(dobra.UpperPlane.Origin) - org).Dot(n), cl = (W(dobra.LowerPlane.Origin) - org).Dot(n);
                return double.IsFinite(cu) && double.IsFinite(cl) && Math.Abs(Math.Abs(cu - cl) - esp) <= Math.Max(0.01, 0.01 * esp) ? (cu + cl) / 2 : double.NaN;
            }
            catch (System.Exception) { return double.NaN; }
        }

        /// <summary>Pede o centro do 1º furo e um ponto na direção da linha; projeta no plano da chapa reta.</summary>
        static bool IndicarLinha(Editor ed, Alvo alvo, Pedido p)
        {
            if (alvo.Virola) return false;
            var r1 = ed.GetPoint(new PromptPointOptions("\nCentro do 1º furo (sobre a chapa): ")); if (r1.Status != PromptStatus.OK) return false;
            var o2 = new PromptPointOptions("\nPonto na direção da linha de furos: ") { UseBasePoint = true, BasePoint = r1.Value }; var r2 = ed.GetPoint(o2); if (r2.Status != PromptStatus.OK) return false;
            var ucs = ed.CurrentUserCoordinateSystem; var a = r1.Value.TransformBy(ucs); var b = r2.Value.TransformBy(ucs);
            P2 L(Autodesk.AutoCAD.Geometry.Point3d q) { var d = new W3(q.X, q.Y, q.Z) - alvo.O; return new P2(d.Dot(alvo.Ux), d.Dot(alvo.Uy)); }
            p.PontoInicial = L(a); p.PontoDirecao = L(b); p.Direcao = DirecaoReta.Pontos; return true;
        }

        /// <summary>Uma única transação: relê a chapa, confere a impressão digital e o plano, cria os recortes, confere e só então grava.
        /// Qualquer divergência ou exceção: DiscardAllChanges (nada fica no modelo).</summary>
        static string Gravar(Alvo antes, Pedido pedido, Plano previsto)
        {
            var log = new StringBuilder();
            using var da = new DocumentAccess(null, false);
            try
            {
                var obj = FilerObject.GetFilerObjectByHandle(antes.Handle) ?? throw new InvalidOperationException("Chapa " + antes.Handle + " não encontrada (apagada?).");
                var agora = Ler(obj);
                if (agora.Digital != antes.Digital) throw new InvalidOperationException("A chapa " + antes.Handle + " mudou desde a prévia (geometria, espessura ou furos). Nada foi gravado; execute o comando de novo.");
                var plano = agora.Virola ? FurosSerie.PlanejarVirola(pedido, agora.Modelo) : FurosSerie.PlanejarReta(pedido, agora.Reta);
                if (!plano.Ok || plano.Furos.Count != previsto.Furos.Count || plano.Furos.Zip(previsto.Furos, (x, y) => (x.Centro - y.Centro).Len).Any(d => d > 1e-6))
                    throw new InvalidOperationException("O plano recalculado diverge da prévia. Nada foi gravado.");
                int esperados = plano.TotalRecortes, criados = 0; var feats = new List<PlateFeatContour>();
                var circulos = new Dictionary<PlateFeatContour, double>();
                var arcos = new HashSet<PlateFeatContour>();
                if (obj is FoldedPlate fp)
                {
                    var dobras = fp.GetAllFolds().ToDictionary(d => d.Id.ToString(Ci));
                    var antesN = dobras.ToDictionary(k => k.Key, k => k.Value.NumFeatures()); var porDobra = new Dictionary<string, int>();
                    foreach (var f in plano.Furos)
                        foreach (var rc in f.Recortes)
                        {
                            if (!dobras.TryGetValue(rc.FaceId, out var dobra)) throw new InvalidOperationException("Dobra " + rc.FaceId + " não encontrada.");
                            var vertices = rc.Pontos2D.Select(q => new AsPt2(q.X, q.Y)).ToArray();
                            var feat = rc.Circulo
                                ? new PlateFeatContour(new AsMat2().SetTranslation(new AsVec2(rc.Centro2D.X, rc.Centro2D.Y)), rc.Raio)
                                : rc.Bulges.Count == vertices.Length
                                    ? new PlateFeatContour(new AsMat2(), vertices, rc.Bulges.ToArray())
                                    : new PlateFeatContour(new AsMat2(), vertices);
                            int st = dobra.AddFeature(feat); feats.Add(feat); criados++;
                            if (rc.Circulo) circulos.Add(feat, rc.Raio);
                            else if (rc.Bulges.Any(b => Math.Abs(b) > 1e-12)) arcos.Add(feat);
                            porDobra[rc.FaceId] = porDobra.TryGetValue(rc.FaceId, out var n) ? n + 1 : 1;
                            log.AppendLine("  furo " + f.Indice + " -> dobra " + rc.FaceId + " (" + rc.Pontos2D.Count + " pts, AddFeature=" + st + ")");
                        }
                    fp.Update();
                    foreach (var kv in porDobra)
                        if (dobras[kv.Key].NumFeatures() - antesN[kv.Key] != kv.Value) throw new InvalidOperationException("Conferência falhou na dobra " + kv.Key + ": esperados " + kv.Value + " recortes novos, contados " + (dobras[kv.Key].NumFeatures() - antesN[kv.Key]) + ".");
                    foreach (var kv in antesN) if (!porDobra.ContainsKey(kv.Key) && dobras[kv.Key].NumFeatures() != kv.Value) throw new InvalidOperationException("Dobra " + kv.Key + " sem furo planejado foi alterada: abortado.");
                }
                else if (obj is Plate p)
                {
                    int n0 = p.NumFeatures();
                    foreach (var f in plano.Furos)
                    {
                        var rc = f.Recortes[0];
                        var feat = rc.Circulo ? new PlateFeatContour(new AsMat2().SetTranslation(new AsVec2(rc.Centro2D.X, rc.Centro2D.Y)), rc.Raio)
                                              : new PlateFeatContour(new AsMat2(), rc.Pontos2D.Select(q => new AsPt2(q.X, q.Y)).ToArray());
                        int st = p.AddFeature(feat); feats.Add(feat); criados++;
                        if (rc.Circulo) circulos.Add(feat, rc.Raio);
                        log.AppendLine("  furo " + f.Indice + string.Format(Ci, " centro ({0:0.###}; {1:0.###}) AddFeature={2}", f.Centro.X, f.Centro.Y, st));
                    }
                    if (p.NumFeatures() - n0 != esperados) throw new InvalidOperationException("Conferência falhou: esperados " + esperados + " recortes novos, contados " + (p.NumFeatures() - n0) + ".");
                }
                else throw new InvalidOperationException("Tipo de chapa mudou.");
                foreach (var feat in feats)
                {
                    if (circulos.TryGetValue(feat, out double raioEsperado))
                    {
                        if (!double.IsFinite(feat.Radius) || Math.Abs(feat.Radius - raioEsperado) > 1e-5)
                            throw new InvalidOperationException("Conferência falhou: o raio do furo circular no AS diverge do planejado.");
                        continue;
                    }
                    var poly = feat.GetContourPolygon(0);
                    // Um semicírculo fechado por uma corda é válido com dois vértices e um arco.
                    if (poly == null || poly.Length < (arcos.Contains(feat) ? 2 : 3)) throw new InvalidOperationException("Conferência falhou: um recorte criado não devolveu contorno.");
                }
                if (criados != esperados) throw new InvalidOperationException("Conferência falhou: " + criados + " de " + esperados + " recortes.");
                da.Commit();
                return plano.Furos.Count + " furo(s) criados (" + criados + " recorte(s)) na chapa " + antes.Handle + ". " + plano.Resumo().Split('\n')[1].Trim() + "\n" + log;
            }
            catch
            {
                try { da.DiscardAllChanges(); } catch { }
                throw;
            }
        }
    }
}
