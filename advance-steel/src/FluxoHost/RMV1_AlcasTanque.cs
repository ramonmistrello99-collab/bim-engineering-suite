// RMV1_AlcasTanque.cs - alças da tampa do tanque: PEÇA ESPECIAL do Revit -> BARRA REDONDA Ø3/8" curvada (04/11/2026, pedido do usuário).
// As alças chegam pelo SMLX como SpecialPart (bloco com o id do Revit, peso 0, material A36). O plugin só lê vigas e chapas (NativeModel), então
// elas ficavam fora do quadro de marcas, da lista e das folhas, mas o AS as marcava no arranjo (1016/1017). No começo do Gerar do TANQUE cada
// peça especial com forma de alça em pé (AlcaPura.DaCaixa) vira uma poliviga AISC RoundBar RB 3/8 com a linha de centro do U, no material da
// chapa em que se apoia; a peça especial é apagada, o AS numera a peça nova (marcas existentes preservadas) e o modelo é salvo.
// Desligar: RMV1_TANQUE_ALCAS=0. Peça especial que não parece alça fica como está e é contada no aviso.
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AdvanceSteel.Modelling;
using RMV1.Fluxos;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using Db=Autodesk.AutoCAD.DatabaseServices;
using AsId=Autodesk.AdvanceSteel.CADLink.Database.ObjectId;
using AsPt=Autodesk.AdvanceSteel.Geometry.Point3d;
using AsVec=Autodesk.AdvanceSteel.Geometry.Vector3d;
using AsPoly=Autodesk.AdvanceSteel.Geometry.Polyline3d;

namespace RMV1
{
    public static partial class Runtime
    {
        /// <summary>Caixa (mundo) de um objeto do AS pelo AutoCAD: handle do AutoCAD = handle do AS + 1 (o mesmo do arranjo e das caixas COM).</summary>
        static (double[] Min,double[] Max)? CaixaAutoCad(Db.Database db,string asHandle)
        {
            try
            {
                long h=Convert.ToInt64(asHandle,16)+1;
                var oid=db.GetObjectId(false,new Db.Handle(h),0);
                using var tr=db.TransactionManager.StartOpenCloseTransaction();
                var g=((Db.Entity)tr.GetObject(oid,Db.OpenMode.ForRead)).GeometricExtents;
                return (new[]{g.MinPoint.X,g.MinPoint.Y,g.MinPoint.Z},new[]{g.MaxPoint.X,g.MaxPoint.Y,g.MaxPoint.Z});
            }
            catch{return null;}
        }
        /// <summary>Converte as alças (peças especiais) do tanque em barra curvada; null se nada a fazer. Roda no começo do Gerar, com o modelo salvo.</summary>
        public static string AlcasTanque(FlowProject p)
        {
            if(p==null||p.ActiveProfile!="TANQUE"||Environment.GetEnvironmentVariable("RMV1_TANQUE_ALCAS")=="0")return null;
            var db=AcApp.DocumentManager.MdiActiveDocument.Database;
            var especiais=new List<(AsId Id,string Handle,string Bloco,double[] Min,double[] Max)>();
            var chapas=new List<(double[] Min,double[] Max,string Material)>();
            DatabaseManager.GetModelObjectIds(out AsId[] ids);
            using(new DocumentAccess(null,true))
                foreach(var id in ids)
                {
                    using var o=DatabaseManager.Open(id);   // descartado ao fim da volta (A-4)
                    if(o is SpecialPart sp){var c=CaixaAutoCad(db,sp.Handle);string bloco="";try{bloco=sp.BlockName??"";}catch{}if(c!=null)especiais.Add((id,sp.Handle,bloco,c.Value.Min,c.Value.Max));}
                    else if(o is PlateBase pl&&!string.IsNullOrWhiteSpace(pl.Material)){var c=CaixaAutoCad(db,pl.Handle);if(c!=null)chapas.Add((c.Value.Min,c.Value.Max,pl.Material));}
                }
            if(especiais.Count==0)return null;
            string comum=chapas.GroupBy(c=>c.Material).OrderByDescending(g=>g.Count()).Select(g=>g.Key).FirstOrDefault();
            var log=new List<string>();int feitas=0;var formas=new List<Dictionary<string,object>>();
            using(var da=new DocumentAccess(null,false))
            {
                foreach(var e in especiais)
                {
                    var g=AlcaPura.DaCaixa(e.Min,e.Max,AlcaPura.DiametroBarra,out string motivo);
                    if(g==null){log.Add("peça especial "+e.Handle+(e.Bloco==""?"":" ("+e.Bloco+")")+" mantida: "+motivo);continue;}
                    // material da chapa onde a alça se apoia (centro da alça dentro da chapa em planta, face de cima a até 15 mm do pé); senão o mais comum
                    double cx=(e.Min[0]+e.Max[0])/2,cy=(e.Min[1]+e.Max[1])/2;
                    string mat=chapas.Where(c=>cx>=c.Min[0]&&cx<=c.Max[0]&&cy>=c.Min[1]&&cy<=c.Max[1]&&Math.Abs(c.Max[2]-e.Min[2])<=15).OrderBy(c=>Math.Abs(c.Max[2]-e.Min[2])).Select(c=>c.Material).FirstOrDefault()??comum;
                    if(string.IsNullOrWhiteSpace(mat)){log.Add("peça especial "+e.Handle+" mantida: nenhuma chapa no modelo para dar o material");continue;}
                    var pts=g.Vertices.Select(v=>new AsPt(v[0],v[1],v[2])).ToArray();
                    // mesma regra de sinal do raio do TuboCurvado/Curvo (guarda-corpo, marinheiro): positivo se o canto vira no sentido da normal
                    double[] W(AsPt a,AsPt b){double dx=b.x-a.x,dy=b.y-a.y,dz=b.z-a.z,n=Math.Sqrt(dx*dx+dy*dy+dz*dz);return new[]{dx/n,dy/n,dz/n};}
                    double[] X(double[] a,double[] b)=>new[]{a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]};
                    var nr=X(W(pts[0],pts[1]),W(pts[1],pts[2]));double nn=Math.Sqrt(nr[0]*nr[0]+nr[1]*nr[1]+nr[2]*nr[2]);nr=new[]{nr[0]/nn,nr[1]/nn,nr[2]/nn};
                    var rr=new double[pts.Length];
                    for(int k=1;k<pts.Length-1;k++){var t=X(W(pts[k-1],pts[k]),W(pts[k],pts[k+1]));rr[k]=Math.Abs(g.Raios[k])*((t[0]*nr[0]+t[1]*nr[1]+t[2]*nr[2])>=0?1:-1);}
                    var normal=new AsVec(nr[0],nr[1],nr[2]);
                    var linha=AsPoly.CreateFromVerticesAndFilletInformation(pts,rr,normal,false);
                    var barra=new PolyBeam(AlcaPura.Secao,linha,normal);barra.WriteToDb();
                    barra.Material=mat;barra.Note="ALÇA DA TAMPA - BARRA REDONDA 3/8\" (era a peça especial "+(e.Bloco==""?e.Handle:e.Bloco)+")";
                    using(var velha=DatabaseManager.Open(e.Id))velha?.DelFromDb();
                    formas.Add(new Dictionary<string,object>{["perfil"]="RB 3/8",["vao"]=Math.Round(g.Vao),["altura"]=Math.Round(g.Altura),["raio_dobra"]=Math.Round(g.Raios[1]),["desenvolvido"]=Math.Round(AlcaPura.Desenvolvido(g))});
                    feitas++;log.Add("alça "+e.Handle+(e.Bloco==""?"":" ("+e.Bloco+")")+" -> barra "+barra.Handle+" RB 3/8 "+mat+", vão "+g.Vao.ToString("0")+" x altura "+g.Altura.ToString("0")+", desenvolvido "+AlcaPura.Desenvolvido(g).ToString("0")+" mm");
                }
                da.Commit();
            }
            if(feitas>0)
            {
                // numera só o que está sem marca (marcas existentes preservadas), como as chapas PAGCH; depois salva (o Gerar exige o modelo salvo)
                using(var atual=Autodesk.AdvanceSteel.Services.EqualPartsParameters.GetCurrentParameters())
                using(var pr=new Autodesk.AdvanceSteel.Services.EqualPartsParameters(atual))
                {
                    pr.DetectSingleParts=true;pr.DetectMainParts=true;pr.AllowUsingPickFirstSelection=false;
                    pr.ShowWarningForTooManyObjects=false;pr.ShowWarningForPreventDuplication=false;pr.SetAsCurrent();
                }
                using(var da=new DocumentAccess(null,false))
                {
                    Autodesk.AdvanceSteel.Services.EqualParts.RunEqualPartsDetection(out var pp,out var sp,out var mp);
                    da.Commit();foreach(var r in new[]{pp,sp,mp})r?.Dispose();
                }
                if(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD"))!=0)AcApp.DocumentManager.MdiActiveDocument.Editor.Command("_.QSAVE");
                // forma das alças para a nota da folha de peças (o AS não cota o vão nem o raio da poliviga): <pasta do modelo>\<modelo>\alcas_tanque.json,
                // lido por Desenhista.NotaAlcas na nomeação das vistas nativas
                try
                {
                    string modelo=db.Filename,pasta=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(modelo),System.IO.Path.GetFileNameWithoutExtension(modelo));
                    System.IO.Directory.CreateDirectory(pasta);
                    var unicas=formas.GroupBy(f=>string.Join("|",f.Values)).Select(x=>x.First()).ToList();
                    System.IO.File.WriteAllText(System.IO.Path.Combine(pasta,"alcas_tanque.json"),System.Text.Json.JsonSerializer.Serialize(unicas),new System.Text.UTF8Encoding(false));
                }
                catch(Exception error){log.Add("AVISO: forma das alças não gravada para a nota da folha ("+error.Message+")");}
            }
            return (feitas>0?feitas+" alça(s) da tampa (peça especial) trocada(s) por barra redonda Ø3/8\" curvada: ":"Peças especiais não convertidas: ")+string.Join("; ",log)+".";
        }
    }
}
