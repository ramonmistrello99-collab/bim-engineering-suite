// PAG_MarinheiroPecas.cs - peças BIM Engineering Suite (padrão PRJ0001) que o joint nativo CageLadder não faz:
//   gaiola circular (aros R 400 com os montantes sobre o círculo + verticais a no máximo 40°, vão <= 300 - NR-12 13.1 a)
//   alçapão de entrada logo abaixo do 1º aro (aro + barra de apoio + barras a 160 + diagonal; eixo vertical em 2 gonzos no montante, escora, cadeado).
// Referencial local da escada: origem = face da estrutura no eixo da escada no piso; Y = da parede para quem sobe; Z = cima.
// Peças etiquetadas no atributo de usuário 10 (índice 9) "PAGEM:<id>" -> rodar de novo apaga e refaz.
// 28/10/2026 (fase 3): as estações (aros, verticais, fixações) e as constantes do montante/barra/pescoço vêm de Plugins/Comum
// (PAGold.Comum.FormaMarinheiro/GaiolaMarinheiro), as mesmas do Revit; aqui ficam só as peças do AS.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PAGold.Comum;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.Modelling;
using AsPt = Autodesk.AdvanceSteel.Geometry.Point3d;
using AsVec = Autodesk.AdvanceSteel.Geometry.Vector3d;
using AsPoly = Autodesk.AdvanceSteel.Geometry.Polyline3d;
using Loc = Autodesk.AdvanceSteel.ConstructionTypes.AtomicElement.eAssemblyLocation;

namespace PAGold.Marinheiro
{
    public sealed class Pecas
    {
        public const int ATRIB = 9;
        public const string MAT = "ASTMA36";
        public const double T_BC = FormaMarinheiro.TBC, H_BC = FormaMarinheiro.HBC;   // barra chata 1.1/2" x 3/16" (02) - valores no Comum
        public const double T_BC01 = 6.35;                    // barra chata 1.1/2" x 1/4" (01) - alçapão
        public const double R_MONT = FormaMarinheiro.RT;      // tubo 1.1/4" SCH40 (raio 21,082, no Comum)
        public const double GAP_ALC = 10;                     // folga do alçapão para dentro do aro
        public const double T_ORE = 6.35;                     // orelhas da articulação do alçapão (1/4")
        // barras chatas: seções de FÁBRICA (AISC Flat) - as "BC ..." inseridas por SQL saem como triângulo de 20 mm (testado 22/10/2026);
        // o nome na lista (BARRA CHATA) vem do StandardName trocado pelo Perfis_Brasil\Aplicar_Nomes_Escada.ps1 (como o Plano B do guarda-corpo): a lista de material sai "BARRA CHATA 1.1/2 x 3/16" (AISC Flat saía "FOLHA 3/16X1 1/2")
        // 31/10/2026: SEC_GONZO (tubo 1.1/2") saiu com os gonzos - a articulação do alçapão agora é de orelhas com parafuso-eixo (Alcapao)
        public const string SEC_02 = "AISC Flat#@§@#Flat 3/16X1 1/2", SEC_01 = "AISC Flat#@§@#Flat 1/4X1 1/2";

        readonly Escada e; readonly string tag; readonly StringBuilder log = new StringBuilder();
        readonly V3 O, X, Y, Z;
        int nPecas, nSoldas;
        // 28/10/2026 (ensaio, item 18): peças criadas e soldas de oficina, para definir a peça principal de cada conjunto (PrincipalMontagem)
        readonly List<AtomicElement> criadas = new List<AtomicElement>();
        readonly List<(FilerObject A, FilerObject B)> ligadas = new List<(FilerObject, FilerObject)>();

        Pecas(Escada esc)
        {
            e = esc; tag = Gerador.PREFIXO + esc.id;
            O = new V3(esc.@base[0], esc.@base[1], esc.@base[2]);
            Y = new V3(esc.dir[0], esc.dir[1], 0).Unit(); Z = new V3(0, 0, 1); X = Y.Cross(Z);
        }

        AsPt P(double x, double y, double z) { var v = O + X * x + Y * y + Z * z; return new AsPt(v.X, v.Y, v.Z); }
        AsVec Vd(V3 v) => new AsVec(v.X, v.Y, v.Z);
        V3 Dir(double x, double y) => X * x + Y * y;

        // geometria da gaiola (local) - as contas do Comum, as mesmas do Revit
        double XM => FormaMarinheiro.EixoMontante(e.larg);                          // eixo do montante
        double RC => FormaMarinheiro.RaioAro(e.gaiola_d);                           // linha média do aro
        double YC => FormaMarinheiro.CentroGaiola(e.afast, XM, RC);                 // centro do círculo (montantes sobre a linha média)

        public static string Gera(Escada esc, FilerObject[] montantes)
        {
            var p = new Pecas(esc);
            int ap = Apaga(p.tag);
            if (ap > 0) p.log.AppendLine("  apagadas " + ap + " peças anteriores");
            var acima = p.Topo(montantes);                                  // montantes acima da chegada (pescoço curvo / reto)
            if (Regras.TemGaiola(esc)) p.Gaiola(montantes, acima);
            if (esc.alcapao) p.Alcapao(montantes);
            if (esc.plataforma != null) p.Plataforma();
            p.Fixacoes(montantes);                                          // suporte de 2 chapas (substitui a ligação nativa e o suporte na alma)
            p.Principais(montantes);
            p.log.AppendLine("  peças próprias: " + p.nPecas + ", soldas " + p.nSoldas);
            return p.log.ToString();
        }

        /// <summary>Apaga tudo que tem a etiqueta (soldas antes das peças).</summary>
        public static int Apaga(string tag)
        {
            DatabaseManager.GetModelObjectIds(out var ids);
            var lista = new List<FilerObject>();
            foreach (var id in ids)
                if (DatabaseManager.Open(id) is AtomicElement ae) { string v = null; try { v = ae.GetUserAttribute(ATRIB); } catch { } if (v == tag) lista.Add(ae); }
            foreach (var o in lista.OfType<WeldPattern>().Cast<FilerObject>().Concat(lista.Where(x => !(x is WeldPattern))).ToList()) { try { o.DelFromDb(); } catch { } }
            return lista.Count;
        }

        /// <summary>28/10/2026 (ensaio, item 18): sem peça principal, as 258 peças das escadas travavam o "2 Gerar pranchas" e o "Completar
        /// ITEM" ("sem principal de montagem"). Como no guarda-corpo (tubo = principal): uma principal por conjunto soldado na oficina,
        /// o montante do joint quando ele está no conjunto (os dois montantes contam como um conjunto: os degraus os ligam).</summary>
        void Principais(FilerObject[] montantes)
        {
            var mont = (montantes ?? new FilerObject[0]).OfType<AtomicElement>().ToList();
            var todas = criadas.Concat(mont).GroupBy(x => x.Handle).Select(g => g.First()).ToList();
            var soldas = ligadas.Select(l => (l.A.Handle, l.B.Handle)).ToList();
            if (mont.Count == 2) soldas.Add((mont[0].Handle, mont[1].Handle));
            var ja = new HashSet<string>(todas.Where(x => { try { return x.IsMainPart; } catch { return false; } }).Select(x => x.Handle), StringComparer.OrdinalIgnoreCase);
            var porHandle = todas.ToDictionary(x => x.Handle, StringComparer.OrdinalIgnoreCase);
            var escolhidas = PrincipalMontagem.Escolher(todas.Select(x => x.Handle), soldas, mont.Select(x => x.Handle).ToList(), h => porHandle[h] is Beam ? 2 : 1, ja);
            int ok = 0;
            foreach (string h in escolhidas)
            {
                try { porHandle[h].IsMainPart = true; ok++; }
                catch (Exception ex) { log.AppendLine("  AVISO peça principal (" + h + "): " + ex.Message + " - defina no AS (Conjunto > Peça principal)"); }
            }
            log.AppendLine("  peça principal de montagem: " + ok + " conjunto(s) soldado(s)" + (mont.Count > 0 ? " (montante da escada)" : ""));
        }

        void Props(AtomicElement a, string nota, string role)
        {
            criadas.Add(a);
            a.Material = MAT; a.Note = nota;
            try { a.SetUserAttribute(ATRIB, tag); } catch { }
            if (a is ConstructionElement ce) try { ce.Role = role; } catch (Exception ex) { log.AppendLine("  AVISO função " + role + ": " + ex.Message); }
            nPecas++;
        }

        void Solda(AsPt pt, FilerObject a, FilerObject b, Loc loc = Loc.kInShop)
        {
            if (a == null || b == null) return;
            var w = new WeldPoint(pt, new AsVec(1, 0, 0), new AsVec(0, 1, 0));
            w.WriteToDb(); w.AssemblyLocation = loc;
            try { w.SetWeldType(WeldPattern.eSeamPosition.kUpper, WeldPattern.eWeldType.kTWeld); w.SetSeamThickness(WeldPattern.eSeamPosition.kUpper, 3); } catch { }
            w.Connect(new[] { a, b }, loc);
            try { w.SetUserAttribute(ATRIB, tag); } catch { }
            if (loc == Loc.kInShop) ligadas.Add((a, b));
            nSoldas++;
        }

        /// <summary>Extensão da seção (contorno no início da barra) ao longo de d.</summary>
        static double Ext(Beam b, V3 d)
        {
            b.GetProfType().GetOuterAugPolygon(true, 0.2, false, out AsPoly pl);
            pl.TransformBy(b.GetMatProfToWCS());
            var v = pl.Vertices.Select(q => q.x * d.X + q.y * d.Y + q.z * d.Z).ToList();
            return v.Max() - v.Min();
        }

        /// <summary>Arco horizontal (centro local cx,cy; raio r; de a0 a a1 em graus, anti-horário) como poliviga de barra chata em pé.</summary>
        PolyBeam Arco(string sec, double cx, double cy, double z, double r, double a0, double a1, double alt, string nota, string role)
        {
            double s = (a1 - a0) * Math.PI / 180;
            var p0 = P(cx + r * Math.Cos(a0 * Math.PI / 180), cy + r * Math.Sin(a0 * Math.PI / 180), z);
            var p1 = P(cx + r * Math.Cos(a1 * Math.PI / 180), cy + r * Math.Sin(a1 * Math.PI / 180), z);
            var pl = AsPoly.CreateFromVerticesAndBulges(new[] { p0, p1 }, new[] { Math.Tan(s / 4), 0.0 }, Vd(Z), false, 0.01);
            foreach (var zv in new[] { Z, Z * -1 })
            {
                var pb = new PolyBeam(sec, pl, Vd(zv));
                pb.WriteToDb();
                if (Math.Abs(Ext(pb, Z) - alt) < 0.5) { Props(pb, nota, role); return pb; }
                pb.DelFromDb();
            }
            // última tentativa: referência de orientação pelo raio no início
            var pb2 = new PolyBeam(sec, pl, Vd(Z), Vd(Dir(Math.Cos(a0 * Math.PI / 180), Math.Sin(a0 * Math.PI / 180))));
            pb2.WriteToDb(); Props(pb2, nota, role);
            if (Math.Abs(Ext(pb2, Z) - alt) > 0.5) log.AppendLine("  AVISO: " + nota + " - barra do aro não ficou em pé (conferir)");
            return pb2;
        }

        /// <summary>Barra chata reta de a até b com a altura 'alt' ao longo de 'cima' (perpendicular ao eixo).</summary>
        StraightBeam Barra(string sec, AsPt a, AsPt b, V3 cima, double alt, string nota, string role)
        {
            var ax = new V3(b.x - a.x, b.y - a.y, b.z - a.z).Unit();
            var outra = ax.Cross(cima);
            foreach (var zv in new[] { cima, outra })
            {
                var bm = new StraightBeam(sec, a, b, Vd(zv));
                bm.WriteToDb();
                if (Math.Abs(Ext(bm, cima) - alt) < 0.5) { Props(bm, nota, role); return bm; }
                bm.DelFromDb();
            }
            throw new Exception("não consegui orientar " + nota);
        }

        // ---------------- topo: pescoço curvo soldado no piso (usuário 22/10/2026; ref. PRJ0001 / LineShip 04.004) ----------------
        public const double T_SAP = 6.35, L_SAP = 120;                    // sapata do pescoço: chapa 1/4" 120 x 120 soldada no piso
        /// <summary>Montantes acima da chegada (o joint nativo termina no último degrau): o do lado da saída sobe ext, curva para a
        /// plataforma e desce até a sapata no piso; "frente" = os 2 curvam para a frente; o outro lado sobe reto. Retorna [esq, dir].</summary>
        FilerObject[] Topo(FilerObject[] mont)
        {
            var r = new FilerObject[2];
            double zt = e.h + e.ext, R = e.pesc_raio;
            for (int i = 0; i < 2; i++)
            {
                double sx = i == 0 ? -1 : 1, x = sx * XM;
                bool frente = e.saida == "frente", lado = (e.saida == "dir" && sx > 0) || (e.saida == "esq" && sx < 0);
                Beam b;
                if (frente || lado)
                {
                    var pts = frente
                        ? new[] { (x, e.afast, e.h), (x, e.afast, zt), (x, -e.pesc, zt), (x, -e.pesc, e.h + T_SAP) }
                        : new[] { (x, e.afast, e.h), (x, e.afast, zt), (sx * (XM + e.pesc_lat), e.afast, zt), (sx * (XM + e.pesc_lat), e.afast, e.h + T_SAP) };
                    b = Curvo(pts, new[] { 0.0, R, R, 0.0 }, "MONTANTE - PESCOÇO (SAÍDA)");
                    var fim = pts[3];
                    var sap = ChapaH(fim.Item1, fim.Item2, 0, -L_SAP / 2, L_SAP / 2, L_SAP, e.h, true, "SAPATA DO PESCOÇO - SOLDAR NO PISO");
                    Solda(P(fim.Item1, fim.Item2, e.h + T_SAP), b, sap);
                }
                else
                {
                    b = new StraightBeam(SEC_TUBO, P(x, e.afast, e.h), P(x, e.afast, zt), Vd(X)); b.WriteToDb();
                    Props(b, "MONTANTE - PROLONGAMENTO", "Ladderprofile");
                }
                if (mont != null && mont.Length == 2) Solda(P(x, e.afast, e.h), b, mont[i]);
                r[i] = b;
            }
            log.AppendLine("  topo: saída " + e.saida + " - " + (e.saida == "frente" ? "2 pescoços" : "1 pescoço + 1 prolongamento") + " (ext " + e.ext + ", R " + R + "), sapata " + L_SAP + "x" + L_SAP + "x1/4\" soldada no piso");
            return r;
        }

        /// <summary>Tubo curvado (poliviga) pelos vértices locais com raio em cada canto (mesma regra do TuboCurvado do guarda-corpo).</summary>
        PolyBeam Curvo((double x, double y, double z)[] q, double[] raios, string nota)
        {
            var pts = q.Select(t => P(t.x, t.y, t.z)).ToArray();
            V3 W(AsPt a, AsPt b) => new V3(b.x - a.x, b.y - a.y, b.z - a.z).Unit();
            var nrm = W(pts[0], pts[1]).Cross(W(pts[1], pts[2])).Unit();
            var rr = new double[pts.Length];
            for (int k = 1; k < pts.Length - 1; k++) rr[k] = Math.Abs(raios[k]) * (Dot(W(pts[k - 1], pts[k]).Cross(W(pts[k], pts[k + 1])), nrm) >= 0 ? 1 : -1);
            var pl = AsPoly.CreateFromVerticesAndFilletInformation(pts, rr, Vd(nrm), false);
            var pb = new PolyBeam(SEC_TUBO, pl, Vd(nrm)); pb.WriteToDb();
            Props(pb, nota, "Ladderprofile");
            return pb;
        }

        // ---------------- fixação na estrutura: 2 chapas soldadas (usuário 22/10/2026, ref. escada com gaiola laranja) ----------------
        /// <summary>Em cada nível (1ª a fix_ini, depois a cada <= sup_max, a última logo abaixo da chegada) e em cada montante:
        /// chapa de AFASTAMENTO vertical (plano perpendicular a X, por fora do montante) da estrutura até o eixo do tubo, soldada no tubo,
        /// e chapa de BASE encostada na estrutura (plano y = 0) com 2 furos, soldada na de afastamento. Comprimento = afast; altura = fix_alt.</summary>
        void Fixacoes(FilerObject[] mont)
        {
            if (mont == null || mont.Length != 2) return;
            double t = e.fix_esp;
            var niveis = FormaMarinheiro.NiveisFixacoes(e.h, e.fix_alt, e.sup_max, e.fix_ini, e.fix_vigas);   // a mesma regra do Revit (Comum), com as vigas (29/10/2026)
            foreach (var z in niveis)
                for (int i = 0; i < 2; i++)
                {
                    double sx = i == 0 ? -1 : 1, xa = sx * (XM + R_MONT + t / 2);
                    var afa = ChapaV(xa, t, e.afast, z, e.fix_alt, t, "FIXAÇÃO - CHAPA DE AFASTAMENTO");
                    // base em L: aba só para FORA da escada (usuário 22/10/2026, ref. imagem), começando na face da chapa de afastamento
                    double xb = xa + sx * (e.fix_larg / 2 - t / 2);
                    var bas = ChapaParedeT(xb, z, e.fix_larg, e.fix_alt, t, "FIXAÇÃO - CHAPA DE BASE (PARAFUSAR NA ESTRUTURA)");
                    Solda(P(xa, e.afast, z), afa, mont[i]);
                    Solda(P(xa, t, z), afa, bas);
                    double dz = e.fix_alt / 2 - 30, xf = xa + sx * (t / 2 + (e.fix_larg - t) / 2);   // 2 furos na aba, um em cima e um embaixo
                    foreach (double s in new[] { -1.0, 1.0 }) Furo(bas, P(xf, t / 2, z + s * dz), e.fix_furo);
                }
            log.AppendLine("  fixações: " + niveis.Count + " níveis x 2 montantes - chapa de afastamento " + Math.Round(e.afast - t) + " x " + e.fix_alt + " + base " + e.fix_larg + " x " + e.fix_alt + " (3/8\"), 2 furos Ø" + e.fix_furo + " a " + (e.fix_alt - 60));
        }

        /// <summary>Chapa de base no plano da estrutura (y de 0 a t), centrada em (x, z).</summary>
        Plate ChapaParedeT(double x, double z, double larg, double alt, double t, string nota)
        {
            var c = new[] { P(x - larg / 2, 0, z - alt / 2), P(x + larg / 2, 0, z - alt / 2), P(x + larg / 2, 0, z + alt / 2), P(x - larg / 2, 0, z + alt / 2) };
            var pl = Plate.Create(AsPoly.CreateFromVerticesAndFilletInformation(c, new double[c.Length], Vd(Y), true));
            pl.WriteToDb(); pl.Thickness = t;
            foreach (var por in new[] { 0.0, 1.0 }) { try { pl.Portioning = por; } catch { continue; } double a = Dot(Rel(pl.UpperPlane.Origin), Y), b = Dot(Rel(pl.LowerPlane.Origin), Y); if (Math.Min(a, b) > -0.1) break; }
            Props(pl, nota, "Plate");
            return pl;
        }

        // 28/10/2026 (código sem uso, aprovado pelo usuário): as constantes T_SUP e T_ORE (espessuras do antigo suporte soldado na alma
        // da viga da chegada) saíram; ficaram sem leitor quando o SuporteViga saiu (MODULOS.md, "Código sem uso"). O VigaTeste fica: a
        // opção "viga_teste" do plano o alcança (Gerador.VigasTeste).

        /// <summary>TESTE: viga de borda U 6" atrás da escada (face externa na face da estrutura, topo no piso de chegada), sem etiqueta
        /// - faz o papel da viga da plataforma real para testar o suporte na alma.</summary>
        public static string VigaTeste(Escada esc)
        {
            var p = new Pecas(esc);
            var b = p.Perfil("PAG U Laminado#@§@#U 6\" x 1ª alma", (-1200, -40, esc.h - 76), (1200, -40, esc.h - 76), 152.4, esc.h, 'y', 1, 0, "VIGA DE TESTE", "Beam");
            try { b.SetUserAttribute(ATRIB, ""); } catch { }
            return "viga de teste " + b.Handle + " atrás de " + esc.marca;
        }

        /// <summary>Chapa vertical no plano x (local), de y0 a y1, centrada em zc com altura hs e espessura t centrada no plano.</summary>
        Plate ChapaV(double x, double y0, double y1, double zc, double hs, double t, string nota)
        {
            var c = new[] { P(x, y0, zc - hs / 2), P(x, y1, zc - hs / 2), P(x, y1, zc + hs / 2), P(x, y0, zc + hs / 2) };
            var pl = Plate.Create(AsPoly.CreateFromVerticesAndFilletInformation(c, new double[c.Length], Vd(X), true));
            pl.WriteToDb(); pl.Thickness = t;
            try { pl.Portioning = 0.5; } catch { }
            Props(pl, nota, "Plate");
            return pl;
        }

        FilerObject[] topo;
        void Gaiola(FilerObject[] mont, FilerObject[] sobe)
        {
            topo = sobe;
            // aros e verticais pela conta comum com o Revit (PAGold.Comum.GaiolaMarinheiro): montante direito em A2 (~ -37°) e esquerdo
            // em A1 (~ 217°), aro encostado no tubo; saída lateral acima da chegada: abertura com corda >= saida_larg a partir do
            // montante do lado da saída
            var g = new GaiolaMarinheiro(e.larg, e.gaiola_d, e.afast, e.saida, e.saida_larg);
            var aros = new List<(PolyBeam a, double z, double i, double f)>();
            var niveis = FormaMarinheiro.NiveisAros(e.h, e.gaiola_ini, e.aro_max, e.gaiola_topo);
            foreach (var z in niveis)
            {
                var (i0, f0) = g.Aro(z, e.h); bool acima = z > e.h + 1;
                var a = Arco(SEC_02, 0, g.YC, z, g.RC, i0, f0, H_BC, "GAIOLA - ARO", "Ladderbrace");
                aros.Add((a, z, i0, f0));
                if (mont != null && mont.Length == 2)
                {
                    var m = acima && topo != null ? topo : mont;                  // acima da chegada: pescoço/prolongamento
                    if (!(acima && g.Sx > 0)) Solda(P(XM, e.afast, z), a, m[1]);
                    if (!(acima && g.Sx < 0)) Solda(P(-XM, e.afast, z), a, m[0]);
                }
            }
            // verticais: ângulos iguais entre os montantes com no máximo 40° (vão <= 300 mm no Ø 800), linha média encostada por dentro
            // dos aros; com saída lateral, a borda da abertura vai do aro da chegada até o último aro (os aros de cima não ficam com a
            // ponta solta)
            int nv = 0;
            foreach (var v in g.Verticais(niveis, e.h))
            {
                var b = Barra(SEC_02, P(v.X, v.Y, v.Z0), P(v.X, v.Y, v.Z1), Dir(-Math.Sin(v.Ang), Math.Cos(v.Ang)), H_BC, v.Borda ? "GAIOLA - VERTICAL DA ABERTURA" : "GAIOLA - VERTICAL", "Ladderstrip");
                nv++;
                foreach (var a in aros) if (v.Borda ? a.z >= e.h - 1 : v.AngGraus >= a.i - 0.01 && v.AngGraus <= a.f + 0.01) Solda(P(v.X, v.Y, a.z), b, a.a);
            }
            log.AppendLine("  gaiola: " + niveis.Count + " aros (Ø" + e.gaiola_d + ", centro a " + Math.Round(g.YC - e.afast) + " dos degraus), " + nv + " verticais a " + Math.Round(g.Span / g.N, 1) + "° (vão " + Math.Round(2 * g.RV * Math.Sin(g.Span / g.N / 2 * Math.PI / 180)) + " mm)");
        }

        // ---------------- plataforma de descanso (PRJ0001) ----------------
        public const string SEC_U = "PAG U Laminado#@§@#U 4\" x 1ª alma", SEC_L = "PAG Cantoneira#@§@#L 2.1/2\" x 1/4\"",
            SEC_TUBO = "AISC 15.0 Pipe Std#@§@#Pipe1-1/4STD", SEC_ROD = "AISC Flat#@§@#Flat 1/4X8";
        public const double T_PISO = 6.35, H_ROD = 203.2;

        /// <summary>Contorno da seção (início da barra) em coordenadas locais da escada.</summary>
        List<(double x, double y, double z)> Sec(Beam b)
        {
            b.GetProfType().GetOuterAugPolygon(true, 0.2, false, out AsPoly pl);
            pl.TransformBy(b.GetMatProfToWCS());
            return pl.Vertices.Select(q => { var d = new V3(q.x - O.X, q.y - O.Y, q.z - O.Z); return (Dot(d, X), Dot(d, Y), Dot(d, Z)); }).ToList();
        }
        static double Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        /// <summary>Perfil reto entre a e b (locais) com a seção posicionada pela caixa: topo em zTop e face "fora" (ao longo de nOut, x ou y local) em fora.
        /// Testa as 4 rotações (e o espelho) até a altura ao longo de Z = alt; com espelho: true = abas para dentro (U) ou abas para dentro/baixo (L).</summary>
        StraightBeam Perfil(string sec, (double x, double y, double z) a, (double x, double y, double z) b, double alt, double zTop, char eixoN, double sinalN, double fora, string nota, string role, Func<List<(double x, double y, double z)>, bool> aceita = null)
        {
            var ax = new V3(b.x - a.x, b.y - a.y, b.z - a.z).Unit();
            foreach (var zv in new[] { Z, Z * -1, ax.Cross(Z), ax.Cross(Z) * -1 })
                foreach (bool esp in new[] { false, true })
                {
                    var bm = new StraightBeam(sec, P(a.x, a.y, a.z), P(b.x, b.y, b.z), Vd(zv)); bm.WriteToDb();
                    if (esp) bm.SetCrossSectionMirrored(true, false);
                    var c = Sec(bm);
                    double zr = c.Max(q => q.z) - c.Min(q => q.z);
                    if (Math.Abs(zr - alt) > 0.5 || (aceita != null && !aceita(c))) { bm.DelFromDb(); continue; }
                    double dz = zTop - c.Max(q => q.z);
                    double nv = sinalN > 0 ? c.Max(q => eixoN == 'x' ? q.x : q.y) : c.Min(q => eixoN == 'x' ? q.x : q.y);
                    double dn = double.IsNaN(fora) ? 0 : fora - nv;
                    bm.DelFromDb();
                    double dx = eixoN == 'x' ? dn : 0, dyy = eixoN == 'y' ? dn : 0;
                    var bm2 = new StraightBeam(sec, P(a.x + dx, a.y + dyy, a.z + dz), P(b.x + dx, b.y + dyy, b.z + dz), Vd(zv)); bm2.WriteToDb();
                    if (esp) bm2.SetCrossSectionMirrored(true, false);
                    Props(bm2, nota, role); return bm2;
                }
            throw new Exception("não consegui orientar " + nota);
        }

        void Plataforma()
        {
            var pf = e.plataforma; int sx = (pf.lado ?? e.saida) == "esq" ? -1 : 1;
            double x0 = RC + T_BC / 2 + pf.folga, x1 = x0 + pf.comp;     // borda junto à gaiola e borda externa (em |x|)
            double y0 = 0, y1 = pf.larg, zt = e.h - T_PISO;               // parede, frente, topo do quadro
            double X_(double v) => sx * v;
            double UH = 101.6;
            // quadro em U 4" (abas para dentro): frente, fundo (parede), 2 laterais e 1 travessa no meio
            bool AbasDentro(List<(double x, double y, double z)> c, char eixo, double sinalFora)
            {
                // a alma (lado de fora) tem pontos nas 2 alturas extremas no valor extremo do eixo
                double ext = sinalFora > 0 ? c.Max(q => eixo == 'x' ? q.x : q.y) : c.Min(q => eixo == 'x' ? q.x : q.y);
                var naAlma = c.Where(q => Math.Abs((eixo == 'x' ? q.x : q.y) - ext) < 0.5).ToList();
                return naAlma.Count >= 2 && naAlma.Max(q => q.z) - naAlma.Min(q => q.z) > UH - 1;
            }
            var frente = Perfil(SEC_U, (X_(x0), y1, zt), (X_(x1), y1, zt), UH, zt, 'y', 1, y1, "PLATAFORMA - VIGA FRENTE", "Beam", c => AbasDentro(c, 'y', 1));
            var fundo = Perfil(SEC_U, (X_(x0), y0, zt), (X_(x1), y0, zt), UH, zt, 'y', -1, y0, "PLATAFORMA - VIGA FUNDO", "Beam", c => AbasDentro(c, 'y', -1));
            double yi0 = y0 + 40.2, yi1 = y1 - 40.2;                      // entre as abas das vigas frente/fundo
            var ladoIn = Perfil(SEC_U, (X_(x0), yi0, zt), (X_(x0), yi1, zt), UH, zt, 'x', -sx, X_(x0), "PLATAFORMA - VIGA LATERAL", "Beam", c => AbasDentro(c, 'x', -sx));
            var ladoEx = Perfil(SEC_U, (X_(x1), yi0, zt), (X_(x1), yi1, zt), UH, zt, 'x', sx, X_(x1), "PLATAFORMA - VIGA LATERAL", "Beam", c => AbasDentro(c, 'x', sx));
            var trav = Perfil(SEC_U, (X_((x0 + x1) / 2), yi0, zt), (X_((x0 + x1) / 2), yi1, zt), UH, zt, 'x', 1, double.NaN, "PLATAFORMA - TRAVESSA", "Beam");
            foreach (var v in new FilerObject[] { ladoIn, ladoEx, trav }) { Solda(P(X_(x0), yi0, zt), v, fundo); Solda(P(X_(x0), yi1, zt), v, frente); }
            // piso: chapa 1/4" sobre o quadro
            var cont = new[] { P(X_(x0), y0, e.h), P(X_(x1), y0, e.h), P(X_(x1), y1, e.h), P(X_(x0), y1, e.h) };
            var piso = Plate.Create(AsPoly.CreateFromVerticesAndFilletInformation(cont, new double[cont.Length], Vd(Z), true));
            piso.WriteToDb(); piso.Thickness = T_PISO;
            // espessura para baixo (face superior no nível do piso)
            foreach (var por in new[] { 0.0, 1.0, 0.5 }) { try { piso.Portioning = por; } catch { continue; } if (Math.Abs(Math.Max(Dot(Rel(piso.UpperPlane.Origin), Z), Dot(Rel(piso.LowerPlane.Origin), Z)) - e.h) < 0.1) break; }
            Props(piso, "PLATAFORMA - PISO CHAPA 1/4\"", "Plate");
            foreach (var v in new FilerObject[] { frente, fundo, ladoIn, ladoEx, trav }) Solda(P(X_((x0 + x1) / 2), y1 / 2, e.h), piso, v);
            // mãos-francesas L 2.1/2" x 1/4" a 45° da viga da frente até a parede + chapa FX.002 na parede
            foreach (double xm in new[] { x0 + 150, x1 - 150 })
            {
                double ya = y1 - 60, za = zt - UH, dz = ya - y0 - 10;
                var mf = new StraightBeam(SEC_L, P(X_(xm), ya, za), P(X_(xm), y0 + 10, za - dz), Vd(X)); mf.WriteToDb();
                Props(mf, "PLATAFORMA - MÃO-FRANCESA", "Brace");
                Solda(P(X_(xm), ya, za), mf, frente);
                var fx = ChapaParede(X_(xm), za - dz, "FX.002 - MÃO-FRANCESA");
                Solda(P(X_(xm), y0 + 5, za - dz), mf, fx);
            }
            foreach (double xm in new[] { x0 + 60, x1 - 60 }) { var fx = ChapaParede(X_(xm), zt - UH / 2, "FX.002 - VIGA FUNDO"); Solda(P(X_(xm), y0, zt - UH / 2), fundo, fx); }
            // guarda-corpo: frente e lateral externa (aberto do lado da gaiola e na parede)
            GuardaCorpo(new[] { (X_(x0 + 30), y1 - 30), (X_(x1 - 30), y1 - 30), (X_(x1 - 30), y0 + 60) });
            log.AppendLine("  plataforma: " + pf.comp + " x " + pf.larg + " lado " + (sx > 0 ? "dir" : "esq") + " (quadro U 4\", piso 1/4\", 2 mãos-francesas, guarda-corpo)");
        }

        V3 Rel(AsPt p) => new V3(p.x - O.X, p.y - O.Y, p.z - O.Z);

        /// <summary>FX.002: chapa 132 x 62 x 1/4" encostada na estrutura (plano y = 0), com 2 furos Ø 14 a 92.</summary>
        Plate ChapaParede(double x, double z, string nota)
        {
            var c = new[] { P(x - 66, 0, z - 31), P(x + 66, 0, z - 31), P(x + 66, 0, z + 31), P(x - 66, 0, z + 31) };
            var pl = Plate.Create(AsPoly.CreateFromVerticesAndFilletInformation(c, new double[c.Length], Vd(Y), true));
            pl.WriteToDb(); pl.Thickness = 6.35;
            foreach (var por in new[] { 0.0, 1.0 }) { try { pl.Portioning = por; } catch { continue; } double a = Dot(Rel(pl.UpperPlane.Origin), Y), b = Dot(Rel(pl.LowerPlane.Origin), Y); if (Math.Min(a, b) > -0.1) break; }
            Props(pl, nota, "Plate");
            return pl;
        }

        /// <summary>Guarda-corpo pelos pontos (x,y locais, eixo dos postes): poste tubo 1.1/4", corrimão tubo a 1200, barra 1.1/2" x 3/16" com topo a 708, rodapé 8" x 1/4" de 6 a 209 (PRJ0001).</summary>
        void GuardaCorpo((double x, double y)[] pts)
        {
            var postes = new List<(StraightBeam b, double x, double y)>();
            var todos = new List<(double x, double y)>();
            double cx = pts.Average(p => p.x), cy = pts.Average(p => p.y);
            for (int i = 0; i < pts.Length - 1; i++)
            {
                var (ax, ay) = pts[i]; var (bx, by) = pts[i + 1];
                double L = Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)); int n = Math.Max(1, (int)Math.Ceiling(L / 1500 - 1e-6));
                for (int k = 0; k < n; k++) todos.Add((ax + (bx - ax) * k / n, ay + (by - ay) * k / n));
            }
            todos.Add(pts[pts.Length - 1]);
            foreach (var (x, y) in todos)
            {
                var po = new StraightBeam(SEC_TUBO, P(x, y, e.h), P(x, y, e.h + 1200), Vd(X)); po.WriteToDb(); Props(po, "GUARDA-CORPO - POSTE", "Railing_Post_Landing");
                postes.Add((po, x, y));
            }
            for (int i = 0; i < pts.Length - 1; i++)
            {
                var (ax, ay) = pts[i]; var (bx, by) = pts[i + 1];
                var d = new V3(bx - ax, by - ay, 0).Unit();
                var nrm = d.Cross(Z); if ((cx - ax) * nrm.X + (cy - ay) * nrm.Y < 0) nrm = nrm * -1;   // para dentro da plataforma
                double ob = R_MONT + T_BC / 2, orr = R_MONT + T_PISO / 2;                              // barras encostadas por dentro dos postes
                var tubo = new StraightBeam(SEC_TUBO, P(ax, ay, e.h + 1200), P(bx, by, e.h + 1200), Vd(Z)); tubo.WriteToDb(); Props(tubo, "GUARDA-CORPO - CORRIMÃO", "Railing_Handrail_Landing");
                var mid = Barra(SEC_02, P(ax + nrm.X * ob, ay + nrm.Y * ob, e.h + 708 - H_BC / 2), P(bx + nrm.X * ob, by + nrm.Y * ob, e.h + 708 - H_BC / 2), Z, H_BC, "GUARDA-CORPO - BARRA INTERMEDIÁRIA", "Railing_Kneerail_Landing");
                var rod = Barra(SEC_ROD, P(ax + nrm.X * orr, ay + nrm.Y * orr, e.h + 6 + H_ROD / 2), P(bx + nrm.X * orr, by + nrm.Y * orr, e.h + 6 + H_ROD / 2), Z, H_ROD, "GUARDA-CORPO - RODAPÉ", "Railing_Kickprofile_Landing");
                foreach (var po in postes)
                {
                    double t = (po.x - ax) * d.X + (po.y - ay) * d.Y, dist = Math.Abs((po.x - ax) * nrm.X + (po.y - ay) * nrm.Y);
                    if (dist > 1 || t < -1 || t > Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)) + 1) continue;
                    Solda(P(po.x, po.y, e.h + 1200), tubo, po.b); Solda(P(po.x, po.y, e.h + 700), mid, po.b); Solda(P(po.x, po.y, e.h + 100), rod, po.b);
                }
            }
        }

        // alçapão (06/11/2026): folha logo abaixo do 1º aro, eixo VERTICAL em 2 gonzos comerciais no montante do lado e.alc_gonzo
        public const double FOLGA_ALC = 15;                   // da folha do alçapão até o 1º aro (por baixo)
        public const double ALT_ESCORA = 350;                 // do gonzo de cima ao de baixo (onde a escora da folha chega)
        public const string SEC_GONZO = "AISC 15.0 Pipe Std#@§@#Pipe3/4STD";     // gonzo comercial (dobradiça de pino p/ solda) 3/4"
        public const string SEC_GONZO_RESERVA = "AISC 15.0 Pipe Std#@§@#Pipe1STD";
        public const string SEC_ESCORA = "AISC 15.0 Pipe Std#@§@#Pipe1STD";      // escora: tubo 1" SCH40 (o do degrau)
        public const double R_GONZO = 13.35, L_GONZO = 80;    // tubo 3/4" (Ø 26,7) x 80

        void Alcapao(FilerObject[] mont)
        {
            // alçapão no COMEÇO da gaiola da 1ª escada (usuário 22/10/2026): fecha a gaiola embaixo do 1º aro, trancado com cadeado
            // para que pessoa não autorizada não suba.
            // 06/11/2026 (usuário, com a imagem do alçapão do PRJ0001: "não faz sentido, é impossível abrir"): o de antes ficava DENTRO do
            // 1º aro (14 mm de folga) e girava num eixo horizontal junto da escada - abrindo, subia e ficava em pé na frente dos degraus
            // (e batia no aro). Agora é o do PRJ0001: folha horizontal LOGO ABAIXO do 1º aro, do tamanho da gaiola, girando num eixo
            // VERTICAL - 2 gonzos comerciais soldados no montante do lado e.alc_gonzo (usuário: "lado oposto ao pilar"; gonzo "comprado
            // pronto e só listado") - e abre para o lado, para fora da gaiola. O gonzo de baixo recebe a escora (tubo 1") que segura a
            // folha em balanço. Cadeado no OUTRO montante: chapa na folha (por baixo da barra de apoio) sobre a chapa do montante, furos
            // Ø 14 alinhados; abrindo, as chapas se separam na horizontal.
            if (!Regras.TemGaiola(e)) { log.AppendLine("  AVISO: alçapão pedido numa escada sem gaiola - não gerado"); return; }
            double zAro = FormaMarinheiro.NiveisAros(e.h, e.gaiola_ini, e.aro_max, e.gaiola_topo).First();
            double z = zAro - H_BC - FOLGA_ALC;                              // meio da folha (barras em pé de altura H_BC)
            double rA = RC;                                                  // abaixo do aro: a folha acompanha a gaiola (PRJ0001 Ø 800)
            double yCorda = e.afast + R_MONT + GAP_ALC + T_BC01 / 2;        // barra de apoio junto aos montantes (lado da escada)
            double dy = yCorda - YC; if (Math.Abs(dy) >= rA) { log.AppendLine("  AVISO: alçapão não cabe na gaiola"); return; }
            double xc = Math.Sqrt(rA * rA - dy * dy);
            int s = e.alc_gonzo == "esq" ? -1 : 1;                           // lado dos gonzos (olhando a escada de frente, como "saida")
            FilerObject mG = mont != null && mont.Length == 2 ? mont[s > 0 ? 1 : 0] : null, mC = mont != null && mont.Length == 2 ? mont[s > 0 ? 0 : 1] : null;
            double aIni = Math.Atan2(dy, xc) * 180 / Math.PI, aFim = 180 - aIni;   // arco pelo fundo da gaiola
            var arco = Arco(SEC_02, 0, YC, z, rA, aIni, aFim + (aFim < aIni ? 360 : 0), H_BC, "ALÇAPÃO - ARO", "Ladderbrace");
            var corda = Barra(SEC_01, P(-xc, yCorda, z), P(xc, yCorda, z), Z, H_BC, "ALÇAPÃO - BARRA DE APOIO", "Ladderbrace");
            Solda(P(xc, yCorda, z), arco, corda); Solda(P(-xc, yCorda, z), arco, corda);
            // barras a 160 (padrão PRJ0001) do apoio até o aro
            for (int k = -7; k <= 7; k += 2)
            {
                double xb = k * e.alc_passo / 2; if (Math.Abs(xb) > xc - 30) continue;   // ±80, ±240 ... (simétrico)
                double yf = YC + Math.Sqrt(rA * rA - xb * xb) - T_BC / 2;
                var b = Barra(SEC_02, P(xb, yCorda + T_BC01 / 2, z), P(xb, yf, z), Z, H_BC, "ALÇAPÃO - BARRA", "Ladderstrip");
                Solda(P(xb, yCorda, z), b, corda); Solda(P(xb, yf, z), b, arco);
            }
            // diagonal de travamento: do canto dos gonzos até o aro do outro lado (PRJ0001)
            double xd = xc * 0.85, yd = YC + Math.Sqrt(rA * rA - xd * xd) - T_BC;
            var dg = Barra(SEC_02, P(s * (xc - 20), yCorda + T_BC01 / 2, z), P(-s * xd, yd, z), Z, H_BC, "ALÇAPÃO - DIAGONAL", "Ladderstrip");
            Solda(P(s * (xc - 20), yCorda, z), dg, corda);
            // gonzos: encostados no montante, a 45° para fora e para a gaiola (o canto da folha); eixo vertical
            double dG = (R_MONT + R_GONZO) * Math.Sqrt(0.5), xg = s * (XM + dG), yg = e.afast + dG;
            // topo do gonzo de cima no topo da folha (06/11/2026: centrado na folha ele passava 6 mm acima e encostava na ponta do 1º aro)
            double zg1 = z + H_BC / 2 - L_GONZO / 2;
            var g1 = Gonzo(xg, yg, zg1); var g2 = Gonzo(xg, yg, z - ALT_ESCORA);
            Solda(P(xg, yg, z), g1, corda); Solda(P(xg, yg, z + H_BC / 4), g1, arco);
            foreach (var (g, zg) in new[] { (g1, zg1), (g2, z - ALT_ESCORA) }) if (g != null && mG != null) Solda(P(XM * s, e.afast, zg), g, mG);
            // escora: do gonzo de baixo até o aro da folha, no ponto mais afastado do lado dos gonzos (ângulo 0 / 180)
            var qA = P(s * rA, YC, z - H_BC / 2);
            if (g2 != null)
            {
                var esc = new StraightBeam(SEC_ESCORA, P(xg, yg, z - ALT_ESCORA), qA, Vd(Z)); esc.WriteToDb();
                Props(esc, "ALÇAPÃO - ESCORA", "Ladderbrace");
                Solda(P(xg, yg, z - ALT_ESCORA), esc, g2); Solda(qA, esc, arco);
            }
            // cadeado: chapa da folha (por baixo da barra de apoio) e chapa do montante (logo abaixo dela), furos Ø 14 alinhados
            double xp = -s * XM, zInf = z - H_BC / 2, ang = Math.PI / 2, yFuro = R_MONT + 40;
            var chA = ChapaH(xp, e.afast, ang, yCorda - T_BC01 / 2 - e.afast, R_MONT + 60, 50, zInf, false, "ALÇAPÃO - CHAPA DO CADEADO");
            var chM = ChapaH(xp, e.afast, ang, R_MONT - 2, R_MONT + 60, 50, zInf - T_ORE - 1, false, "ESCADA - CHAPA DO CADEADO DO ALÇAPÃO");
            Solda(P(xp, yCorda, zInf), chA, corda);
            if (mC != null) Solda(P(xp, e.afast + R_MONT, zInf - T_ORE - 1), chM, mC);
            foreach (var pl in new[] { chA, chM }) Furo(pl, P(xp, e.afast + yFuro, z), 14);
            log.AppendLine("  alçapão abaixo do 1º aro (z " + Math.Round(z) + "): Ø" + Math.Round(2 * rA) + ", barras a " + e.alc_passo + ", eixo vertical em 2 gonzos 3/4\" no montante "
                + (s > 0 ? "dir" : "esq") + " (abre para o lado), escora tubo 1\" até o gonzo de baixo, cadeado no outro montante (furo Ø14)");
        }

        /// <summary>Gonzo comercial (dobradiça de pino para soldar) em pé, centro (x, y, zc) local: só aparece na lista (item comercial
        /// pela Nota "GONZO"). Perfil tubo 3/4" x 80; sem esse perfil no banco, tubo 1".</summary>
        StraightBeam Gonzo(double x, double y, double zc)
        {
            foreach (var sec in new[] { SEC_GONZO, SEC_GONZO_RESERVA })
            {
                try
                {
                    var g = new StraightBeam(sec, P(x, y, zc - L_GONZO / 2), P(x, y, zc + L_GONZO / 2), Vd(X)); g.WriteToDb();
                    Props(g, "ALÇAPÃO - GONZO", "Ladderbrace");
                    if (sec != SEC_GONZO) log.AppendLine("  AVISO: perfil do gonzo " + SEC_GONZO + " não existe - usado " + sec);
                    return g;
                }
                catch (Exception ex) { log.AppendLine("  AVISO gonzo (" + sec + "): " + ex.Message); }
            }
            return null;
        }

        /// <summary>06/11/2026: refaz SÓ o alçapão de uma escada que já existe (sem mexer na gaiola, nos degraus nem nas marcas das outras
        /// peças): apaga as peças etiquetadas da escada que são do alçapão (pela Nota: "ALÇAPÃO ...", as orelhas/chapas do cadeado e da
        /// articulação de antes), os parafusos-eixo da articulação antiga e as soldas ligadas a elas; gera o alçapão novo.</summary>
        public static string RefazAlcapao(Escada esc, FilerObject[] montantes)
        {
            var p = new Pecas(esc);
            DatabaseManager.GetModelObjectIds(out var ids);
            var doAlcapao = new List<AtomicElement>(); var parafusos = new List<FilerObject>(); var soldas = new List<WeldPattern>();
            foreach (var id in ids)
            {
                var o = DatabaseManager.Open(id);
                string v = null; try { v = (o as AtomicElement)?.GetUserAttribute(ATRIB); } catch { }
                if (v != p.tag) continue;
                if (o is WeldPattern w) soldas.Add(w);
                else if (o is ScrewBoltPattern sb) parafusos.Add(sb);
                else if (o is AtomicElement ae && EhDoAlcapao(ae.Note)) doAlcapao.Add(ae);
            }
            var hs = new HashSet<string>(doAlcapao.Select(a => a.Handle), StringComparer.OrdinalIgnoreCase);
            int ns = 0;
            foreach (var w in soldas)
            {
                try
                {
                    w.GetConnectedObjects(out IEnumerable<Autodesk.AdvanceSteel.CADLink.Database.ObjectId> lig, Loc.kInShop);
                    if (lig.Any(i => DatabaseManager.Open(i) is FilerObject f && hs.Contains(f.Handle))) { w.DelFromDb(); ns++; }
                }
                catch { }
            }
            foreach (var b in parafusos) { try { b.DelFromDb(); } catch { } }
            foreach (var a in doAlcapao) { try { a.DelFromDb(); } catch { } }
            p.log.AppendLine("  alçapão antigo apagado: " + doAlcapao.Count + " peça(s), " + parafusos.Count + " parafuso(s)-eixo, " + ns + " solda(s)");
            p.Alcapao(montantes);
            p.Principais(montantes);
            p.log.AppendLine("  peças novas: " + p.nPecas + ", soldas " + p.nSoldas);
            return p.log.ToString();
        }

        static bool EhDoAlcapao(string nota)
        {
            string n = (nota ?? "").ToUpperInvariant();
            return n.StartsWith("ALÇAPÃO") || n.Contains("DO ALÇAPÃO") || n == "GAIOLA - CHAPA DO CADEADO";
        }

        /// <summary>Chapa horizontal 1/4" radial (de r0 a r1 no ângulo ang, largura w), face em zFace; acima = espessura para cima.</summary>
        Plate ChapaH(double cx, double cy, double ang, double r0, double r1, double w, double zFace, bool acima, string nota)
        {
            double ux = Math.Cos(ang), uy = Math.Sin(ang), vx = -uy * w / 2, vy = ux * w / 2;
            var c = new[] { P(cx + ux * r0 + vx, cy + uy * r0 + vy, zFace), P(cx + ux * r1 + vx, cy + uy * r1 + vy, zFace), P(cx + ux * r1 - vx, cy + uy * r1 - vy, zFace), P(cx + ux * r0 - vx, cy + uy * r0 - vy, zFace) };
            var pl = Plate.Create(AsPoly.CreateFromVerticesAndFilletInformation(c, new double[c.Length], Vd(Z), true));
            pl.WriteToDb(); pl.Thickness = 6.35;
            foreach (var por in new[] { 0.0, 1.0 })
            {
                try { pl.Portioning = por; } catch { continue; }
                double a = Dot(Rel(pl.UpperPlane.Origin), Z), b = Dot(Rel(pl.LowerPlane.Origin), Z);
                if (acima ? Math.Min(a, b) > zFace - 0.1 : Math.Max(a, b) < zFace + 0.1) break;
            }
            Props(pl, nota, "Plate");
            return pl;
        }

        /// <summary>Furo redondo na chapa (centro no plano da chapa).</summary>
        void Furo(Plate pl, AsPt centro, double d)
        {
            try
            {
                pl.GetDefinitionPlaneCS().GetCoordSystem(out AsPt o, out AsVec xv, out AsVec yv, out AsVec zv);
                var v = new AsVec(centro.x - o.x, centro.y - o.y, centro.z - o.z);
                var m = new Autodesk.AdvanceSteel.Geometry.Matrix2d().SetTranslation(new Autodesk.AdvanceSteel.Geometry.Vector2d(v.DotProduct(xv), v.DotProduct(yv)));
                pl.AddFeature(new PlateFeatContour(m, d / 2));
            }
            catch (Exception ex) { log.AppendLine("  AVISO furo do cadeado: " + ex.Message); }
        }
    }
}
