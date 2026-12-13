// RMV1_Comandos.Ensaio.cs - AS RM 1.1: RMV1T_PARAFUSO_ENSAIO, ferramenta de ENSAIO (30/10/2026).
// O tanque de teste não tinha nenhum parafuso no AS (só chapas/vigas), então o QUADRO DE FIXAÇÕES da DM-01 só mostrava a linha vazia. Este comando cria
// conjuntos de parafusos (InfinitMidScrewBoltPattern, 1 parafuso) nas chapas pedidas, para exercitar a leitura em CÓPIA do modelo. Padrão BIM Engineering Suite dos
// parafusos do guarda-corpo (PAG_Ligacoes.cs): ASTM A325, conjunto Mu2S, 3/4" (19,05 mm), montagem em campo. NÃO é comando de produção.
// Entrada (arquivo JSON, como os demais RMV1T_*): {"diametro":19.05,"parafusos":[{"handle":"BF","centro":[x,y,z],"eixo":"x|y|z"}]}
//   handle = handle do AS da chapa a ligar; centro = ponto do parafuso (mm, WCS); eixo = direção do eixo do parafuso (normal da chapa).
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AdvanceSteel.Modelling;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using AsPt=Autodesk.AdvanceSteel.Geometry.Point3d;
using AsVec=Autodesk.AdvanceSteel.Geometry.Vector3d;
using Loc=Autodesk.AdvanceSteel.ConstructionTypes.AtomicElement.eAssemblyLocation;

namespace RMV1
{
    public sealed partial class Commands
    {
        [CommandMethod("RMV1","RMV1T_PARAFUSO_ENSAIO",CommandFlags.Session)] public void BoltTest()
        {
            var ed=AcApp.DocumentManager.MdiActiveDocument.Editor;
            var pj=ed.GetString(new PromptStringOptions("\nArquivo JSON dos parafusos de ensaio: "){AllowSpaces=true});if(pj.Status!=PromptStatus.OK)return;
            ed.WriteMessage("\n"+EnsaioParafusos(pj.StringResult.Trim().Trim('"'))+"\n");
        }
        static string EnsaioParafusos(string spec)
        {
            var log=new StringBuilder();int criados=0;
            try
            {
                using var json=JsonDocument.Parse(File.ReadAllText(spec,Encoding.UTF8));var root=json.RootElement;
                double diameter=root.TryGetProperty("diametro",out var d)?d.GetDouble():19.05;
                using(var access=new DocumentAccess(null,false))
                {
                    foreach(var item in root.GetProperty("parafusos").EnumerateArray())
                    {
                        string handle=item.GetProperty("handle").GetString();var c=item.GetProperty("centro").EnumerateArray().Select(x=>x.GetDouble()).ToArray();
                        string axis=(item.TryGetProperty("eixo",out var e)?e.GetString():"z").ToLowerInvariant();
                        var plate=FilerObject.GetFilerObjectByHandle(handle);if(plate==null){log.AppendLine("  chapa "+handle+" não encontrada");continue;}
                        AsVec dx,dy;   // eixo do parafuso = dx x dy
                        switch(axis){case "x":dx=new AsVec(0,1,0);dy=new AsVec(0,0,1);break;case "y":dx=new AsVec(0,0,1);dy=new AsVec(1,0,0);break;default:dx=new AsVec(1,0,0);dy=new AsVec(0,1,0);break;}
                        var bolt=new InfinitMidScrewBoltPattern(new AsPt(c[0],c[1],c[2]),dx,dy);
                        bolt.WriteToDb();
                        try{bolt.Standard="ASTM A325";}catch(System.Exception ex){log.AppendLine("  AVISO norma: "+ex.Message);}
                        try{bolt.BoltAssembly="Mu2S";}catch{}
                        bolt.ScrewDiameter=diameter;bolt.Nx=1;bolt.Ny=1;bolt.AssemblyLocation=Loc.kOnSite;
                        bolt.Connect(new[]{plate},Loc.kOnSite);
                        criados++;
                    }
                    access.Commit();   // sem isto o AS descarta o que foi criado (ensaio limpo18: "8 criados" e nenhum no modelo)
                }
            }
            catch(System.Exception error){log.AppendLine("ERRO: "+error.Message);}
            string result="parafuso de ensaio: "+criados+" conjunto(s) criado(s)\n"+log;
            try{File.WriteAllText(spec+".log",result,new UTF8Encoding(false));}catch{}
            return result.Trim();
        }
    }
}
