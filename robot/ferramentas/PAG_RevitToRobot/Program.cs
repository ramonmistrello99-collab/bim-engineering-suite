// PAG_RevitToRobot - envia o analítico exportado do Revit (analitico_revit.txt) para o Robot via RobotOM.
// Uso: PAG_RevitToRobot.exe <analitico_revit.txt> <saida.rtd> [--calcular]
// Segurança: se o Robot já tiver um projeto com nós, NÃO mexe em nada e sai (código 2).
// Unidades RobotOM: SI (m, N, Pa). O arquivo de entrada está em mm e graus.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RobotOM;

class Program
{
    static readonly CultureInfo IC = CultureInfo.InvariantCulture;
    static double D(string s) { return double.Parse(s, IC); }

    // perfis da base do Robot tentados antes de cair no perfil por dimensões
    static readonly Dictionary<string, string[]> CandidatosBase = new Dictionary<string, string[]>
    {
        { "W150X18", new[] { "W 150x18", "W150x18", "W 150x18.0", "W 6x12", "W6x12" } },
        { "U 6\" x 1ª alma", new[] { "C 6x8.2", "C6x8.2", "C 6x8,2", "U 152x8.2" } },
        { "U 3\" x 1ª alma", new[] { "C 3x4.1", "C3x4.1", "C 3x4,1", "U 76x4.1" } },
    };
    // material Revit -> (nome Robot, fy Pa)
    static readonly Dictionary<string, double> Fy = new Dictionary<string, double> { { "ASTM A36", 250e6 }, { "ASTM A572", 345e6 } };

    static int Main(string[] args)
    {
        if (args.Length < 2) { Console.WriteLine("uso: PAG_RevitToRobot <analitico_revit.txt> <saida.rtd> [--calcular]"); return 1; }
        bool calcular = args.Contains("--calcular");
        var linhas = File.ReadAllLines(args[0], Encoding.UTF8).Where(l => l.Trim().Length > 0).Select(l => l.Split(';')).ToList();
        var barras = linhas.Where(c => c[0] == "B").ToList();
        var secoes = linhas.Where(c => c[0] == "S").ToDictionary(c => c[1]);
        var apoios = linhas.Where(c => c[0] == "A").ToList();

        var rob = new RobotApplication();
        string aberto = rob.Project.IsActive != 0 ? rob.Project.FileName : null;
        bool mesmoArquivo = !string.IsNullOrEmpty(aberto) && (string.Equals(Path.GetFullPath(aberto), Path.GetFullPath(args[1]), StringComparison.OrdinalIgnoreCase)
            // arquivos de teste deste exportador (TESTE_*.rtd na mesma pasta da saída) também podem ser fechados
            || (Path.GetFileName(aberto).StartsWith("TESTE_", StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetDirectoryName(Path.GetFullPath(aberto)), Path.GetDirectoryName(Path.GetFullPath(args[1])), StringComparison.OrdinalIgnoreCase)));
        if (mesmoArquivo) { rob.Interactive = 0; rob.Project.Close(); Console.WriteLine("fechado o projeto anterior gerado por este exportador: " + args[1]); }
        else if (rob.Project.IsActive != 0 && rob.Project.Structure.Nodes.GetAll().Count > 0)
        {
            Console.WriteLine("ABORTADO: o Robot já tem um projeto aberto com " + rob.Project.Structure.Nodes.GetAll().Count +
                " nós (" + rob.Project.FileName + "). Salve/feche esse projeto e rode de novo. Nada foi alterado.");
            return 2;
        }
        rob.Interactive = 0;
        rob.Project.New(IRobotProjectType.I_PT_FRAME_3D);
        var str = rob.Project.Structure;
        var lab = str.Labels;

        // materiais
        foreach (var m in barras.Select(c => c[5]).Distinct())
        {
            string nome = "PAG " + m.Replace("ASTM ", "");
            var l = lab.Create(IRobotLabelType.I_LT_MATERIAL, nome);
            var md = (IRobotMaterialData)l.Data;
            md.Type = IRobotMaterialType.I_MT_STEEL;
            md.E = 200e9; md.NU = 0.3; md.Kirchoff = 77e9; md.RO = 77010; md.LX = 1.2e-5;
            md.RE = Fy.ContainsKey(m) ? Fy[m] : 250e6;
            lab.Store(l);
            Console.WriteLine("material " + nome + " fy=" + md.RE / 1e6 + " MPa");
        }

        // seções: uma etiqueta por (perfil, material)
        var nomeSecao = new Dictionary<string, string>();
        foreach (var par in barras.Select(c => c[4] + "|" + c[5]).Distinct())
        {
            var p = par.Split('|'); var s = secoes[p[0]];
            string tipo = s[3], mat = "PAG " + p[1].Replace("ASTM ", "");
            string nome = tipo.Replace("ª", "a").Replace("\"", "in") + " " + mat.Replace("PAG ", "");
            var l = lab.Create(IRobotLabelType.I_LT_BAR_SECTION, nome);
            var sd = (IRobotBarSectionData)l.Data;
            string origem = null;
            string[] cands;
            if (CandidatosBase.TryGetValue(tipo, out cands))
                foreach (var cand in cands)
                {
                    try { if (sd.LoadFromDBase(cand) != 0 && sd.GetValue(IRobotBarSectionDataValue.I_BSDV_AX) > 0) { origem = "base Robot '" + cand + "'"; break; } }
                    catch { }
                }
            if (origem == null)
            {
                double h = D(s[5]) / 1000, b = D(s[6]) / 1000, tw = D(s[7]) / 1000, tf = D(s[8]) / 1000;
                if (s[4] == "GeneralU")
                {
                    sd.Type = IRobotBarSectionType.I_BST_NS_C; sd.ShapeType = IRobotBarSectionShapeType.I_BSST_USER_C_SHAPE;
                    var ns = sd.CreateNonstd(0);
                    ns.SetValue(IRobotBarSectionNonstdDataValue.I_BSNDV_C_H, h); ns.SetValue(IRobotBarSectionNonstdDataValue.I_BSNDV_C_B, b);
                    ns.SetValue(IRobotBarSectionNonstdDataValue.I_BSNDV_C_TW, tw); ns.SetValue(IRobotBarSectionNonstdDataValue.I_BSNDV_C_TF, tf);
                }
                else
                {
                    sd.Type = IRobotBarSectionType.I_BST_NS_I; sd.ShapeType = IRobotBarSectionShapeType.I_BSST_USER_I_BISYM;
                    var ns = sd.CreateNonstd(0);
                    ns.SetValue(IRobotBarSectionNonstdDataValue.I_BSNDV_I_H, h); ns.SetValue(IRobotBarSectionNonstdDataValue.I_BSNDV_I_B, b);
                    ns.SetValue(IRobotBarSectionNonstdDataValue.I_BSNDV_I_TW, tw); ns.SetValue(IRobotBarSectionNonstdDataValue.I_BSNDV_I_TF, tf);
                }
                sd.CalcNonstdGeometry();
                origem = string.Format(IC, "por dimensões h={0} b={1} tw={2} tf={3} mm", s[5], s[6], s[7], s[8]);
            }
            sd.MaterialName = mat;
            lab.Store(l);
            nomeSecao[par] = nome;
            Console.WriteLine(string.Format(IC, "seção '{0}': {1} | A={2:0.00} cm2", nome, origem, sd.GetValue(IRobotBarSectionDataValue.I_BSDV_AX) * 1e4));
        }

        // liberações (Revit Pinned = My, Mz livres; torção e forças presas)
        // ATENÇÃO RobotOM: I_BERV_NONE = sem liberação (preso); I_BERV_FIXED = LIBERADO (conferido nas etiquetas padrão do Robot)
        var preso = IRobotBarEndReleaseValue.I_BERV_NONE; var livre = IRobotBarEndReleaseValue.I_BERV_FIXED;
        Func<string, bool, bool, string> CriaLib = (nome, ini, fim) =>
        {
            var l = lab.Create(IRobotLabelType.I_LT_BAR_RELEASE, nome);
            var rd = (IRobotBarReleaseData)l.Data;
            foreach (var e in new[] { new { N = rd.StartNode, Rot = ini }, new { N = rd.EndNode, Rot = fim } })
            {
                e.N.UX = preso; e.N.UY = preso; e.N.UZ = preso; e.N.RX = preso;
                e.N.RY = e.Rot ? livre : preso;
                e.N.RZ = e.Rot ? livre : preso;
            }
            lab.Store(l);
            return nome;
        };
        string libIni = CriaLib("PAG Rotula-Engaste", true, false), libFim = CriaLib("PAG Engaste-Rotula", false, true), libAmb = CriaLib("PAG Rotula-Rotula", true, true);

        // nós (fundidos por coordenada arredondada a 1 mm) e barras
        var nos = new Dictionary<string, int>();
        Func<double, double, double, int> No = (x, y, z) =>
        {
            string k = Math.Round(x) + "," + Math.Round(y) + "," + Math.Round(z);
            int n;
            if (!nos.TryGetValue(k, out n)) { n = nos.Count + 1; nos[k] = n; str.Nodes.Create(n, x / 1000, y / 1000, z / 1000); }
            return n;
        };
        int nb = 0;
        var mapa = new StringBuilder("barraRobot;idAnaliticoRevit;idFisicoRevit;secao;liberacao\r\n");
        // --arcos: membros analíticos exportados em várias cordas (arcos do Revit) viram UM objeto arco no Robot
        bool arcos = args.Contains("--arcos");
        var idsArco = new HashSet<string>(barras.GroupBy(c => c[1]).Where(g => g.Count() > 1).Select(g => g.Key));
        foreach (var c in barras)
        {
            if (arcos && idsArco.Contains(c[1])) continue;
            int n1 = No(D(c[9]), D(c[10]), D(c[11])), n2 = No(D(c[12]), D(c[13]), D(c[14]));
            nb++;
            str.Bars.Create(nb, n1, n2);
            var bar = (IRobotBar)str.Bars.Get(nb);
            bar.SetLabel(IRobotLabelType.I_LT_BAR_SECTION, nomeSecao[c[4] + "|" + c[5]]);
            bar.Gamma = D(c[6]);
            bool ri = c[7] == "Pinned", rf = c[8] == "Pinned";
            string lib = ri && rf ? libAmb : ri ? libIni : rf ? libFim : null;
            if (lib != null) bar.SetLabel(IRobotLabelType.I_LT_BAR_RELEASE, lib);
            mapa.AppendLine(nb + ";" + c[1] + ";" + c[2] + ";" + nomeSecao[c[4] + "|" + c[5]] + ";" + (lib ?? "-"));
        }
        if (arcos)
            foreach (var g in barras.Where(c => idsArco.Contains(c[1])).GroupBy(c => c[1]))
            {
                var cs0 = g.ToList();
                var ini = cs0[0]; var meio = cs0[cs0.Count / 2 - 1]; var fim = cs0[cs0.Count - 1];
                // garante nós nas pontas (as radiais/diagonais já criaram; o arco do Robot liga por coincidência)
                No(D(ini[9]), D(ini[10]), D(ini[11])); No(D(fim[12]), D(fim[13]), D(fim[14]));
                var pa = (RobotPointsArray)rob.CmpntFactory.Create(IRobotComponentType.I_CT_POINTS_ARRAY);
                pa.SetSize(3);
                pa.Set(1, D(ini[9]) / 1000, D(ini[10]) / 1000, D(ini[11]) / 1000);
                pa.Set(2, D(meio[12]) / 1000, D(meio[13]) / 1000, D(meio[14]) / 1000);
                pa.Set(3, D(fim[12]) / 1000, D(fim[13]) / 1000, D(fim[14]) / 1000);
                int on = str.Objects.FreeNumber;
                str.Objects.CreateArc(on, pa, IRobotGeoArcDefinitionMethod.I_GADM_BEGIN_MIDDLE_END);
                str.Objects.SetStructuralType(on.ToString(), IRobotObjectStructuralType.I_OST_BEAM);
                var obj = (IRobotObjObject)str.Objects.Get(on);
                obj.SetLabel(IRobotLabelType.I_LT_BAR_SECTION, nomeSecao[ini[4] + "|" + ini[5]]);
                obj.Update();
                mapa.AppendLine(on + " (arco);" + ini[1] + ";" + ini[2] + ";" + nomeSecao[ini[4] + "|" + ini[5]] + ";-");
                Console.WriteLine("arco " + on + " criado (membro Revit " + ini[1] + ")");
            }

        // --membros: um membro de dimensionamento por peça física do Revit (superbarra) + tipo de membro
        // de viga contida lateralmente nos nós internos (onde chega outra barra). Norma: ABNT NBR 8800:2008.
        if (args.Contains("--membros"))
        {
            rob.Project.Preferences.SetActiveCode(IRobotCodeType.I_CT_STEEL_STRUCTURES, "ABNT NBR 8800:2008");
            Console.WriteLine("norma de aço: " + rob.Project.Preferences.GetActiveCode(IRobotCodeType.I_CT_STEEL_STRUCTURES));
            var lm = lab.Create(IRobotLabelType.I_LT_MEMBER_TYPE, "PAG Viga contida nos nos");
            var mdef = (IRDimMembDef)lm.Data;
            foreach (var t in new[] { IRDimMembDefIntPsDataType.I_DMDIPDT_LBUCKLING_U, IRDimMembDefIntPsDataType.I_DMDIPDT_LBUCKLING_L, IRDimMembDefIntPsDataType.I_DMDIPDT_BUCKLING_Z })
                mdef.SetIntPtAddOption(t, IRDimMembDefIntPsOptionType.I_DMDIPOT_IN_NODES, 1);
            lab.Store(lm);
            // barras por peça física (coluna c[2] = id físico Revit), na ordem do mapa
            var porFisico = new Dictionary<string, List<int>>();
            var papel = new Dictionary<string, string>();
            int nbx = 0;
            foreach (var c in barras)
            {
                if (arcos && idsArco.Contains(c[1])) continue;
                nbx++;
                if (!porFisico.ContainsKey(c[2])) { porFisico[c[2]] = new List<int>(); papel[c[2]] = c[3]; }
                porFisico[c[2]].Add(nbx);
            }
            foreach (var kv in porFisico)
            {
                int alvo = kv.Value[0]; string tipo = "barra única";
                if (kv.Value.Count > 1)
                {
                    try
                    {
                        alvo = str.Bars.FreeNumber;
                        str.Bars.CreateSuperBar(alvo, string.Join(" ", kv.Value));
                        tipo = "superbarra de " + kv.Value.Count;
                    }
                    catch (Exception ex) { tipo = "SUPERBARRA FALHOU (" + ex.Message + ")"; alvo = -1; }
                }
                if (alvo > 0 && papel[kv.Key] == "Beam")
                    try { ((IRobotBar)str.Bars.Get(alvo)).SetLabel(IRobotLabelType.I_LT_MEMBER_TYPE, "PAG Viga contida nos nos"); }
                    catch (Exception ex) { tipo += " | tipo de membro falhou: " + ex.Message; }
                double comp = alvo > 0 ? ((IRobotBar)str.Bars.Get(alvo)).Length : 0;
                Console.WriteLine(string.Format(IC, "peça Revit {0} ({1}): {2} -> membro {3}, L = {4:0} mm", kv.Key, papel[kv.Key], tipo, alvo, comp * 1000));
            }
        }

        // apoios
        var ls = lab.Create(IRobotLabelType.I_LT_NODE_SUPPORT, "PAG Engaste");
        var sup = (IRobotNodeSupportData)ls.Data;
        sup.UX = 1; sup.UY = 1; sup.UZ = 1; sup.RX = 1; sup.RY = 1; sup.RZ = 1;
        lab.Store(ls);
        int na = 0;
        foreach (var a in apoios)
        {
            int n = No(D(a[1]), D(a[2]), D(a[3]));
            ((IRobotNode)str.Nodes.Get(n)).SetLabel(IRobotLabelType.I_LT_NODE_SUPPORT, "PAG Engaste");
            na++;
        }

        // caso de peso próprio
        var cs = str.Cases.CreateSimple(1, "PP", IRobotCaseNature.I_CN_PERMANENT, IRobotCaseAnalizeType.I_CAT_STATIC_LINEAR);
        var rec = (IRobotLoadRecord)cs.Records.Get(cs.Records.New(IRobotLoadRecordType.I_LRT_DEAD));
        rec.SetValue((short)IRobotDeadRecordValues.I_DRV_Z, -1);
        rec.SetValue((short)IRobotDeadRecordValues.I_DRV_ENTIRE_STRUCTURE, 1);

        Console.WriteLine("nós: " + nos.Count + " | barras: " + nb + " | apoios: " + na + " | caso 1 PP");
        File.WriteAllText(Path.ChangeExtension(args[1], ".mapa.csv"), mapa.ToString(), Encoding.UTF8);

        if (calcular)
        {
            int r = rob.Project.CalcEngine.Calculate();
            Console.WriteLine("cálculo PP: retorno " + r);
            var res = str.Results;
            double somaFz = 0; foreach (var n in nos.Values) { try { somaFz += res.Nodes.Reactions.Value(n, 1).FZ; } catch { } }
            double maxUz = 0; int nMax = 0;
            foreach (var n in nos.Values) { var d = res.Nodes.Displacements.Value(n, 1); if (Math.Abs(d.UZ) > Math.Abs(maxUz)) { maxUz = d.UZ; nMax = n; } }
            Console.WriteLine(string.Format(IC, "PP: soma das reações FZ = {0:0.00} kN | flecha máx UZ = {1:0.000} mm no nó {2}", somaFz / 1000, maxUz * 1000, nMax));
            // nós do modelo de cálculo (inclui os gerados na divisão dos arcos)
            var todos = str.Nodes.GetAll(); double maxUzT = 0; int nT = 0;
            for (int i = 1; i <= todos.Count; i++)
            {
                int n = ((IRobotNode)todos.Get(i)).Number;
                try { var d = res.Nodes.Displacements.Value(n, 1); if (Math.Abs(d.UZ) > Math.Abs(maxUzT)) { maxUzT = d.UZ; nT = n; } } catch { }
            }
            Console.WriteLine(string.Format(IC, "modelo de cálculo: {0} nós | {1} barras | flecha máx UZ (todos os nós) = {2:0.000} mm no nó {3}",
                todos.Count, str.Bars.GetAll().Count, maxUzT * 1000, nT));
        }

        rob.Project.SaveAs(args[1]);
        rob.Interactive = 1; rob.Visible = 1; rob.UserControl = true;
        Console.WriteLine("salvo: " + args[1]);
        return 0;
    }
}
