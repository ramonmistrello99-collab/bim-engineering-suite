// PAG_MarinheiroGerador.cs - gera/atualiza escadas marinheiro BIM Engineering Suite como joint NATIVO "Escada Marinheiro" (CageLadder) do AS 2027.
// Plano (mesmo arquivo do Revit): {"marinheiros":[{"id":"<UniqueId>","marca":"EM1","base":[x,y,z],"dir":[dx,dy,0],"h":6000, ...}]}
//   base = ponto na FACE da estrutura, no eixo da escada, no nível do piso de partida; dir = da parede para quem sobe (horizontal).
// Criação: a API não cria este joint (new UserAutoConstructionObject trava o AS - 22/10/2026), então o 1º lance de cada escada nova
// é feito pelo comando nativo "_AstM4CrConByVB CageLadder" (2 pontos) e o Pos aplica os parâmetros pelo filer (Load + UpdateDrivenConstruction).
// Rodar de novo: acha o joint pela etiqueta "PAGEM:<id>#<lance>" nos pontos de entrada (UserDefinedPoint.Description) e só atualiza.
// Teste (dev): PAGCH_EXEC  PAG_Marinheiro_DevN.dll|PAGold.Marinheiro.Gerador|Gera|<plano.json>
// 28/10/2026 (fase 3): TemGaiola, Lances, a conferência NR-12 e o 1º degrau vêm de Plugins/Comum (PAGold.Comum.RegraMarinheiro
// e FormaMarinheiro), os mesmos do Revit; a conferência passou a ser a do Revit somada à do AS (decisão do usuário, ver lá).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using PAGold.Comum;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AdvanceSteel.Modelling;
using AsPt = Autodesk.AdvanceSteel.Geometry.Point3d;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace PAGold.Marinheiro
{
    /// <summary>Uma escada do plano (valores em mm). Padrões = padrão BIM Engineering Suite aprovado (NR-12 Anexo III item 13).</summary>
    public sealed class Escada
    {
        public string id { get; set; } = "";
        public string marca { get; set; } = "";
        public double[] @base { get; set; } = { 0, 0, 0 };
        public double[] dir { get; set; } = { 0, -1, 0 };
        public double h { get; set; }                       // piso de partida até piso de chegada
        // padrão BIM Engineering Suite = projeto PRJ0001 (escada marinheiro p/ caixa de água), conferido com a NR-12
        public double larg { get; set; } = 600;             // vão livre entre montantes (13 e: 400-600) - PRJ0001: 642 eixo a eixo
        public double passo { get; set; } = 250;            // passo dos degraus (13 h: 250-300) - PRJ0001: 250
        public double afast { get; set; } = 200;            // face da estrutura até o eixo do degrau (13 j: >= 150)
        public string gaiola { get; set; } = "auto";        // auto (H >= 3000, padrão BIM Engineering Suite) / sim / nao (13 c: obrigatória acima de 3500)
        public double gaiola_ini { get; set; } = 2000;      // piso até o 1º aro (13 c: a partir de 2000) - PRJ0001: 2000
        public double gaiola_d { get; set; } = 800;         // diâmetro interno da gaiola (13.1: 650-800) - PRJ0001: R 400
        public double aro_max { get; set; } = 750;          // espaçamento entre aros (13.1 a: <= 1500) - PRJ0001: 750
        public double ext { get; set; } = 1200;             // montantes acima da chegada (13 c/d: 1100-1200)
        public double sup_max { get; set; } = 2000;         // espaçamento máximo dos suportes à estrutura
        public string montante { get; set; } = "AISC 15.0 Pipe Std|Pipe1-1/4STD";   // tubo 1.1/4" SCH40 (07)
        public string degrau { get; set; } = "AISC 15.0 Pipe Std|Pipe1STD";          // tubo 1" SCH40 (06)
        public string aro { get; set; } = "AISC Flat|Flat 3/16X1 1/2";               // barra chata 1.1/2" x 3/16" (02)
        public string vertical { get; set; } = "AISC Flat|Flat 3/16X1 1/2";
        public double montante_larg { get; set; } = 42.16;  // Ø do montante (direção da parede)
        public double degrau_d { get; set; } = 2 * FormaMarinheiro.RD;   // Ø do degrau (13 k: 25-38) - tubo 1" SCH40: 33,4 exato (raio 16,7 no Comum, o mesmo do Revit)
        public double gaiola_topo { get; set; } = 1100;     // último aro acima da chegada (13 c: 1100-1200); usuário 22/10: "o último pode ficar um pouco mais baixo" (abaixo da curva do pescoço)
        public string saida { get; set; } = "dir";          // lado da saída para a plataforma (olhando a escada de frente): dir / esq / frente
        public double saida_larg { get; set; } = FormaMarinheiro.SAIDA_LARG;   // abertura da gaiola acima da chegada, do lado da saída (600, a do Revit)
        public bool alcapao { get; set; } = true;           // alçapão de entrada no nível de chegada (PRJ0001)
        public double alc_passo { get; set; } = 160;        // barras do alçapão (PRJ0001: 160)
        public string alc_gonzo { get; set; } = "dir";      // montante dos gonzos do alçapão (olhando a escada de frente): dir / esq (06/11/2026)
        public double pesc { get; set; } = 150;             // pescoço "frente": desce no piso a 150 da face da estrutura (para dentro da plataforma)
        public double pesc_lat { get; set; } = 400;         // pescoço lateral: desce no piso a 400 do eixo do montante, do lado da saída
        public double pesc_raio { get; set; } = FormaMarinheiro.RPESC;   // raio do pescoço = curva SCH40 raio longo ANSI B16.9 (1,5 x NPS 1.1/4", 47,625) - usuário 22/10/2026
        // fixação na estrutura (usuário 22/10/2026): chapa de afastamento soldada no montante + chapa de base com 2 furos, soldadas entre si.
        // O COMPRIMENTO da fixação é o afastamento (afast: face da estrutura até o eixo do montante/degrau).
        public double fix_alt { get; set; } = 150;          // altura das chapas
        public double fix_larg { get; set; } = 100;         // largura da chapa de base (encostada na estrutura)
        public double fix_esp { get; set; } = 9.525;        // espessura das 2 chapas (3/8")
        public double fix_furo { get; set; } = 18;          // furos da base (parafuso 5/8")
        public double fix_ini { get; set; } = 300;          // 1ª fixação acima do piso de partida
        // 29/10/2026 (pedido do usuário): alturas (mm acima do piso de partida da escada INTEIRA) das vigas onde há fixação, o meio de
        // cada viga; o Lances as converte para o pé de cada lance. Ausente/vazio = só as fixações do espaçamento (como sempre).
        public double[] fix_vigas { get; set; } = new double[0];
        public bool viga_teste { get; set; }                // só teste: cria uma viga de borda no topo (Gerador.VigasTeste)
        public Plat plataforma { get; set; }                // plataforma de descanso no nível de chegada (null = sem)
        // modelos (usuário 22/10/2026): "direta" = sobe direto e sai pela frente na plataforma; "lateral" = o topo vira para a plataforma ao lado;
        // "descanso" = divide a altura em lances alternados (até lance_max) com plataforma de descanso entre eles; o último sai por saida_topo
        public string modelo { get; set; } = "direta";
        public double lance_max { get; set; } = 6000;       // 13 g: até 6000 entre plataformas
        public double desloc { get; set; } = 1100;          // eixos dos lances consecutivos (13 g: >= 700) - PRJ0001: 1100
        public string saida_topo { get; set; } = "frente";  // saída do último lance no modelo "descanso"
    }

    /// <summary>Plataforma de descanso (PRJ0001: quadro U 4" 1375 x 890, piso chapa 1/4", 2 mãos-francesas L 2.1/2", guarda-corpo).</summary>
    public sealed class Plat
    {
        public double comp { get; set; } = 1375;            // ao longo da parede
        public double larg { get; set; } = 890;             // da parede para fora (13 / item 10: largura útil >= 600)
        public string lado { get; set; }                    // dir / esq (padrão = lado da saída da escada)
        public double folga { get; set; } = 20;             // da gaiola até o quadro
    }

    /// <summary>Regras NR-12 -> itens do joint CageLadder. Lança erro com a lista do que está fora da norma.
    /// 28/10/2026: a conferência, os lances e a gaiola automática são os do Revit (PAGold.Comum.RegraMarinheiro).</summary>
    public static class Regras
    {
        /// <summary>NR-12 (Anexo III 13 / 13.1) pela conferência comum com o Revit (PAGold.Comum.RegraMarinheiro.Confere): valores
        /// <= 0 = "sem valor" (desde 28/10/2026 também sup_max e, no "descanso", lance_max: com 0 o Lances e as fixações tentariam
        /// ~2 bilhões de lances/níveis); topo da gaiola 1100-1200; plataforma de descanso com largura >= 600; Ø do degrau 25-38 (só o
        /// AS tem degrau_d); afastamento >= 150 + 21,1 (ou + montante_larg/2, se maior). lanceInterno = um lance que o próprio Lances
        /// dividiu (modelo "lance", só por dentro do AS); o plano não pode trazer "lance". Desde 28/10/2026 (decisão do usuário: "Igual
        /// ao espaçamento: nos dois plugins, valor <= 0 é 'sem valor' e a escada não é gerada. Vazio ou ausente continua 150.") também
        /// fix_alt <= 0 ("EM1: fix_alt sem valor"); sem a chave no plano vale o padrão da Escada (150).</summary>
        public static List<string> Confere(Escada e, bool lanceInterno = false) => RegraMarinheiro.Confere(new EscadaNr12
        {
            H = e.h, Largura = e.larg, Passo = e.passo, Afastamento = e.afast, GaiolaInicio = e.gaiola_ini, GaiolaDiametro = e.gaiola_d,
            Aros = e.aro_max, GaiolaTopo = e.gaiola_topo, Montantes = e.ext, FixacaoEspacamento = e.sup_max, FixacaoAltura = e.fix_alt, LanceMax = e.lance_max, Deslocamento = e.desloc,
            PlataformaLargura = (e.plataforma ?? new Plat()).larg,          // sem plataforma no plano o Lances monta a padrão (890)
            DegrauD = e.degrau_d, MontanteD = e.montante_larg, Gaiola = e.gaiola, Modelo = e.modelo,
            FixacaoInicio = e.fix_ini, FixacaoEspessura = e.fix_esp, FixacaoLargura = e.fix_larg,   // 29/10/2026
        }, e.marca == "" ? e.id : e.marca, chave => chave, lanceInterno);

        static Escada Copia(Escada e) => JsonSerializer.Deserialize<Escada>(JsonSerializer.Serialize(e));

        /// <summary>Lances a gerar (cada um vira um joint nativo + peças) pela regra comum com o Revit (RegraMarinheiro.Lances).
        /// id do lance = id#k no modelo "descanso" (lance com modelo "lance", base deslocada e plataforma de descanso no topo).</summary>
        public static List<Escada> Lances(Escada e)
        {
            var r = new List<Escada>();
            foreach (var l in RegraMarinheiro.Lances(e.modelo, e.h, e.lance_max, e.desloc, e.saida, e.saida_topo, e.gaiola, e.alcapao))
            {
                var c = Copia(e); c.saida = l.Saida;
                if (!l.Descanso) { c.plataforma = null; r.Add(c); continue; }     // direta (sai pela frente) / lateral: um lance só
                c.id = e.id + "#" + (l.K + 1); c.marca = e.marca + (e.marca == "" ? "" : "-") + "L" + (l.K + 1); c.h = l.H; c.modelo = "lance";
                c.fix_vigas = (e.fix_vigas ?? new double[0]).Select(v => v - l.Z).ToArray();   // vigas valem em cada lance, medidas do pé dele
                V3 y = new V3(e.dir[0], e.dir[1], 0).Unit(), x = y.Cross(new V3(0, 0, 1));
                c.@base = new[] { e.@base[0] + x.X * l.X, e.@base[1] + x.Y * l.X, e.@base[2] + l.Z };
                c.gaiola = l.Gaiola;                                         // a gaiola segue a altura total
                c.alcapao = l.Alcapao;                                       // alçapão só no começo da 1ª escada
                c.plataforma = !l.Plataforma ? null : (e.plataforma != null ? JsonSerializer.Deserialize<Plat>(JsonSerializer.Serialize(e.plataforma)) : new Plat());
                if (c.plataforma != null) c.plataforma.lado = c.saida;
                r.Add(c);
            }
            return r;
        }

        public static bool TemGaiola(Escada e) => RegraMarinheiro.TemGaiola(e.gaiola, e.h);   // auto = a partir de 3 m (padrão BIM Engineering Suite)

        public static Dictionary<string, object> Itens(Escada e)
        {
            double p = e.passo;            // último degrau no piso de chegada; o 1º fica com o resto (150-400, <= 550 da 13 i)
            double ini = FormaMarinheiro.PrimeiroDegrau(e.h, p);   // 1º degrau (a mesma conta do Revit)
            var (mc, ms) = Sec(e.montante); var (dc, ds) = Sec(e.degrau); var (ac, asec) = Sec(e.aro); var (vc, vs) = Sec(e.vertical);
            V3 y = new V3(e.dir[0], e.dir[1], 0).Unit(), z = new V3(0, 0, 1), x = y.Cross(z);
            bool gaiola = TemGaiola(e);
            double r = e.gaiola_d / 2;
            return new Dictionary<string, object>
            {
                ["Height"] = e.h, ["HeightExtension"] = 0.0,     // acima da chegada: pescoço curvo / prolongamento próprios (Pecas.Topo)
                ["Width"] = e.larg, ["WidthLayout"] = 0,
                ["StringerClass"] = mc, ["StringerSection"] = ms,
                ["RungClass"] = dc, ["RungSection"] = ds,
                ["SpacingBy"] = 0, ["DistanceBetweenRungs"] = p, ["StartDistance"] = ini, ["DistanceLayout"] = 0,
                // fixação na estrutura = suporte BIM Engineering Suite de 2 chapas (Pecas.Fixacoes, usuário 22/10/2026); sem a ligação nativa à parede
                // (sem ela o joint põe os degraus na linha dos pontos de entrada -> Aplica desloca os pontos "afast" para fora)
                ["WallConnection"] = 0, ["WallDistance"] = e.afast - e.montante_larg / 2,
                ["WallSpacing"] = e.sup_max, ["WallStartDistance"] = e.fix_ini,
                // gaiola e alçapão do PRJ0001 são peças próprias (PAG_MarinheiroPecas): o tipo nativo tem ganchos e laterais retas
                ["CageType"] = 0, ["TopCageType"] = 0,
                ["HeightOfFirstBrace"] = e.gaiola_ini, ["BraceSpacingby"] = 0, ["DistanceBetweenBraces"] = e.aro_max,
                ["BraceSectionClass"] = ac, ["BraceSection"] = asec, ["RadiusReference"] = 0,
                ["BraceDepth"] = e.gaiola_d, ["CageWidth"] = e.gaiola_d, ["BraceRadius"] = r,
                ["FirstBraceSectionClass"] = ac, ["FirstBraceSection"] = asec, ["FirstBraceDepth"] = e.gaiola_d, ["FirstCageWidth"] = e.gaiola_d, ["FirstBraceRadius"] = r,
                ["TopBraceSectionClass"] = ac, ["TopBraceSection"] = asec, ["TopBraceDepth"] = e.gaiola_d, ["TopBraceWidth"] = e.gaiola_d, ["TopBraceRadius"] = r,
                ["BandSectionClass"] = vc, ["BandSection"] = vs, ["NumberOnStraightPart"] = 1, ["NumberOnOutSidePart"] = 5,
                ["TopBandSectionClass"] = vc, ["TopBandSection"] = vs, ["TopNumberOnStraightPart"] = 1, ["TopNumberOnOutSidePart"] = 5,
                ["XAxisX"] = x.X, ["XAxisY"] = x.Y, ["XAxisZ"] = x.Z, ["YAxisX"] = y.X, ["YAxisY"] = y.Y, ["YAxisZ"] = y.Z, ["ZAxisX"] = 0.0, ["ZAxisY"] = 0.0, ["ZAxisZ"] = 1.0,
            };
        }

        static (string, string) Sec(string s) { var p = s.Split('|'); return (p[0], p.Length > 1 ? p[1] : ""); }
    }

    public readonly struct V3
    {
        public readonly double X, Y, Z;
        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator *(V3 a, double k) => new V3(a.X * k, a.Y * k, a.Z * k);
        public V3 Cross(V3 b) => new V3(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public V3 Unit() { double l = Math.Sqrt(X * X + Y * Y + Z * Z); return new V3(X / l, Y / l, Z / l); }
    }

    public static class Gerador
    {
        public const string PREFIXO = "PAGEM:";
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        sealed class Estado { public string plano { get; set; } public string dll { get; set; } public string cont { get; set; } public List<string> antes { get; set; } public List<Escada> pendentes { get; set; } public List<string> log { get; set; } }

        /// <summary>Lê o plano: atualiza as escadas que já existem e enfileira o comando nativo para as novas (uma por vez, seguida de Pos).</summary>
        public static string Gera(string plano) => GeraPlano(plano, "");

        /// <summary>TESTE (dev): uma viga U 6" no topo de cada escada do plano que tiver "viga_teste": true.</summary>
        public static string VigasTeste(string plano)
        {
            var r = new List<string>();
            using (var da = new DocumentAccess(null, false))
            {
                foreach (var e in Le(plano, out _).Where(x => x.viga_teste)) r.Add(Pecas.VigaTeste(Regras.Lances(e).Last()));
                da.Commit();
            }
            return string.Join("\n", r);
        }   // dev (PAGCH_EXEC acha o método pelo nome: sem sobrecarga)

        /// <summary>continuacao = comando que recebe o arquivo de estado depois do comando nativo (R.M.V1: "RMV1_MARINHEIRO_POS"); vazio = PAGCH_EXEC (dev).</summary>
        public static string GeraPlano(string plano, string continuacao)
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            // 28/10/2026 (ensaio, item 8): plano sem "marinheiros" apagava todas as escadas; agora não mexe em nada (Remocao)
            string docPlano, titPlano;
            using (var jr = JsonDocument.Parse(System.IO.File.ReadAllText(plano)))
            {
                if (!Remocao.TemChave(jr.RootElement)) return Remocao.SemChave;
                docPlano = Remocao.Documento(jr.RootElement); titPlano = Remocao.Titulo(jr.RootElement);
            }
            var lidas = Le(plano, out var erros);
            var log = new List<string>(erros);
            var esc = new List<Escada>();
            foreach (var e0 in lidas)
            {
                var err0 = Regras.Confere(e0);
                if (err0.Count > 0) { log.AddRange(err0); esc.Add(null); continue; }
                esc.AddRange(Regras.Lances(e0));
            }
            var ignorar = new HashSet<string>(lidas.Where(e0 => Regras.Confere(e0).Count > 0).Select(e0 => e0.id));
            esc = esc.Where(x => x != null).ToList();
            // item 8: outro projeto do Revit = recusa; escada que sumiu do plano = pergunta (padrão Não); lances a mais seguem a escada
            var (docModelo, titModelo) = LerRegistro(doc.Name);
            List<string> existIds;
            using (new DocumentAccess(null, true)) existIds = Joints().Keys.ToList();
            var aval = Remocao.Avaliar(docPlano, docModelo, titModelo, existIds, lidas.Select(x => x.id), esc.Select(x => x.id), ignorar);
            if (aval.Recusar) return aval.Motivo;
            bool removerSumidas = aval.Sumidas.Count > 0 && System.Windows.Forms.SystemInformation.UserInteractive
                && System.Windows.Forms.MessageBox.Show(Remocao.Pergunta(aval), "AS RM 1.1 — escada marinheiro", System.Windows.Forms.MessageBoxButtons.YesNo,
                    System.Windows.Forms.MessageBoxIcon.Warning, System.Windows.Forms.MessageBoxDefaultButton.Button2) == System.Windows.Forms.DialogResult.Yes;
            if (aval.Sumidas.Count > 0 && !removerSumidas) log.Add(Remocao.Mantidas(aval));
            var remover = new HashSet<string>(aval.Lances.Concat(removerSumidas ? aval.Sumidas : new List<string>()));
            var novas = new List<Escada>();
            using (var da = new DocumentAccess(null, false))
            {
                var exist = Joints();
                foreach (var e in esc)
                {
                    var err = Regras.Confere(e, lanceInterno: true); if (err.Count > 0) { log.AddRange(err); continue; }   // lances do descanso têm modelo "lance"
                    if (exist.TryGetValue(e.id, out var j)) log.Add(Nome(e) + ": atualizada\n" + Aplica(j, e).TrimEnd());
                    else novas.Add(e);
                }
                // escada com erro de norma fica como está no AS (não apaga); lances a mais saem; as que saíram do plano só com o seu Sim
                foreach (var kv in exist.Where(kv => remover.Contains(kv.Key)).ToList()) { Pecas.Apaga(PREFIXO + kv.Key); Apaga(kv.Value); log.Add("removida escada " + kv.Key + (aval.Lances.Contains(kv.Key) ? " (lance a mais)" : " (não está no plano; confirmado por você)")); }
                da.Commit();
            }
            if (docPlano.Length > 0) GravaRegistro(doc.Name, docPlano, titPlano, log);
            var st = new Estado { plano = plano, dll = DllAtual(), cont = continuacao, pendentes = novas, log = log };
            return Proxima(st, doc);
        }

        /// <summary>Depois do comando nativo: acha o joint novo, etiqueta e aplica os parâmetros; segue para a próxima escada nova.</summary>
        public static string Pos(string arqEstado)
        {
            var st = JsonSerializer.Deserialize<Estado>(System.IO.File.ReadAllText(arqEstado));
            var e = st.pendentes[0]; st.pendentes.RemoveAt(0);
            using (var da = new DocumentAccess(null, false))
            {
                var novo = TodosJoints().FirstOrDefault(j => !st.antes.Contains(j.Handle));
                if (novo == null) st.log.Add(Nome(e) + ": ERRO - o comando nativo não criou a escada");
                else
                {
                    foreach (var u in novo.InputObjects.OfType<UserDefinedPoint>()) u.Description = PREFIXO + e.id;
                    st.log.Add(Nome(e) + ": criada (joint " + novo.Handle + ")\n" + Aplica(novo, e).TrimEnd());
                }
                da.Commit();
            }
            return Proxima(st, AcApp.DocumentManager.MdiActiveDocument);
        }

        static string Proxima(Estado st, Autodesk.AutoCAD.ApplicationServices.Document doc)
        {
            string arq = st.plano + ".marinheiro.json";
            if (st.pendentes.Count == 0)
            {
                string txt = string.Join("\n", st.log);
                try { System.IO.File.WriteAllText(st.plano + ".marinheiro.log", txt); } catch { }
                return txt == "" ? "nada a fazer" : txt;
            }
            var e = st.pendentes[0];
            using (new DocumentAccess(null, true)) st.antes = TodosJoints().Select(j => j.Handle).ToList();
            System.IO.File.WriteAllText(arq, JsonSerializer.Serialize(st));
            string P(double[] p) => p[0].ToString("0.###", CI) + "," + p[1].ToString("0.###", CI) + "," + p[2].ToString("0.###", CI);
            var p1 = new[] { e.@base[0], e.@base[1], e.@base[2] + e.h };
            doc.SendStringToExecute("_AstM4CrConByVB CageLadder\n_non " + P(e.@base) + "\n_non " + P(p1) + "\n"
                + (string.IsNullOrEmpty(st.cont) ? "PAGCH_EXEC\n" + st.dll + "|PAGold.Marinheiro.Gerador|Pos|" + arq + "\n" : st.cont + "\n" + arq + "\n"), true, false, false);
            return "criando " + Nome(e) + " pelo comando nativo...";
        }

        /// <summary>28/10/2026 (ensaio, item 8): de qual projeto do Revit vieram as escadas deste DWG (&lt;dwg&gt;.rmv1.marinheiro.json).</summary>
        static string RegistroArquivo(string dwg) => dwg + ".rmv1.marinheiro.json";
        static (string Documento, string Titulo) LerRegistro(string dwg)
        {
            try
            {
                string f = RegistroArquivo(dwg); if (!System.IO.File.Exists(f)) return ("", "");
                using var j = JsonDocument.Parse(System.IO.File.ReadAllText(f)); var r = j.RootElement;
                string S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                return (S("documento"), S("titulo"));
            }
            catch { return ("", ""); }
        }
        static void GravaRegistro(string dwg, string documento, string titulo, List<string> log)
        {
            try
            {
                if (!System.IO.Path.IsPathRooted(dwg) || !System.IO.File.Exists(dwg)) { log.Add("AVISO: registro de origem das escadas não gravado (salve o DWG)."); return; }
                System.IO.File.WriteAllText(RegistroArquivo(dwg), JsonSerializer.Serialize(new { contrato = "rmv1.marinheiro.registro", documento, titulo, atualizadoUtc = DateTime.UtcNow }, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex) { log.Add("AVISO: registro de origem das escadas não gravado (" + ex.Message + ")."); }
        }

        static string DllAtual() => typeof(Gerador).Assembly.GetName().Name + ".dll";   // dev: carregada por bytes (Location vazio)

        static string Nome(Escada e) => "escada " + (e.marca == "" ? e.id : e.marca);

        /// <summary>Aplica os itens da regra sobre o filer atual do joint e move os 2 pontos de entrada.</summary>
        static string Aplica(UserAutoConstructionObject j, Escada e)
        {
            var itens = j.Save().GetItems();
            foreach (var kv in Regras.Itens(e))
            {
                object v = kv.Value;
                if (itens.TryGetValue(kv.Key, out var a) && a is int && v is double d) v = (int)Math.Round(d);
                itens[kv.Key] = v;
            }
            var f = new Filer();
            foreach (var kv in itens) f.WriteItem(kv.Value, kv.Key);
            var pts = j.InputObjects.OfType<UserDefinedPoint>().ToList();
            if (pts.Count == 2)
            {
                var dy = new V3(e.dir[0], e.dir[1], 0).Unit();
                var (bx, by, bz) = (e.@base[0] + dy.X * e.afast, e.@base[1] + dy.Y * e.afast, e.@base[2]);   // eixo dos degraus a "afast" da estrutura
                var lo = pts.OrderBy(u => u.Point.z).ToList();
                lo[0].Point = new AsPt(bx, by, bz); lo[1].Point = new AsPt(bx, by, bz + e.h);
            }
            j.Load(f);
            j.UpdateDrivenConstruction();
            // montantes do joint (esquerdo = x local negativo primeiro) para soldar a gaiola própria
            var y = new V3(e.dir[0], e.dir[1], 0).Unit(); var x = y.Cross(new V3(0, 0, 1));
            var mont = j.CreatedObjects.OfType<StraightBeam>().Where(b => (b.Role ?? "").StartsWith("Ladderprofile"))
                .OrderBy(b => { var p = b.GetPointAtStart(); return (p.x - e.@base[0]) * x.X + (p.y - e.@base[1]) * x.Y; }).Cast<FilerObject>().ToArray();
            return Pecas.Gera(e, mont.Length == 2 ? mont : null);
        }

        /// <summary>06/11/2026: refaz só o alçapão das escadas do plano que já existem no modelo (Pecas.RefazAlcapao), sem tocar no joint
        /// nem nas outras peças. Escada nova ou com erro de norma fica de fora (use o RMV1_MARINHEIRO). Resultado em &lt;plano&gt;.alcapao.log.</summary>
        public static string RefazAlcapao(string plano)
        {
            var log = new List<string>();
            using (var da = new DocumentAccess(null, false))
            {
                var exist = Joints();
                foreach (var e0 in Le(plano, out _))
                {
                    if (Regras.Confere(e0).Count > 0) { log.Add(Nome(e0) + ": fora da norma - não mexi (use o botão Escada marinheiro)"); continue; }
                    foreach (var e in Regras.Lances(e0).Where(x => x.alcapao))
                    {
                        if (!exist.TryGetValue(e.id, out var j)) { log.Add(Nome(e) + ": não está no modelo - não mexi (use o botão Escada marinheiro)"); continue; }
                        var y = new V3(e.dir[0], e.dir[1], 0).Unit(); var x = y.Cross(new V3(0, 0, 1));
                        var mont = j.CreatedObjects.OfType<StraightBeam>().Where(b => (b.Role ?? "").StartsWith("Ladderprofile"))
                            .OrderBy(b => { var p = b.GetPointAtStart(); return (p.x - e.@base[0]) * x.X + (p.y - e.@base[1]) * x.Y; }).Cast<FilerObject>().ToArray();
                        log.Add(Nome(e) + ": alçapão refeito\n" + Pecas.RefazAlcapao(e, mont.Length == 2 ? mont : null).TrimEnd());
                    }
                }
                da.Commit();
            }
            string txt = log.Count == 0 ? "nenhuma escada com alçapão no plano" : string.Join("\n", log);
            try { System.IO.File.WriteAllText(plano + ".alcapao.log", txt); } catch { }
            return txt;
        }

        static void Apaga(UserAutoConstructionObject j)
        {
            var pts = j.InputObjects.OfType<UserDefinedPoint>().ToList();
            j.DelFromDb();
            foreach (var u in pts) { try { u.DelFromDb(); } catch { } }
        }

        static IEnumerable<UserAutoConstructionObject> TodosJoints()
        {
            DatabaseManager.GetModelObjectIds(out Autodesk.AdvanceSteel.CADLink.Database.ObjectId[] ids);
            foreach (var oid in ids)
                if (DatabaseManager.Open(oid) is UserAutoConstructionObject j && SafeRule(j) == "CageLadder") yield return j;
        }

        static string SafeRule(UserAutoConstructionObject j) { try { return j.NewRuleTypeRunName; } catch { return ""; } }

        /// <summary>Joints etiquetados por id do plano.</summary>
        static Dictionary<string, UserAutoConstructionObject> Joints()
        {
            var r = new Dictionary<string, UserAutoConstructionObject>();
            foreach (var j in TodosJoints())
            {
                var tag = j.InputObjects.OfType<UserDefinedPoint>().Select(u => u.Description ?? "").FirstOrDefault(s => s.StartsWith(PREFIXO));
                if (tag != null) r[tag.Substring(PREFIXO.Length)] = j;
            }
            return r;
        }

        static List<Escada> Le(string plano, out List<string> erros)
        {
            erros = new List<string>();
            using var jd = JsonDocument.Parse(System.IO.File.ReadAllText(plano));
            if (!jd.RootElement.TryGetProperty("marinheiros", out var arr)) return new List<Escada>();
            var r = new List<Escada>();
            foreach (var el in arr.EnumerateArray())
            {
                try { r.Add(JsonSerializer.Deserialize<Escada>(el.GetRawText())); }
                catch (Exception ex) { erros.Add("marinheiro inválido no plano: " + ex.Message); }
            }
            return r;
        }
    }
}
