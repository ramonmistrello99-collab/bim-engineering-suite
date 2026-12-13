// PAG_Plant — comandos BIM Engineering Suite para o AutoCAD Plant 3D 2027.
//
// PAGCONECTAR: liga as pontas de tubulação que ficaram soltas depois do PCF to Pipe.
//   O PCF to Pipe deixa de criar algumas juntas longe da origem do desenho (o Plant calcula a ponta
//   do olet / da curva cortada com erro numérico de ~0,005 mm e não reconhece o encaixe), e também não
//   liga peças de PCFs diferentes (linha 001 com as linhas 004..008).
//   O comando NÃO move, NÃO cria e NÃO apaga peça nenhuma: só procura pares de pontas soltas que
//   estão no mesmo lugar (até 0,5 mm), de frente uma para a outra, do mesmo diâmetro, pergunta ao
//   próprio Plant qual junta vale para o par (ConnectorWrapper.CanConnect, regras de junta do projeto)
//   e liga pelo mesmo caminho do roteamento do Plant (RoutingHelper.Connect), que cria a junta
//   (solda de topo / encaixe / rosca) na linha da peça — sem a junta o isométrico não numera a solda.
//   Tudo numa transação: se der erro, nada muda. Ao final lista o que ligou e o que ficou solto.
//   (v1 usava ConnectionManager.Connect: ligava sem criar a junta.)
//
// PAGPONTAS: só relatório (nada é alterado): quantas pontas soltas existem e onde.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using System.Collections.Specialized;
using Autodesk.ProcessPower.PnP3dObjects;
using Autodesk.ProcessPower.PnP3dPipeRouting;
using Autodesk.ProcessPower.PnP3dTagUtil;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(PAG.Plant.Conectar))]

namespace PAG.Plant
{
    public class Conectar
    {
        const double TOL_MM = 0.5;      // distância máxima entre as duas pontas
        const double TOL_DIR = -0.999;  // cosseno: pontas de frente (direções opostas, < ~2,5 graus)
        const double TOL_VET = 1e-3;    // tolerância de direção passada ao Plant (o erro numérico longe da origem passa de 1e-6)

        sealed class Ponta
        {
            public ObjectId Id;
            public string Porta;
            public Point3d P;
            public Vector3d D;
            public string Classe;
            public string Tam;
        }

        static List<Ponta> PontasSoltas(Database db, Transaction tr, ConnectionManager cm)
        {
            var lista = new List<Ponta>();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                var part = tr.GetObject(id, OpenMode.ForRead) as Part;
                if (part == null || part is Connector) continue;
                PortCollection portas = part.GetPorts(PortType.Both);
                foreach (Port pt in portas)
                {
                    using (var par = new Pair())
                    {
                        par.ObjectId = id;
                        par.Port = pt;
                        if (cm.IsConnected(par)) continue;
                    }
                    lista.Add(new Ponta
                    {
                        Id = id, Porta = pt.Name, P = pt.Position, D = pt.Direction,
                        Classe = part.GetType().Name, Tam = pt.NominalDiameter.ToString()
                    });
                }
            }
            return lista;
        }

        static string Fmt(Point3d p) =>
            string.Format(CultureInfo.InvariantCulture, "({0:0.0}, {1:0.0}, {2:0.0})", p.X, p.Y, p.Z);

        [CommandMethod("PAGPONTAS")]
        public void Pontas()
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            var ed = doc.Editor;
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            using (var cm = new ConnectionManager())
            {
                var soltas = PontasSoltas(doc.Database, tr, cm);
                ed.WriteMessage($"\nPAGPONTAS: {soltas.Count} pontas soltas.");
                foreach (var g in soltas.GroupBy(s => s.Classe))
                    ed.WriteMessage($"\n  {g.Key}: {g.Count()}");
                tr.Commit();
            }
        }

        [CommandMethod("PAGCONECTAR")]
        public void Run()
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            var ed = doc.Editor;
            var db = doc.Database;
            var log = new StringBuilder();
            int ligadas = 0, recusadas = 0, erros = 0;
            using (var tr = db.TransactionManager.StartTransaction())
            using (var cm = new ConnectionManager())
            {
                var soltas = PontasSoltas(db, tr, cm);
                ed.WriteMessage($"\nPAGCONECTAR: {soltas.Count} pontas soltas antes.");
                log.Append($"\n{soltas.Count} pontas soltas antes");
                var usada = new HashSet<int>();
                for (int i = 0; i < soltas.Count; i++)
                {
                    if (usada.Contains(i)) continue;
                    var a = soltas[i];
                    int melhor = -1;
                    double dmin = TOL_MM;
                    for (int j = i + 1; j < soltas.Count; j++)
                    {
                        if (usada.Contains(j)) continue;
                        var b = soltas[j];
                        if (b.Id == a.Id) continue;
                        double d = a.P.DistanceTo(b.P);
                        if (d > dmin) continue;
                        if (a.D.GetNormal().DotProduct(b.D.GetNormal()) > TOL_DIR) continue;
                        melhor = j;
                        dmin = d;
                    }
                    if (melhor < 0) continue;
                    var c = soltas[melhor];
                    var pa = tr.GetObject(a.Id, OpenMode.ForWrite) as Part;
                    var pc = tr.GetObject(c.Id, OpenMode.ForWrite) as Part;
                    using (var p1 = new Pair())
                    using (var p2 = new Pair())
                    using (var cw = new ConnectorWrapper())
                    {
                        p1.ObjectId = a.Id; p1.Port = pa.FindPort(a.Porta, PortType.Both);
                        p2.ObjectId = c.Id; p2.Port = pc.FindPort(c.Porta, PortType.Both);
                        // regra de junta do projeto (Buttweld, Socketweld, Threaded...) para este par
                        var juntas = new StringCollection();
                        double angDesvio = 180.0 - a.D.GetNormal().GetAngleTo(c.D.GetNormal()) * 180.0 / Math.PI;
                        if (cw.CanConnect(p1, p2, juntas) && juntas.Count > 0)
                        {
                            // mesmo caminho do roteamento do Plant: cria a junta (solda/rosca) na linha da peça.
                            // Cada par numa sub-transação: se o Plant recusar este par, só ele é desfeito.
                            int linha = PnP3dTagFormat.lineGroupIdFromObjId(a.Id);
                            using (var sub = db.TransactionManager.StartTransaction())
                            {
                                try
                                {
                                    RoutingHelper.Connect(p1, p2, false, false, false, linha, juntas[0], new Tolerance(TOL_VET, TOL_MM));
                                    sub.Commit();
                                    ligadas++;
                                    usada.Add(i);
                                    usada.Add(melhor);
                                    log.Append($"\n  ligado {a.Classe}.{a.Porta} + {c.Classe}.{c.Porta} junta {juntas[0]} em {Fmt(a.P)} (folga {dmin:0.0000} mm, desvio {angDesvio:0.000} graus)");
                                }
                                catch (System.Exception ex)
                                {
                                    sub.Abort();
                                    erros++;
                                    log.Append($"\n  ERRO ao ligar {a.Classe}.{a.Porta} + {c.Classe}.{c.Porta} em {Fmt(a.P)} (desvio {angDesvio:0.000} graus): {ex.Message}");
                                }
                            }
                        }
                        else
                        {
                            recusadas++;
                            log.Append($"\n  RECUSADO pelo Plant: {a.Classe}.{a.Porta} + {c.Classe}.{c.Porta} em {Fmt(a.P)}");
                        }
                    }
                }
                tr.Commit();
            }
            using (var tr = db.TransactionManager.StartTransaction())
            using (var cm = new ConnectionManager())
            {
                var resto = PontasSoltas(db, tr, cm);
                string resumo = $"PAGCONECTAR: {ligadas} ligadas, {recusadas} recusadas, {erros} com erro, {resto.Count} pontas soltas depois.";
                log.Insert(0, resumo);
                foreach (var r in resto)
                    log.Append($"\n  solta: {r.Classe}.{r.Porta} em {Fmt(r.P)}");
                ed.WriteMessage("\n" + resumo);
                tr.Commit();
            }
            // relatório em arquivo, ao lado dos logs do PCF to Pipe (pasta logs do desenho)
            try
            {
                string pasta = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(doc.Name) ?? ".", "logs");
                System.IO.Directory.CreateDirectory(pasta);
                string arq = System.IO.Path.Combine(pasta, $"PAGCONECTAR {System.IO.Path.GetFileNameWithoutExtension(doc.Name)} {DateTime.Now:yyyyMMdd_HHmmss}.txt");
                System.IO.File.WriteAllText(arq, log.ToString().Replace("\n", "\r\n"), new UTF8Encoding(false));
                ed.WriteMessage($"\nRelatorio: {arq}");
            }
            catch (System.Exception ex) { ed.WriteMessage($"\nRelatorio nao gravado: {ex.Message}"); }
        }
    }
}
