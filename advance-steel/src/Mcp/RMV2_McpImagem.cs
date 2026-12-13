// AS RM 2.0 - MCP: imagem do MODELO desenhada fora da tela (GraphicsSystem: dispositivo off-screen + vista própria).
// Não muda a vista, o zoom nem o estilo visual do usuário; não seleciona nada. A imagem volta em PNG para a IA olhar.
// (Imagens das FOLHAS saem dos PDFs, no servidor MCP: imagem_da_folha.)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.Json;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsSystem;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using AcDb=Autodesk.AutoCAD.DatabaseServices;
using Gi=Autodesk.AutoCAD.GraphicsInterface;
using AsId=Autodesk.AdvanceSteel.CADLink.Database.ObjectId;

namespace RMV1.Mcp
{
    static class McpImagem
    {
        static readonly Dictionary<string,(Vector3d dir,Vector3d up)> Vistas=new(StringComparer.OrdinalIgnoreCase)
        {
            ["iso_se"]=(new Vector3d(1,-1,1),Vector3d.ZAxis),["iso_sw"]=(new Vector3d(-1,-1,1),Vector3d.ZAxis),
            ["iso_ne"]=(new Vector3d(1,1,1),Vector3d.ZAxis),["iso_nw"]=(new Vector3d(-1,1,1),Vector3d.ZAxis),
            ["topo"]=(Vector3d.ZAxis,Vector3d.YAxis),["fundo"]=(-Vector3d.ZAxis,Vector3d.YAxis),
            ["frente"]=(-Vector3d.YAxis,Vector3d.ZAxis),["tras"]=(Vector3d.YAxis,Vector3d.ZAxis),
            ["direita"]=(Vector3d.XAxis,Vector3d.ZAxis),["esquerda"]=(-Vector3d.XAxis,Vector3d.ZAxis),
        };
        static readonly Dictionary<string,Gi.VisualStyleType> Estilos=new(StringComparer.OrdinalIgnoreCase)
        {
            ["sombreado_arestas"]=Gi.VisualStyleType.ShadedWithEdges,["sombreado"]=Gi.VisualStyleType.Shaded,
            ["conceitual"]=Gi.VisualStyleType.Conceptual,["arame"]=Gi.VisualStyleType.Wireframe3D,["oculto"]=Gi.VisualStyleType.Hidden,
        };

        [Ferramenta("imagem_do_modelo",EsperaMaximaS=120)]
        static object ImagemDoModelo(JsonElement a)
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument??throw new RecusaMcp("Nenhum documento aberto.");
            string vista=A.Texto(a,"vista","iso_se");if(!Vistas.TryGetValue(vista,out var v))throw new RecusaMcp("vista deve ser: "+string.Join(", ",Vistas.Keys));
            string estilo=A.Texto(a,"estilo","sombreado_arestas");if(!Estilos.TryGetValue(estilo,out var tipoEstilo))throw new RecusaMcp("estilo deve ser: "+string.Join(", ",Estilos.Keys));
            int w=Math.Clamp(A.Int(a,"largura",1600),200,3000),h=Math.Clamp(A.Int(a,"altura",1000),200,3000);
            double margem=Math.Clamp(A.Num(a,"margem",0.05),0,1);
            var pedidos=A.Lista(a,"handles");
            var db=doc.Database;
            using var trava=doc.LockDocument();
            using var tr=db.TransactionManager.StartTransaction();
            var ms=(AcDb.BlockTableRecord)tr.GetObject(AcDb.SymbolUtilityServices.GetBlockModelSpaceId(db),AcDb.OpenMode.ForRead);
            var ents=new List<AcDb.Entity>();var faltando=new HashSet<string>(pedidos.Select(x=>x.Trim().TrimStart('#').ToUpperInvariant()));
            var noEnquadramento=new List<AcDb.Entity>();int auxiliares=0;
            // 07/11/2026 (ensaio no host, Plataforma_e15): câmeras, pontos, planos de trabalho e níveis do AS ficavam a até 40 m da
            // estrutura e a imagem saía minúscula. Sem 'handles': desenha só peças (AtomicElement: vigas, chapas, parafusos, soldas),
            // eixos e entidades comuns do AutoCAD; enquadra pelas PEÇAS (as entidades comuns só se não houver peça).
            using(var acesso=new DocumentAccess(null,true))
            foreach(AcDb.ObjectId id in ms)
            {
                if(tr.GetObject(id,AcDb.OpenMode.ForRead) is not AcDb.Entity e||e.IsErased||!e.Visible)continue;
                FilerObject fo=null;
                try{var fid=DatabaseManager.GetFilerObjectId(new AsId(id.OldIdPtr),false);if(fid!=null&&!fid.IsNull())fo=DatabaseManager.Open(fid);}catch{}
                using(fo)
                {
                    bool peca=fo is Autodesk.AdvanceSteel.ConstructionTypes.AtomicElement;
                    bool auxiliar=fo!=null&&!peca&&!fo.GetType().Name.Contains("Grid");
                    if(pedidos.Count==0)
                    {
                        if(auxiliar){auxiliares++;continue;}
                        ents.Add(e);if(peca)noEnquadramento.Add(e);
                        continue;
                    }
                    // pedido por handle da entidade ou do AS (o do inventário/listar_pecas)
                    if(faltando.Remove(e.Handle.ToString().ToUpperInvariant())||(fo?.Handle!=null&&faltando.Remove(fo.Handle.ToUpperInvariant()))){ents.Add(e);noEnquadramento.Add(e);}
                }
            }
            if(ents.Count==0)throw new RecusaMcp(pedidos.Count>0?"Nenhum dos handles pedidos foi achado no espaço do modelo.":"O espaço do modelo está vazio.");
            if(noEnquadramento.Count==0)noEnquadramento=ents;
            // extensão do que vai na imagem
            AcDb.Extents3d? ext=null;
            foreach(var e in noEnquadramento){try{var g=e.GeometricExtents;if(ext==null)ext=g;else{var x=ext.Value;x.AddExtents(g);ext=x;}}catch{}}
            if(ext==null)throw new RecusaMcp("Os objetos não têm extensão geométrica legível.");
            var mn=ext.Value.MinPoint;var mx=ext.Value.MaxPoint;
            var centro=mn+(mx-mn)*0.5;double diag=Math.Max((mx-mn).Length,1.0);
            var dir=v.dir.GetNormal();
            byte[] png;
            using(var kd=new KernelDescriptor())
            {
                kd.addRequirement(KernelDescriptor.Drawing3D);
                var gsm=doc.GraphicsManager;
                var gk=Manager.AcquireGraphicsKernel(kd);
                try
                {
                    using var dev=gsm.CreateAutoCADOffScreenDevice(gk);
                    dev.OnSize(new Size(w,h));dev.DeviceRenderType=RendererType.Default;dev.BackgroundColor=Color.White;
                    using var modelo=gsm.CreateAutoCADModel(gk);
                    using var view=new View();
                    dev.Add(view);dev.Update();
                    view.VisualStyle=new Gi.VisualStyle(tipoEstilo);
                    foreach(var e in ents)view.Add(e,modelo);
                    view.SetView(centro+dir*diag*2,centro,v.up,diag,diag*h/w,Projection.Parallel);
                    var folga=(mx-mn)*margem;
                    view.ZoomExtents(mn-folga,mx+folga);
                    dev.Update();
                    using var bmp=view.GetSnapshot(new Rectangle(0,0,w,h));
                    using var mem=new MemoryStream();bmp.Save(mem,ImageFormat.Png);png=mem.ToArray();
                    view.EraseAll();dev.Erase(view);
                }
                finally{Manager.ReleaseGraphicsKernel(gk);}
            }
            tr.Abort();
            return new{_imagem=new{dados=Convert.ToBase64String(png),mime="image/png"},vista,estilo,largura=w,altura=h,objetos=ents.Count,
                enquadrado_por=noEnquadramento.Count,auxiliares_ocultos=auxiliares>0?auxiliares:(int?)null,
                nao_achados=faltando.Count>0?faltando.ToList():null,
                extensao_mm=new{min=new[]{Math.Round(mn.X),Math.Round(mn.Y),Math.Round(mn.Z)},max=new[]{Math.Round(mx.X),Math.Round(mx.Y),Math.Round(mx.Z)}}};
        }
    }
}
