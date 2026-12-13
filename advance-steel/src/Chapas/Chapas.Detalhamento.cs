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
    /// Detalhamento automático das chapas de caldeiraria (botão "Detalhar chapas"): numeração do AS (só se não estiver em
    /// dia) + NC DSTV-DXF + dados das peças -> gerador Python (folhas de planificação por marca, cotas, tabelas de traçagem)
    /// -> desenhador do R.M.V1 (DesenharOps / DesenharTabelas / GravarNotas / Publicar) -> QA das pranchas (nota).
    /// Precisa rodar em contexto de comando (QSAVE) e do R.M.V1 carregado (desenhador). 21/10/2026.
    /// </summary>
    public static class Detalhamento
    {
#if PAG_DEV
        /// <summary>dev (PAGCH_EXEC): {"python","gerador","qa","prototipo"}</summary>
        public static string Dev(string arquivo)
        {
            using var j = JsonDocument.Parse(System.IO.File.ReadAllText(arquivo)); var r = j.RootElement;
            return Executa(r.GetProperty("python").GetString(), r.GetProperty("gerador").GetString(), r.GetProperty("qa").GetString(), r.GetProperty("prototipo").GetString());
        }
#endif
        public static string Executa(string python, string gerador, string qa, string prototipo) => Executa(python, gerador, qa, prototipo, true);
        /// <param name="numerar">false no fluxo passo a passo do R.M.V1 (preserva ITEM: não roda a numeração do AS; exige as chapas já numeradas)</param>
        public static string Executa(string python, string gerador, string qa, string prototipo, bool numerar)
        {
            var log = new StringBuilder();
            var doc = Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument;
            string dwg = doc.Name;
            if (!System.IO.File.Exists(dwg)) throw new InvalidOperationException("Salve o modelo antes de detalhar.");
            string pasta = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(dwg), System.IO.Path.GetFileNameWithoutExtension(dwg));
            string nc = System.IO.Path.Combine(pasta, "DSTV", "NC"), saida = System.IO.Path.Combine(pasta, "Planificacao");
            System.IO.Directory.CreateDirectory(saida);
            void Salva() { if (Convert.ToInt32(Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("DBMOD")) != 0) doc.Editor.Command("_.QSAVE"); }
            // 1. numeração (as peças iguais recebem a mesma marca; as marcas existentes ficam). Sempre: num desenho novo o AS
            //    dizia "em dia" sem nenhuma marca e o NC saía vazio (teste do botão, 22/10/2026). Os parâmetros de numeração
            //    de uma sessão nova não detectam peças avulsas: liga como fazia o Gerador.Planificar, removido em 28/10/2026 por
            //    não ter chamador (senão as chapas ficam sem marca)
            if (numerar)
            {
            using (var atual = Autodesk.AdvanceSteel.Services.EqualPartsParameters.GetCurrentParameters())
            using (var pr = new Autodesk.AdvanceSteel.Services.EqualPartsParameters(atual))
            {
                pr.DetectSingleParts = true; pr.DetectMainParts = true; pr.AllowUsingPickFirstSelection = false;
                pr.ShowWarningForTooManyObjects = false; pr.ShowWarningForPreventDuplication = false; pr.SetAsCurrent();
            }
            {
                using (var da = new DocumentAccess(null, false))
                {
                    Autodesk.AdvanceSteel.Services.EqualParts.RunEqualPartsDetection(out var pp, out var sp, out var mp);
                    da.Commit(); foreach (var r in new[] { pp, sp, mp }) r?.Dispose();
                }
                log.AppendLine("numeração do AS conferida (iguais com a mesma marca)");
            }
            }
            else log.AppendLine("numeração preservada (fluxo AS RM 1.1)");
            Salva();
            // 2. NC das chapas (DSTV-DXF): o contorno planificado e as linhas de dobra das folhas vêm daqui
            foreach (var velho in System.IO.Directory.Exists(nc) ? System.IO.Directory.GetFiles(nc, "*.nc.dxf") : new string[0]) try { System.IO.File.Delete(velho); } catch { }
            Autodesk.AdvanceSteel.Services.KernelServices.RunNCProcessByStyle("", 2, DocumentManager.GetCurrentDocument().CurrentDatabase);
            int nNc = System.IO.Directory.Exists(nc) ? System.IO.Directory.GetFiles(nc, "*.nc.dxf").Length : 0;
            log.AppendLine("NC: " + nNc + " arquivo(s) em " + nc);
            if (nNc == 0) throw new InvalidOperationException("O AS não gerou o NC das chapas (numeração em dia: " + (Autodesk.AdvanceSteel.Services.KernelServices.IsNumberingUpToDate() != 0 ? "sim" : "não") + ", DBMOD " + Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("DBMOD") + "). Nada foi desenhado.");
            // 3. dados das peças
            string dados = System.IO.Path.Combine(saida, "chapas");
            log.AppendLine(Gerador.ExportaDetalhe(dados));
            // 4. obra (dados de emissão do R.M.V1, quando houver)
            var obra = new Dictionary<string, string> { ["projeto"] = System.IO.Path.GetFileNameWithoutExtension(dwg).ToUpperInvariant(), ["modelo"] = System.IO.Path.GetFileNameWithoutExtension(dwg),
                ["data"] = DateTime.Now.ToString("dd/MM/yyyy"), ["codigo"] = System.IO.Path.GetFileNameWithoutExtension(dwg).ToUpperInvariant(), ["des"] = "AS RM 1.1", ["proj"] = "BIM Engineering Suite", ["cliente"] = "BIM Engineering Suite", ["local"] = "-", ["pintura"] = "CONF. ESPECIFICAÇÃO", ["area"] = "CALDEIRARIA" };
            try
            {
                var rt = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("RMV1.Runtime")).LastOrDefault(t => t != null);
                var issue = rt?.GetMethod("Issue")?.Invoke(null, null);
                string P(string n) => issue?.GetType().GetProperty(n)?.GetValue(issue)?.ToString();
                if (!string.IsNullOrWhiteSpace(P("ProjectName"))) obra["projeto"] = P("ProjectName");
                if (!string.IsNullOrWhiteSpace(P("ProjectCode"))) obra["codigo"] = P("ProjectCode");
                if (!string.IsNullOrWhiteSpace(P("Revision"))) obra["rev"] = P("Revision");      // mesma revisão das outras pranchas
                // 30/10/2026: carimbo da FP igual ao das outras pranchas (DES., PROJ., CLIENTE, LOCAL, T.E. e data da linha de revisão); vazio = fica o padrão acima
                foreach (var (prop, chave) in new[] { ("Detailer", "des"), ("Designer", "proj"), ("Client", "cliente"), ("Location", "local"), ("IssueType", "te") })
                    if (!string.IsNullOrWhiteSpace(P(prop))) obra[chave] = P(prop).Trim();
                obra["data_curta"] = DateTime.Now.ToString("dd/MM/yy");
            }
            catch { }
            string arqObra = System.IO.Path.Combine(saida, "obra.json");
            System.IO.File.WriteAllText(arqObra, JsonSerializer.Serialize(obra));
            string plano = Gerador.ArquivoPlanoModelo();
            if (!System.IO.File.Exists(plano))
            {
                System.IO.File.WriteAllText(plano, "{\"chapas\":[]}");
                // 30/10/2026: sem o plano do Revit ao lado do DWG o gerador não corrige o contorno dos furos (oblongos do costado, furos de tubo) e
                // o NC fica como o AS cortou (oblongo com 6 vértices retos); antes isso passava em silêncio
                log.AppendLine("AVISO: não há plano do Revit (" + System.IO.Path.GetFileName(plano) + ") ao lado do DWG; o contorno exato dos furos não foi aplicado. Use \"Chapas do Revit\" antes de gerar.");
            }
            // 5. gerador das folhas
            // 28/10/2026 (ensaio, item 12): stdout e stderr lidos juntos e com tempo limite (Processo.RodaPython); antes podia travar o AS
            log.Append(Processo.RodaPython(python, gerador, Processo.MinutosGerador * 60000, dados + ".detalhe.json", nc, plano, saida, prototipo, arqObra));
            // 6. desenhador do R.M.V1
            var des = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("RMV1.Base.Desenho.Desenhista")).LastOrDefault(t => t != null)
                ?? throw new InvalidOperationException("Desenhador do AS RM 1.1 não carregado.");
            string Chama(string metodo, params object[] a)
            {
                try { return des.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).First(m => m.Name == metodo && m.GetParameters().Length == a.Length).Invoke(null, a)?.ToString(); }
                catch (System.Reflection.TargetInvocationException ex) { throw ex.InnerException ?? ex; }
            }
            string b = System.IO.Path.Combine(saida, "_planificacao");
            Chama("DesenharOps", b + "_ops.json", "PAG-PLANIF");
            Chama("DesenharTabelas", b + "_tabelas.json", "PAG-PLANIF-TAB");
            Chama("GravarNotas", b + "_notas.json");
            log.AppendLine(Chama("Publicar", b + "_pdf.json"));
            // 7. QA
            string pdf = System.IO.Path.Combine(saida, "Planificacao_chapas.pdf");
            if (System.IO.File.Exists(qa) && System.IO.File.Exists(pdf))
            {
                string r = Processo.RodaPython(python, qa, Processo.MinutosQa * 60000, pdf, "--saida", System.IO.Path.Combine(saida, "qa"));
                log.AppendLine(r.Split('\n').FirstOrDefault(x => x.Contains("NOTA GERAL")) ?? r);
            }
            // 8. trava dos furos de tubo (gerador): furo menor que o Ø pedido REPROVA o detalhamento (o R.M.V1 bloqueia a entrega);
            //    desde 28/10/2026 também "ref"/"raio" faltando no plano e "ref" desconhecido (gerar_folhas_planificacao.py, faltas_do_plano)
            string arqErros = b + "_erros.json";
            if (System.IO.File.Exists(arqErros))
                try
                {
                    using var je = JsonDocument.Parse(System.IO.File.ReadAllText(arqErros));
                    var msgs = je.RootElement.GetProperty("erros").EnumerateArray().Select(x => x.TryGetProperty("msg", out var m) ? m.GetString() : x.GetRawText()).ToList();
                    if (msgs.Count > 0) log.AppendLine("QA REPROVADO - trava dos furos de tubo / chaves do plano (" + msgs.Count + "):").AppendLine(string.Join(Environment.NewLine, msgs.Select(m => "  REPROVADO: " + m)));
                }
                catch (Exception ex) { log.AppendLine("QA REPROVADO - " + System.IO.Path.GetFileName(arqErros) + " ilegível: " + ex.Message); }
            return log.ToString();
        }
    }
}
