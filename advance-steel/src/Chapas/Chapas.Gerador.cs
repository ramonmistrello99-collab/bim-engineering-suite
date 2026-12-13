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

    public static partial class Gerador
    {
        public const int ATRIB = 9;   // mesmo atributo de usuário do guarda-corpo (etiqueta de origem)
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        static double Num(JsonElement r, string nome, double padrao) => r.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : padrao;
        static string Txt(JsonElement r, string nome, string padrao) => r.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : padrao;
        static V3 Vet(JsonElement r, string nome, V3 padrao)
        {
            if (!r.TryGetProperty(nome, out var v) || v.ValueKind != JsonValueKind.Array) return padrao;
            var a = v.EnumerateArray().Select(x => x.GetDouble()).ToArray();
            return new V3(a[0], a[1], a[2]);
        }
        /// <summary>Eixos locais da peça: "ex"/"ey"/"ez" (plano do Revit), senão "n" (eixo antigo), senão os eixos globais.</summary>
        public static Ref3 Eixos(JsonElement r)
        {
            bool tx = r.TryGetProperty("ex", out _), tz = r.TryGetProperty("ez", out _);
            if (tx && tz)
            {
                V3 x = Vet(r, "ex", new V3(1, 0, 0)), z = Vet(r, "ez", new V3(0, 0, 1));
                x = (x - z.Unit * x.Dot(z.Unit)).Unit;                 // garante X ⟂ Z (arredondamento do JSON)
                return new Ref3(x, z.Cross(x), z);
            }
            return r.TryGetProperty("n", out _) ? Ref3.DeZ(Vet(r, "n", new V3(0, 0, 1))) : Ref3.Global;
        }

        // teste: limita as dobras e grava cada passo num arquivo (se o AS travar, a última linha mostra onde)
        static int MaxDobras = 0; static string ArqRastro = null;
        static bool Rastreando => ArqRastro != null;
        static void Rastro(string s) { if (ArqRastro == null) return; try { System.IO.File.AppendAllText(ArqRastro, DateTime.Now.ToString("HH:mm:ss.fff") + " " + s + Environment.NewLine); } catch { } }

        /// <summary>Chapas do plano: {"chapas":[...]} (plano do Revit, que também traz paineis/escadas) ou uma chapa solta com "tipo".</summary>
        public static List<JsonElement> Lista(JsonElement raiz) =>
            raiz.TryGetProperty("chapas", out var cs) && cs.ValueKind == JsonValueKind.Array ? cs.EnumerateArray().ToList()
            : raiz.TryGetProperty("tipo", out _) ? new List<JsonElement> { raiz } : new List<JsonElement>();

        /// <summary>
        /// Plano completo (comando RMV1_CHAPAS): virolas, anéis e cones facetados pela API; cones nativos pelo comando do AS,
        /// encadeados pelo comando "continuacao" (ex.: RMV1_CHAPAS_POS).
        /// </summary>
        public static string ProcessaPlano(string plano, string continuacao) => ProcessaPlano(plano, continuacao, false);
        /// <param name="sujoAntes">modelo com alterações não salvas antes do comando (guardado no estado da cadeia: não salva no fim)</param>
        public static string ProcessaPlano(string plano, string continuacao, bool sujoAntes)
        {
            // 28/10/2026 (ensaio, item 15): num DWG nunca salvo o .pagchapas.json ia para uma pasta relativa e o erro era engolido.
            // ArquivoPlanoModelo recusa antes de criar qualquer chapa; outra falha de gravação vira AVISO no resultado.
            string destino = ArquivoPlanoModelo();
            string aviso = "";
            try { GuardaPlano(plano); }   // descrições das peças para o detalhamento (Detalhamento.Executa)
            catch (Exception ex) { aviso = "AVISO: descrições das chapas não gravadas em " + destino + " (" + ex.Message + "); o Detalhar chapas usará a descrição padrão." + Environment.NewLine; }
            string log = aviso + GeraArquivo(plano);
            string cones = ConeNativo.ConeIniciarCom(plano, continuacao, log, sujoAntes);
            return log + cones;
        }

        public const string ArquivoNaoSalvo = "Salve o DWG (Ctrl+S, na pasta da obra) antes de importar as chapas do Revit: a descrição das chapas (<modelo>.pagchapas.json) fica ao lado do arquivo e o Detalhar chapas depende dela. Nada foi importado.";
        /// <summary>Acumula as chapas do plano (por id) em &lt;dwg&gt;.pagchapas.json, ao lado do modelo: o detalhamento lê os parâmetros daí.</summary>
        public static string ArquivoPlanoModelo()
        {
            string dwg = Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument.Name;
            if (!System.IO.Path.IsPathRooted(dwg) || !System.IO.File.Exists(dwg))
                throw new InvalidOperationException(ArquivoNaoSalvo);
            return System.IO.Path.ChangeExtension(dwg, null) + ".pagchapas.json";
        }
        static void GuardaPlano(string plano)
        {
            string destino = ArquivoPlanoModelo();
            var todas = new Dictionary<string, System.Text.Json.Nodes.JsonNode>();
            void Junta(string arq)
            {
                if (!System.IO.File.Exists(arq)) return;
                var raiz = System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllText(arq));
                if (raiz?["chapas"] is System.Text.Json.Nodes.JsonArray a)
                    foreach (var c in a) { string id = c?["id"]?.GetValue<string>(); if (!string.IsNullOrEmpty(id)) todas[id] = c.DeepClone(); }
            }
            Junta(destino); Junta(plano);
            var saida = new System.Text.Json.Nodes.JsonObject { ["projeto"] = System.IO.Path.GetFileNameWithoutExtension(destino), ["chapas"] = new System.Text.Json.Nodes.JsonArray(todas.Values.ToArray()) };
            System.IO.File.WriteAllText(destino, saida.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }

        /// <summary>
        /// Entrada em CONTEXTO DE COMANDO (PAGCH_EXEC / comando do plugin): arquivo JSON com uma chapa ou {"chapas":[...]}.
        /// cone -> comando nativo do AS ("metodo":"facetado" usa a chapa dobrada pela API); anel / anel_plano -> API.
        /// </summary>
        public static string GeraArquivo(string arquivo)
        {
            var log = new StringBuilder();
            using var jd = JsonDocument.Parse(System.IO.File.ReadAllText(arquivo));
            var raiz = jd.RootElement;
            MaxDobras = (int)Num(raiz, "maxdobras", 0); ArqRastro = Txt(raiz, "rastro", null);
            var lista = Lista(raiz);
            if (lista.Count == 0) return "o plano não tem chapas (\"chapas\": [...])" + Environment.NewLine;
            foreach (var c in lista)
            {
                string tipo = Txt(c, "tipo", ""), id = Txt(c, "id", "teste");
                try
                {
                    // cone nativo: sempre pela etapa encadeada (ConeNativo.ConeIniciarCom/ConePos). O comando de chapa cônica chamado
                    // DENTRO de outro comando (Editor.Command) não cria a peça; o desvio desligado (ConeAninhado/ConeNativo.Cria) saiu em 28/10/2026.
                    if ((tipo == "cone" && Txt(c, "metodo", "nativo") == "nativo") || Loft.Tipos.Contains(tipo))
                    {
                        log.AppendLine(tipo + " " + id + ": pelo comando do AS (etapa encadeada)");
                        // boca de lobo com "comp" > 0: tubo principal (virola pela API) com o furo da sela - 22/10/2026
                        if (tipo == "boca_lobo" && Num(c, "comp", 0) > 0)
                            using (var da = new DocumentAccess(null, false)) { log.AppendLine(TuboBocaLobo(c)); da.Commit(); }
                    }
                    else
                    {
                        using (var da = new DocumentAccess(null, false))
                        {
                            log.AppendLine(tipo == "cone" ? Cone(c) : tipo == "anel" ? Virola(c) : tipo == "anel_plano" || tipo == "disco" ? Anel(c) : tipo == "perfil" ? Perfil(c) : "tipo desconhecido: " + tipo);
                            da.Commit();
                        }
                    }
                }
                // 28/10/2026: "ref"/"raio" faltando no plano ou "ref" desconhecido (PlanoChapa): esta chapa não é criada; o resto do plano segue
                catch (FormatException ex) when (PlanoChapa.EhRecusa(ex.Message)) { log.AppendLine(tipo + " " + id + ": ERRO " + ex.Message); }
                catch (Exception ex) { log.AppendLine(tipo + " " + id + ": ERRO " + ex.GetType().Name + " " + ex.Message); }
            }
            return log.ToString();
        }

        /// <summary>Ponto de entrada (dev loader / plano do Revit): uma chapa ou {"chapas":[...]}.</summary>
        public static string Gera(string json)
        {
            var log = new StringBuilder();
            using var jd = JsonDocument.Parse(json);
            MaxDobras = (int)Num(jd.RootElement, "maxdobras", 0); ArqRastro = Txt(jd.RootElement, "rastro", null);
            var lista = jd.RootElement.TryGetProperty("chapas", out var cs) ? cs.EnumerateArray().ToList() : new List<JsonElement> { jd.RootElement };
            using (var da = new DocumentAccess(null, false))
            {
                foreach (var c in lista)
                {
                    string tipo = Txt(c, "tipo", "");
                    if (tipo == "cone") log.AppendLine(Cone(c));
                    else if (tipo == "anel") log.AppendLine(Virola(c));
                    else if (tipo == "anel_plano") log.AppendLine(Anel(c));
                    else log.AppendLine("tipo desconhecido: " + tipo);
                }
                da.Commit();
            }
            return log.ToString();
        }

        /// <summary>
        /// Mede a planificação de uma chapa dobrada pelo contorno externo da API (já desdobrado num plano): as 2 emendas são os
        /// 2 maiores trechos; entre elas ficam as bocas. Grupos de trechos curtos (alívios de dobra, &lt; 30 mm) viram uma reta.
        /// </summary>
        public static (double maior, double menor, double em1, double em2, int n) MedePlanificacao(FoldedPlate fp)
        {
            var vs = fp.GetOuterContour(new Autodesk.AdvanceSteel.Geometry.Matrix3d(), true, true, Autodesk.AdvanceSteel.Modeler.BodyContext.eBodyContext.kNC).Vertices.Select(V3.Of).ToList();
            // remove vértices repetidos consecutivos
            var p = new List<V3>(); foreach (var v in vs) if (p.Count == 0 || (v - p[p.Count - 1]).Len > 1e-6) p.Add(v);
            if ((p[0] - p[p.Count - 1]).Len < 1e-6) p.RemoveAt(p.Count - 1);
            int n = p.Count; var seg = Enumerable.Range(0, n).Select(i => (a: p[i], b: p[(i + 1) % n])).ToList();
            var ord = Enumerable.Range(0, n).OrderByDescending(i => (seg[i].b - seg[i].a).Len).Take(2).OrderBy(i => i).ToArray();
            double Col(List<(V3 a, V3 b)> s)
            {
                // Uma boca pequena pode ser composta inteiramente de facetas abaixo de
                // 30 mm. Unir toda a cadeia como corda reduz o perímetro e descalibra o cone.
                if (CalibracaoCone.BocaTodaCurta(s.Select(t => (t.b - t.a).Len)))
                    return s.Sum(t => (t.b - t.a).Len);
                double tot = 0; int i = 0;
                while (i < s.Count)
                {
                    if ((s[i].b - s[i].a).Len >= 30) { tot += (s[i].b - s[i].a).Len; i++; continue; }
                    int j = i; while (j < s.Count && (s[j].b - s[j].a).Len < 30) j++;
                    tot += (s[j - 1].b - s[i].a).Len; i = j;
                }
                return tot;
            }
            var A = seg.Skip(ord[0] + 1).Take(ord[1] - ord[0] - 1).ToList();
            var B = seg.Skip(ord[1] + 1).Concat(seg.Take(ord[0])).ToList();
            double la = Col(A), lb = Col(B);
            return (Math.Max(la, lb), Math.Min(la, lb), (seg[ord[0]].b - seg[ord[0]].a).Len, (seg[ord[1]].b - seg[ord[1]].a).Len, n);
        }

#if PAG_DEV
        /// <summary>
        /// TESTE (dev): roda o fluxo R.M.V1 já carregado no AS (Runtime.Configure / Runtime.Generate / Verify) em contexto de
        /// comando - a fila de API espera ExecuteInCommandContextAsync, que não roda com a tela bloqueada.
        /// arquivo JSON: {"configure":{...argumentos da API...},"acoes":["generate","verify"]}
        /// </summary>
        public static string Rmv1(string arquivo)
        {
            using var jd = JsonDocument.Parse(System.IO.File.ReadAllText(arquivo));
            var asm = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetType("RMV1.Runtime") != null).LastOrDefault();
            if (asm == null) return "AS RM 1.1 não carregado";
            var rt = asm.GetType("RMV1.Runtime"); var sb = new StringBuilder("AS RM 1.1: " + System.IO.Path.GetFileName(asm.Location) + "\n");
            var op = new JsonSerializerOptions { WriteIndented = true, ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles };
            object Chama(string m, params object[] a) { try { return rt.GetMethod(m).Invoke(null, a); } catch (System.Reflection.TargetInvocationException ex) { throw ex.InnerException ?? ex; } }
            void Salva0() { int dbmod = Convert.ToInt32(Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("DBMOD")); if (dbmod != 0) { sb.AppendLine("DBMOD " + dbmod + " -> QSAVE"); Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument.Editor.Command("_.QSAVE"); } }
            if (jd.RootElement.TryGetProperty("configure", out var cf)) { Salva0(); Chama("Configure", cf); sb.AppendLine("configure ok"); }
            void Salva()
            {
                int dbmod = Convert.ToInt32(Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("DBMOD"));
                if (dbmod != 0) { sb.AppendLine("DBMOD " + dbmod + " -> QSAVE"); Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument.Editor.Command("_.QSAVE"); }
            }
            Salva();
            // "chamar": [{"tipo":"RMV1.Base.Desenho.Desenhista","metodo":"Publicar","arg":"spec.json"}] - qualquer estático do R.M.V1 com 1 string
            if (jd.RootElement.TryGetProperty("chamar", out var ch))
                foreach (var c in ch.EnumerateArray())
                {
                    string tp = c.GetProperty("tipo").GetString(), me = c.GetProperty("metodo").GetString();
                    try
                    {
                        var argv = c.TryGetProperty("args", out var aa) ? aa.EnumerateArray().Select(x => (object)x.GetString()).ToArray() : c.TryGetProperty("arg", out var ar) ? new object[] { ar.GetString() } : new object[0];
                        var ty = asm.GetType(tp, true); var mi = ty.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).First(m => m.Name == me && m.GetParameters().Length == argv.Length);
                        var r = mi.Invoke(null, argv);
                        sb.AppendLine("== " + tp + "." + me + "\n" + (r is string s ? s : JsonSerializer.Serialize(r, op)));
                    }
                    catch (System.Reflection.TargetInvocationException ex) { sb.AppendLine("== " + me + " ERRO: " + ex.InnerException?.GetType().Name + ": " + ex.InnerException?.Message + "\n" + ex.InnerException?.StackTrace); }
                    catch (Exception ex) { sb.AppendLine("== " + me + " ERRO: " + ex.GetType().Name + ": " + ex.Message); }
                }
            if (jd.RootElement.TryGetProperty("acoes", out var ac))
                foreach (var a in ac.EnumerateArray().Select(x => x.GetString()))
                {
                    try
                    {
                        object r = a == "generate" ? Chama("Generate", false) : a == "materials" ? Chama("Materials", true) : a == "verify" ? Chama("Verify") : null;
                        sb.AppendLine("== " + a + "\n" + JsonSerializer.Serialize(r, op));
                    }
                    catch (Exception ex) { sb.AppendLine("== " + a + " ERRO: " + ex.GetType().Name + ": " + ex.Message); break; }
                }
            return sb.ToString();
        }
#endif

        /// <summary>
        /// Dados para as folhas de planificação (detalhamento): por chapa PAGCH - marca (SinglePartNumber), nota, material,
        /// espessura, contorno planificado (kNC) e as faces 3D (vistas da peça formada) -> &lt;arquivo&gt;.detalhe.json.
        /// </summary>
        public static string ExportaDetalhe(string arquivo)
        {
            var itens = new List<object>();
            double[] P3(Autodesk.AdvanceSteel.Geometry.Point3d p) => new[] { Math.Round(p.x, 3), Math.Round(p.y, 3), Math.Round(p.z, 3) };
            using (var da = new DocumentAccess(null, true))
            {
                DatabaseManager.GetModelObjectIds(out ObjectId[] ids);
                foreach (var oid in ids)
                {
                    if (!(DatabaseManager.Open(oid) is AtomicElement ae)) continue;
                    string t = null; try { t = ae.GetUserAttribute(ATRIB); } catch { }
                    if (string.IsNullOrEmpty(t) || !t.StartsWith("PAGCH:")) continue;
                    string marca = ""; try { marca = ae.SinglePartNumber ?? ""; } catch { }
                    var faces = new List<double[][]>(); double[][] dev = null; string tipo; double esp;
                    if (ae is FoldedPlate fp)
                    {
                        tipo = "dobrada"; esp = fp.Thickness;
                        try { dev = fp.GetOuterContour(new Autodesk.AdvanceSteel.Geometry.Matrix3d(), true, true, Autodesk.AdvanceSteel.Modeler.BodyContext.eBodyContext.kNC)?.Vertices.Select(P3).ToArray(); } catch { }
                        foreach (var f in fp.GetAllFolds()) { try { f.GetBaseContourPolygon(0, out Autodesk.AdvanceSteel.Geometry.Point3d[] pc); if (pc != null) faces.Add(pc.Select(P3).ToArray()); } catch { } }
                    }
                    else if (ae is Plate pl)
                    {
                        tipo = "plana"; esp = pl.Thickness;
                        try { pl.GetBaseContourPolygon(0, out Autodesk.AdvanceSteel.Geometry.Point3d[] pc); dev = pc?.Select(P3).ToArray(); if (dev != null) faces.Add(dev); } catch { }
                    }
                    else continue;
                    string conj = ""; try { conj = ae.MainPartNumber ?? ""; } catch { }
                    itens.Add(new { id = t.Substring(6), marca, conj, nota = ae.Note ?? "", mat = ae.Material ?? "", esp, tipo, handle = ae.Handle, dev, faces });
                }
            }
            System.IO.File.WriteAllText(arquivo + ".detalhe.json", JsonSerializer.Serialize(itens));
            return itens.Count + " chapa(s) em " + arquivo + ".detalhe.json";
        }

        /// <summary>Apaga os objetos gerados antes com a mesma etiqueta (rodar de novo substitui, como no guarda-corpo).</summary>
        static int Apaga(string id)
        {
            string tag = "PAGCH:" + id; int n = 0;
            DatabaseManager.GetModelObjectIds(out ObjectId[] ids);
            foreach (var oid in ids)
            {
                if (!(DatabaseManager.Open(oid) is AtomicElement ae)) continue;
                string t = null; try { t = ae.GetUserAttribute(ATRIB); } catch { }
                if (t == tag || (t != null && t.StartsWith(tag + "#"))) { ae.DelFromDb(); n++; }   // "#k" = gomos de uma curva
            }
            return n;
        }

        public static void PropsPublico(AtomicElement e, string mat, string id, string nota) => Props(e, mat, id, nota);
        /// <summary>Nota da peça: o "item" do plano (marca do Revit) ou a descrição padrão.</summary>
        static double JustRel = 1.0;   // justificação das dobras (fibra da planificação) da próxima chapa dobrada pela API
        static string Nota(JsonElement c, string padrao) { string it = Txt(c, "item", ""); return string.IsNullOrWhiteSpace(it) ? padrao : it; }
        public static int ApagaTag(string id) => Apaga(id);

        static void Props(AtomicElement e, string mat, string id, string nota)
        {
            try { e.Material = mat; } catch (Exception ex) { throw new Exception("material '" + mat + "': " + ex.Message); }
            e.Note = nota;
            try { e.SetUserAttribute(ATRIB, "PAGCH:" + id); } catch { }
        }

        static string Cone(JsonElement c)
        {
            double e = Num(c, "e", 6.35);
            int n = (int)Num(c, "ndiv", 16);
            string id = Txt(c, "id", "teste"), mat = Txt(c, "mat", "ASTMA36"), rf = PlanoChapa.Ref(c);   // obrigatório (antes "medio")
            var g = new ConeGeo(Vet(c, "o", new V3(0, 0, 0)), Num(c, "d1", 1000), Num(c, "d2", 500), Num(c, "h", 875),
                                Num(c, "x1", 0), Num(c, "y1", 0), Num(c, "inc", 0), e, n, rf, Num(c, "emenda", 0), Eixos(c));
            var sb = new StringBuilder("cone " + id + ": " + g.Tri.Count + " triângulos");
            var fpc = Dobrada(g, e, mat, id, Nota(c, "TRONCO CONE EXC"), sb);
            sb.Append(string.Format(CI, " | geratriz da emenda {0:0.0} mm", (g.T[0] - g.B[0]).Len));
            sb.Append(Furos(fpc, c));
            return sb.ToString();
        }

        // perfil dobrado reto: {"tipo":"perfil","perfil":"50,90,200,90,50","comp":1000,"e":6.35,"ref":"externo","o":[..],"ex":[..],"ez":[..]}
        static string Perfil(JsonElement c)
        {
            double e = Num(c, "e", 6.35);
            string id = Txt(c, "id", "teste"), mat = Txt(c, "mat", "ASTMA36"), rf = PlanoChapa.Ref(c);   // obrigatório (antes "externo")
            var g = new PerfilGeo(Vet(c, "o", new V3(0, 0, 0)), Eixos(c), Txt(c, "perfil", "50,90,200,90,50"), Num(c, "comp", 1000), e, rf, Num(c, "desloc", -e / 2));
            // 22/10: face z=0 a -e/2 + fibra 0,5 = face média sobre a linha do perfil (medido Z local 0,00); planificação = linha média
            JustRel = Num(c, "just_rel", 0.5);
            var sb = new StringBuilder("perfil " + id + ": " + g.Tri.Count + " faces");
            var fp = Dobrada(g, e, mat, id, Nota(c, "CHAPA DOBRADA"), sb);
            sb.Append(Furos(fp, c));
            try { var m = MedePlanificacao(fp); sb.Append(string.Format(CI, " | planificado (AS) {0:0.0} x {1:0.0}", Math.Max(m.maior, m.em1), Math.Min(m.maior, m.em1))); } catch { }
            return sb.ToString();
        }

        // virola (anel vertical de tanque) ou segmento: {"tipo":"anel","d":3000,"alt":1500,"ang":360,"ang0":0,"e":6.35,"ndiv":64,"ref":"medio","o":[..],"n":[0,0,1]}
        static string Virola(JsonElement c)
        {
            double e = Num(c, "e", 6.35), ang = Num(c, "ang", 360);
            string id = Txt(c, "id", "teste"), mat = Txt(c, "mat", "ASTMA36"), rf = PlanoChapa.Ref(c);   // obrigatório (antes "medio")
            var g = new VirolaGeo(Vet(c, "o", new V3(0, 0, 0)), Eixos(c), Num(c, "d", 3000), Num(c, "alt", 1500),
                                  ang, Num(c, "ang0", 0), e, (int)Num(c, "ndiv", 64), rf, Num(c, "desloc", -e / 2));
            // 22/10: o AS põe a face z=0 no contorno; face em Rm-e/2 + fibra 0,5 = linha média em Rm e planificação π·Dm (medido)
            JustRel = Num(c, "just_rel", 0.5);
            var sb = new StringBuilder((ang >= 359.999 ? "anel " : "semi-anel ") + id + ": " + g.Tri.Count + " faces");
            var fp = Dobrada(g, e, mat, id, Nota(c, ang >= 359.999 ? "ANEL" : "SEMI ANEL"), sb);
            sb.Append(string.Format(CI, " | desenvolvido esperado {0:0.0} x {1:0.0} mm", g.Dev, Num(c, "alt", 1500)));
            sb.Append(Furos(fp, c));
            try { var m = MedePlanificacao(fp); double comp = Math.Abs(m.em1 - Num(c, "alt", 1500)) < 1 ? m.maior : m.em1; sb.Append(string.Format(CI, " | planificado (AS) {0:0.0}", Math.Max(m.maior, m.em1))); } catch { }
            return sb.ToString();
        }

        // CreateFoldedPlate pela API tipada dá NullReference: o "out featureObjectIds" chega nulo na ponte C++. Por reflexão,
        // com o vetor inicializado, funciona (testado 21/10/2026 nos métodos 0, 1 e 2).
        static readonly System.Reflection.MethodInfo CriaDobrada8 = typeof(FoldedPlate).GetMethods().First(m => m.Name == "CreateFoldedPlate" && m.GetParameters().Length == 8);
        static FoldedPlate Junta(Plate a, Plate b, V3 pa, V3 pb, int foldA, int metodo, int foldB = 0)
        {
            try { return (FoldedPlate)CriaDobrada8.Invoke(null, new object[] { a, b, pa.P, pb.P, foldA, foldB, new ObjectId[0], metodo }); }
            catch (System.Reflection.TargetInvocationException tie) { throw tie.InnerException ?? tie; }
        }

        /// <summary>Junta faces vizinhas coplanares num polígono só (o AS não cria dobra de 0°: a junta falhava em silêncio).</summary>
        static void JuntaCoplanares(Facetado g, out List<V3[]> faces, out List<V3[]> arestas)
        {
            faces = new List<V3[]> { g.Tri[0] }; arestas = new List<V3[]>();
            for (int i = 1; i < g.Tri.Count; i++)
            {
                var cur = faces[faces.Count - 1]; var nx = g.Tri[i]; var ar = g.Aresta[i - 1];
                V3 n1 = g.Normal(cur), n2 = g.Normal(nx);
                if (n1.Dot(n2) > Math.Cos(0.05 * Math.PI / 180))
                {
                    // insere o(s) vértice(s) de nx que não estão na aresta comum entre os dois vértices da aresta em cur
                    var extra = nx.Where(p => (p - ar[0]).Len > 1e-6 && (p - ar[1]).Len > 1e-6).ToList();
                    var l = cur.ToList();
                    int ia = l.FindIndex(p => (p - ar[0]).Len < 1e-6), ib = l.FindIndex(p => (p - ar[1]).Len < 1e-6);
                    if (ia >= 0 && ib >= 0 && extra.Count >= 1)
                    {
                        int pos = (ia + 1) % l.Count == ib ? ia + 1 : ((ib + 1) % l.Count == ia ? ib + 1 : -1);
                        if (pos >= 0) { l.InsertRange(pos, extra); faces[faces.Count - 1] = l.ToArray(); continue; }
                    }
                }
                faces.Add(nx); arestas.Add(ar);
            }
        }

        /// <summary>Chapa dobrada de faces POLIGONAIS (triângulos do cone): cada face é chapa plana juntada à anterior pela aresta.</summary>
        static FoldedPlate DobradaPorJuntas(Facetado g, double e, string mat, string id, string nota, StringBuilder sb)
        {
            int apagados = Apaga(id);
            if (apagados > 0) sb.Append(" | substituiu " + apagados + " objeto(s) anteriores");
            JuntaCoplanares(g, out var faces, out var arestas);
            sb.Append(" | " + faces.Count + " faces planas");
            int limite = MaxDobras > 0 ? Math.Min(faces.Count, MaxDobras + 1) : faces.Count;
            Plate Cria(V3[] t) { var p = new Plate(new AsPlane(t[0].P, g.Normal(t).V), t.Select(q => q.P).ToArray(), e); p.WriteToDb(); try { p.Portioning = 0.5; } catch { } return p; }
            V3 Perto(V3[] t, V3[] ar) { V3 m = (ar[0] + ar[1]) * 0.5, c = new V3(0, 0, 0); foreach (var q in t) c = c + q; c = c * (1.0 / t.Length); return m + (c - m).Unit * Math.Min(5, (c - m).Len / 2); }
            Plate atual = Cria(faces[0]); FoldedPlate fp = null; int ok = 0; var erros = new List<string>();
            var rel = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 1; i < limite; i++)
            {
                var ar = arestas[i - 1];
                var nova = Cria(faces[i]);
                V3 pa = Perto(faces[i - 1], ar), pb = Perto(faces[i], ar);
                try
                {
                    PlateFold dobraA = fp?.GetFold(pa.P);
                    int foldA = fp == null ? 0 : (dobraA?.Id ?? -1);
                    int nAntes = fp == null ? 1 : fp.GetAllFolds().Length;
                    string antes = fp == null ? "-" : fp.Handle + "/" + nAntes, hNova = nova.Handle;
                    FoldedPlate res = null; int usado = -1;
                    foreach (int metodo in new[] { 0, 1, 2 })
                    {
                        try { res = Junta((Plate)fp ?? atual, nova, pa, pb, foldA, metodo); } catch { res = null; }
                        if (res != null && res.GetAllFolds().Length > nAntes) { usado = metodo; break; }
                    }
                    if (usado < 0) { erros.Add("junta " + i + ": a face não entrou na chapa dobrada (dobra " + foldA + ")"); Rastro("junta " + i + " FALHOU"); break; }
                    fp = res;
                    // a espessura da chapa dobrada volta para um lado só depois da junta; as faces soltas estão centradas na linha média
                    // -> cada junta empurrava a face meia espessura e o erro acumulava (dobra vizinha "sumia" a partir da 9ª)
                    double port = double.NaN; try { port = fp.Portioning; if (Math.Abs(port - 0.5) > 1e-6) fp.Portioning = 0.5; } catch { }
                    // a junta COPIA a face para dentro da chapa dobrada; a chapa solta original fica e precisa ser apagada
                    bool novaViva; try { var o = FilerObject.GetFilerObjectByHandle(hNova); novaViva = o != null; if (o is Plate pl && !(o is FoldedPlate)) pl.DelFromDb(); } catch { novaViva = false; }
                    if (i == 1) { try { atual.DelFromDb(); } catch { } }
                    Rastro("junta " + i + ": dobraA " + foldA + " | antes " + antes + " | depois " + fp.Handle + "/" + fp.GetAllFolds().Length + " | portioning era " + port.ToString("0.##", CI) + " | face solta apagada: " + novaViva);
                    ok++;
                }
                catch (Exception ex) { erros.Add("junta " + i + ": " + ex.GetType().Name + " " + ex.Message); nova.DelFromDb(); break; }
            }
            sb.Append(" | juntas " + ok + "/" + (faces.Count - 1) + " em " + rel.ElapsedMilliseconds + " ms");
            if (fp != null) { try { sb.Append(" | dobras na peça " + fp.GetAllFolds().Length + " | chapa dobrada " + fp.Handle); } catch { } Props(fp, mat, id, nota); }
            else Props(atual, mat, id, nota);
            if (erros.Count > 0) sb.Append(" | ERROS: " + string.Join(" ; ", erros));
            return fp;
        }

        /// <summary>Monta a chapa dobrada pela corrente de faces planas (substitui a anterior com a mesma etiqueta).</summary>
        static FoldedPlate Dobrada(Facetado g, double e, string mat, string id, string nota, StringBuilder sb)
        {
            if (g.Tri.Any(t => t.Length != 4)) return DobradaPorJuntas(g, e, mat, id, nota, sb);
            int apagados = Apaga(id);
            if (apagados > 0) sb.Append(" | substituiu " + apagados + " objeto(s) anteriores");
            // chapa dobrada: 1ª dobra = 1ª face; as demais entram por ExtendBy pela aresta comum
            // (doc da API: CreateFoldedPlate deu NullReference com chapas soltas em 21/10/2026)
            AsPlane Pl(V3[] t) { V3 nr = g.Normal(t), u = (t[1] - t[0]).Unit, c0 = new V3(0, 0, 0); foreach (var q in t) c0 = c0 + q; return new AsPlane((c0 * (1.0 / t.Length)).P, u.V, nr.Cross(u).V); }
            // a dobra nasce retangular (L x W no plano dela). Face retangular (virola) nasce já com a medida certa; triângulo
            // recebe o contorno DEPOIS de entrar na chapa dobrada (SetPolygonContour antes do ExtendBy não pega - NC de 21/10/2026
            // saiu com todas as dobras 100 x 100)
            bool Ret(V3[] t) => t.Length == 4 && Math.Abs((t[1] - t[0]).Dot(t[3] - t[0])) < 1e-6 * (t[1] - t[0]).Len * (t[3] - t[0]).Len;
            double Lu(V3[] t) => Ret(t) ? (t[1] - t[0]).Len : 100;
            double Wv(V3[] t) => Ret(t) ? (t[3] - t[0]).Len : 100;
            void Contorno(PlateFold f, V3[] t)
            {
                if (Ret(t)) return;
                // SetPolygonContour é ignorado em dobra e RemoveVertexNear não apaga vértice (21/10/2026): o retângulo de 4
                // vértices vira o triângulo com o 4º vértice no MEIO do lado da boca (alinhado = mesma forma), na mesma ordem
                // (anti-horária em volta da normal da dobra) que o retângulo original
                V3[] q = t;
                if (t.Length == 3)
                {
                    int bk = 0;   // lado da boca = o que não é aresta de junta (tem os 2 vértices na mesma boca: mesma altura no cone)
                    double melhor = double.MaxValue;
                    for (int k = 0; k < 3; k++) { double dz = Math.Abs(t[k].Z - t[(k + 1) % 3].Z) - (t[k] - t[(k + 1) % 3]).Len * 1e-3; if (dz < melhor) { melhor = dz; bk = k; } }
                    var l = new List<V3>();
                    for (int k = 0; k < 3; k++) { l.Add(t[k]); if (k == bk) l.Add((t[k] + t[(k + 1) % 3]) * 0.5); }
                    q = l.ToArray();
                }
                V3 nf = V3.Of(f.Normal);
                if ((q[1] - q[0]).Cross(q[2] - q[0]).Dot(nf) < 0) q = q.Reverse().ToArray();
                for (int k = 0; k < q.Length; k++) f.SetBaseContourVertex(k, q[k].P);
                if (Rastreando) { AsPt[] pc = null; try { f.GetBaseContourPolygon(0, out pc); } catch { } Rastro("  contorno da dobra " + f.Id + ": " + (pc == null ? "?" : pc.Length + " vértices " + string.Join(" ", pc.Select(q => V3.Of(q).ToString())))); }
            }
            var fp = new FoldedPlate(Pl(g.Tri[0]), new AsPt(0, 0, 0), Lu(g.Tri[0]), Wv(g.Tri[0]), e);
            fp.WriteToDb();
            Contorno(fp.GetFold(fp.MainFoldId), g.Tri[0]);
            try { fp.Portioning = 0.5; } catch (Exception ex) { sb.Append(" | Portioning: " + ex.Message); }
            int anterior = fp.MainFoldId, ok = 0, invertidas = 0; var erros = new List<string>();
            var rel = System.Diagnostics.Stopwatch.StartNew();
            int limite = MaxDobras > 0 ? Math.Min(g.Tri.Count, MaxDobras + 1) : g.Tri.Count;
            Rastro("inicio " + id + " faces " + g.Tri.Count + " limite " + (limite - 1));
            for (int i = 1; i < limite; i++)
            {
                Rastro("dobra " + i + " t=" + rel.ElapsedMilliseconds + " ms");
                V3 a = g.Aresta[i - 1][0], b = g.Aresta[i - 1][1];
                int novo = int.MinValue;
                foreach (bool inv in new[] { false, true })
                {
                    try
                    {
                        var pf = new PlateFold(Pl(g.Tri[i]), new AsPt(0, 0, 0), Lu(g.Tri[i]), Wv(g.Tri[i]), e);
                        novo = inv ? fp.ExtendBy(pf, anterior, b.P, a.P) : fp.ExtendBy(pf, anterior, a.P, b.P);
                        if (novo >= 0) { if (inv) invertidas++; Contorno(fp.GetFold(novo), g.Tri[i]); break; }
                    }
                    catch (Exception ex) { if (inv) erros.Add("dobra " + i + ": " + ex.GetType().Name + " " + ex.Message); }
                }
                if (novo < 0 || novo == int.MinValue) { if (erros.Count == 0 || !erros[erros.Count - 1].StartsWith("dobra " + i)) erros.Add("dobra " + i + ": ExtendBy retornou " + novo); break; }
                anterior = novo; ok++;
            }
            Rastro("fim das dobras t=" + rel.ElapsedMilliseconds + " ms");
            // juntas com justificação 1: a planificação da virola sai com o comprimento exato da linha média (com 0, padrão do
            // ExtendBy, sobrava ângulo x espessura por dobra: +9,4 mm em 90° Ø3000 - medido 21/10/2026)
            foreach (var r in fp.GetAllFoldRelations()) { try { r.Justification = JustRel; } catch { } }
            sb.Append(" | dobras ligadas " + ok + "/" + (g.Tri.Count - 1) + (invertidas > 0 ? " (" + invertidas + " na ordem inversa)" : "") + " em " + rel.ElapsedMilliseconds + " ms");
            try { fp.Update(); } catch (Exception ex) { sb.Append(" | Update: " + ex.Message); }
            try { sb.Append(" | dobras na peça " + fp.GetAllFolds().Length + " | chapa dobrada " + fp.Handle); } catch (Exception ex) { sb.Append(" | leitura: " + ex.Message); }
            Props(fp, mat, id, nota);
            if (erros.Count > 0) sb.Append(" | ERROS: " + string.Join(" ; ", erros));
            return fp;
        }

        // anel plano (fundo, anel de reforço): {"tipo":"anel_plano","de":3000,"di":2600,"ang":360,...}
        /// <summary>Tubo principal da boca de lobo: virola Ø dp x comp no eixo X local, centrada em o, furada pela sela do ramal.
        /// Etiqueta "&lt;id&gt;-TUBO" (sem "#": o ApagaTag do ramal não a apaga).</summary>
        static string TuboBocaLobo(JsonElement c)
        {
            double e = Num(c, "e", 6.35), comp = Num(c, "comp", 0);
            string id = Txt(c, "id", "teste") + "-TUBO", mat = Txt(c, "mat", "ASTMA36"), rf = PlanoChapa.Ref(c);   // obrigatório (antes "medio")
            Apaga(id);
            var f = Eixos(c); V3 o = Vet(c, "o", new V3(0, 0, 0));
            var ft = new Ref3(f.Y, f.Z, f.X);       // eixo da virola (Z) = X da boca de lobo
            var g = new VirolaGeo(o - f.X * (comp / 2), ft, Num(c, "dp", 800), comp, 360, 0, e, (int)Num(c, "ndiv_tubo", 64), rf, -e / 2);
            JustRel = 0.5;
            var sb = new StringBuilder("tubo " + id + ": " + g.Tri.Count + " faces");
            var fp = Dobrada(g, e, mat, id, Nota(c, "TUBO PRINCIPAL"), sb);
            if (fp == null) return sb.Append(" | chapa NÃO criada").ToString();
            // furo do ramal = cilindro médio do ramal projetado pelo seu eixo (mesma sela do AS); o trecho (do eixo principal até o topo)
            // separa a parede de cima (furada) da de baixo
            double be = Num(c, "ang", 90) * Math.PI / 180; V3 dr = f.L(new V3(Math.Cos(be), 0, Math.Sin(be))), a0 = o + f.Y * Num(c, "exc", 0), a1 = a0 + dr * Num(c, "h", 900);
            var ramal = new FuroTuboDef { p0 = new[] { a0.X, a0.Y, a0.Z }, p1 = new[] { a1.X, a1.Y, a1.Z }, d = LinhaMedia.Medio(Num(c, "d", 300), e, rf) };
            var lista = new List<FuroTuboDef> { ramal }; try { lista.AddRange(FuroTubo.Parse(c)); } catch (FormatException fex) { sb.Append(" | furos ERRO " + fex.Message); }
            sb.Append(" | furo: " + FuroVirola.FuraTubos(fp, lista));
            try { var m = MedePlanificacao(fp); sb.Append(string.Format(CI, " | planificado (AS) {0:0.0} x {1:0.0}", Math.Max(m.maior, m.em1), Math.Min(m.maior, m.em1))); } catch { }
            return sb.ToString();
        }

        static string Anel(JsonElement c)
        {
            double de = Num(c, "de", 3000), di = Num(c, "di", 2600), ang = Num(c, "ang", 360), a0 = Num(c, "ang0", 0) * Math.PI / 180, e = Num(c, "e", 6.35);
            string id = Txt(c, "id", "teste"), mat = Txt(c, "mat", "ASTMA36");
            if (di < 0 || di >= de) throw new ArgumentException("anel: di deve estar entre 0 e de (0 = disco)");
            Apaga(id);
            var f = Eixos(c);
            V3 o = Vet(c, "o", new V3(0, 0, 0)), nz = f.Z, ux = f.X, uy = f.Y;
            V3 P(double r, double a) => o + ux * (r * Math.Cos(a)) + uy * (r * Math.Sin(a));
            Plate p;
            if (ang >= 359.999)
            {
                p = new Plate(new AsPlane(o.P, ux.V, uy.V), o.P, de / 2);
                p.WriteToDb();
                p.Thickness = e;
                // furo central: contorno circular no sistema da chapa, deslocado até o centro do anel
                var cs = p.GetDefinitionPlaneCS();
                cs.GetCoordSystem(out AsPt org, out AsVec vx, out AsVec vy, out AsVec vz);
                V3 d = o - V3.Of(org);
                var m = new AsMat2(); m.SetTranslation(new AsVec2(d.Dot(V3.Of(vx)), d.Dot(V3.Of(vy))));
                if (di > 0) p.AddFeature(new PlateFeatContour(m, di / 2));
            }
            else
            {
                double sw = ang * Math.PI / 180, b = Math.Tan(sw / 4);
                var v = di > 0 ? new[] { P(de / 2, a0), P(de / 2, a0 + sw), P(di / 2, a0 + sw), P(di / 2, a0) } : new[] { P(de / 2, a0), P(de / 2, a0 + sw), o };
                var poly = AsPoly.CreateFromVerticesAndBulges(v.Select(q => q.P).ToArray(), di > 0 ? new[] { b, 0.0, -b, 0.0 } : new[] { b, 0.0, 0.0 }, nz.V, true, 0.01);
                p = Plate.Create(poly);
                p.WriteToDb();
                p.Thickness = e;
            }
            Props(p, mat, id, Nota(c, di <= 0 ? (ang >= 359.999 ? "DISCO" : "SETOR DE DISCO") : ang >= 359.999 ? "ANEL PLANO" : "SEMI ANEL PLANO"));
            return string.Create(CI, $"anel {id}: De {de:0.#} / Di {di:0.#} / {ang:0.#}° / e {e:0.##} | chapa {p.Handle}") + Furos(p, c);
        }

        /// <summary>Furos de tubo do plano ("furos") na chapa recém-criada: por dobra na chapa dobrada, no plano da chapa plana.
        /// 28/10/2026: antes de cortar, os furos em série vindos do Revit (virola/perfil) são revalidados com a regra do AS
        /// (FurosPlano): problema = a lista inteira é recusada, como a lista inválida.</summary>
        static string Furos(PlateBase pl, JsonElement c)
        {
            List<FuroTuboDef> l;
            try { l = FuroTubo.Parse(c); FurosPlano.Revalida(c, Vet(c, "o", new V3(0, 0, 0)), Eixos(c), l); }
            catch (FormatException fex) { return " | furos ERRO " + fex.Message; }
            if (l.Count == 0 || pl == null) return "";
            try { return " | furos: " + (pl is FoldedPlate fp ? FuroVirola.FuraTubos(fp, l) : pl is Plate p ? FuroVirola.FuraPlana(p, l) : "tipo de chapa sem furo"); }
            catch (Exception ex) { return " | furos ERRO " + ex.Message; }
        }
    }
}
