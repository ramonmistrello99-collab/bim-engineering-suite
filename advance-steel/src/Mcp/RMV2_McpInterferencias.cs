// AS RM 2.0 (11/11/2026) - MCP: interferência entre peças (interferencias, só leitura). Na plataforma 1010 a mão-francesa entrava
// 26 mm na viga e só foi vista porque o usuário olhou o modelo; esta ferramenta acha isso sozinha, antes de emitir.
//
// API (provada no host em 11/11/2026, csharp_leitura, nada gravado):
//  - ModelerBody.GetUnderlyingModeler() devolve NULL nos corpos do AS 2027 -> não há IModeler.Intersect para usar;
//  - ModelerBody.Contains(ponto) funciona (20 µs) e INCLUI a superfície (peças que só encostam têm vértices "dentro" da outra);
//  - ModelerBody.IntersectWith(LineSeg3d) trata a aresta como reta infinita -> os pontos são filtrados para o trecho da aresta.
// Por isso o método é: (1) caixas dos corpos se sobrepõem; (2) SEMENTES = arestas de um corpo que furam o outro + vértices de um
// dentro do outro, só na sobreposição das caixas (sem semente = sem contato); (3) AMOSTRAGEM do volume: grade de pontos na caixa
// das sementes, ponto conta se está dentro dos DOIS corpos; um segundo nível na caixa dos acertos melhora o volume e a caixa.
// Encosto (solda, apoio) dá sementes mas volume ~0. Ensaio no modelo real (121 peças, 5 s): mão-francesa 419 x viga 3CF rente =
// nada; com o corte antigo simulado (z=2910) = 26 194 mm³, caixa z 2883,8..2910,0.
// Corpo só de StraightBeam e Plate (ler o corpo dos outros tipos já derrubou o AS - c00000fd); os demais são contados em
// "fora_da_conferencia". Todo FilerObject e todo ModelerBody é descartado aqui dentro.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AdvanceSteel.Modelling;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using AsGe=Autodesk.AdvanceSteel.Geometry;
using AsId=Autodesk.AdvanceSteel.CADLink.Database.ObjectId;
using Body=Autodesk.AdvanceSteel.Modeler.ModelerBody;
using Corpo=Autodesk.AdvanceSteel.Modeler.BodyContext.eBodyContext;
using Loc=Autodesk.AdvanceSteel.ConstructionTypes.AtomicElement.eAssemblyLocation;

namespace RMV1.Mcp
{
    static class McpInterferencias
    {
        sealed class Peca
        {
            public string Handle,Marca,Conjunto,Tipo;public double[] Cx;public Body Corpo;public List<AsGe.Point3d[]> Arestas;
        }
        static double R(double v,int casas=1)=>Math.Round(v,casas);

        /// <summary>Sobreposição de duas caixas [x0,y0,z0,x1,y1,z1]; null se alguma dimensão for menor que <paramref name="minimo"/>.</summary>
        internal static double[] Sobreposicao(double[] a,double[] b,double minimo)
        {
            var o=new[]{Math.Max(a[0],b[0]),Math.Max(a[1],b[1]),Math.Max(a[2],b[2]),Math.Min(a[3],b[3]),Math.Min(a[4],b[4]),Math.Min(a[5],b[5])};
            return o[3]-o[0]<minimo||o[4]-o[1]<minimo||o[5]-o[2]<minimo?null:o;
        }
        /// <summary>Divisão da caixa em células para a amostragem: célula com no máximo 1/8 do volume mínimo procurado (uma
        /// interferência do tamanho mínimo pega ~8 pontos), entre 400 e 8000 pontos, no máximo 60 por eixo.</summary>
        internal static (int nx,int ny,int nz) Grade(double ex,double ey,double ez,double volumeMinimo)
        {
            double vol=ex*ey*ez;
            double alvo=Math.Clamp(vol/(Math.Max(volumeMinimo,1)/8.0),400,8000),passo=Math.Pow(vol/alvo,1.0/3);
            int N(double e)=>Math.Clamp((int)Math.Ceiling(e/passo),1,60);
            return (N(ex),N(ey),N(ez));
        }
        static List<AsGe.Point3d[]> Arestas(Body b)
        {
            b.getBrepInfo(out AsGe.Point3d[] vs,out Body.FaceInfo[] fs);
            var vistos=new HashSet<long>();var l=new List<AsGe.Point3d[]>();
            foreach(var f in fs??Array.Empty<Body.FaceInfo>())
            {
                var contornos=new List<int[]>();if(f.OuterContour!=null)contornos.Add(f.OuterContour);if(f.InnerContours!=null)contornos.AddRange(f.InnerContours);
                foreach(var c in contornos)
                    for(int i=0;i<c.Length;i++)
                    {
                        int p=c[i],q=c[(i+1)%c.Length];if(p==q||p<0||q<0||p>=vs.Length||q>=vs.Length)continue;
                        long k=p<q?((long)p<<32)|(uint)q:((long)q<<32)|(uint)p;
                        if(vistos.Add(k))l.Add(new[]{vs[p],vs[q]});
                    }
            }
            return l;
        }
        /// <summary>Volume (aproximado) e caixa da parte comum de dois corpos; volume 0 = só encostam ou nem isso.</summary>
        static (double volume,double[] caixa,bool contato) Comum(Peca A,Peca B,double[] o,double volumeMinimo,ref long contas)
        {
            A.Arestas??=Arestas(A.Corpo);B.Arestas??=Arestas(B.Corpo);
            var s=new[]{double.MaxValue,double.MaxValue,double.MaxValue,double.MinValue,double.MinValue,double.MinValue};int ns=0;
            void Semente(AsGe.Point3d p)
            {
                if(p.x<o[0]-0.5||p.x>o[3]+0.5||p.y<o[1]-0.5||p.y>o[4]+0.5||p.z<o[2]-0.5||p.z>o[5]+0.5)return;
                ns++;s[0]=Math.Min(s[0],p.x);s[1]=Math.Min(s[1],p.y);s[2]=Math.Min(s[2],p.z);s[3]=Math.Max(s[3],p.x);s[4]=Math.Max(s[4],p.y);s[5]=Math.Max(s[5],p.z);
            }
            foreach(var (arestas,corpo) in new[]{(A.Arestas,B.Corpo),(B.Arestas,A.Corpo)})
                foreach(var e in arestas)
                {
                    // aresta inteira fora da sobreposição das caixas: não toca o outro corpo
                    if(Math.Max(e[0].x,e[1].x)<o[0]||Math.Min(e[0].x,e[1].x)>o[3]||Math.Max(e[0].y,e[1].y)<o[1]||Math.Min(e[0].y,e[1].y)>o[4]||Math.Max(e[0].z,e[1].z)<o[2]||Math.Min(e[0].z,e[1].z)>o[5])continue;
                    try
                    {
                        using var seg=new AsGe.LineSeg3d(e[0],e[1]);
                        if(corpo.IntersectWith(seg,out AsGe.Point3d[] ip)&&ip!=null)
                        {
                            double dx=e[1].x-e[0].x,dy=e[1].y-e[0].y,dz=e[1].z-e[0].z,l2=dx*dx+dy*dy+dz*dz;
                            foreach(var p in ip){double t=l2<1e-9?0:((p.x-e[0].x)*dx+(p.y-e[0].y)*dy+(p.z-e[0].z)*dz)/l2;if(t>=-1e-6&&t<=1+1e-6)Semente(p);}
                        }
                    }
                    catch{}
                    foreach(var v in e){contas++;if(corpo.Contains(v))Semente(v);}
                }
            if(ns==0)return (0,null,false);
            var r=new[]{Math.Max(o[0],s[0]-1),Math.Max(o[1],s[1]-1),Math.Max(o[2],s[2]-1),Math.Min(o[3],s[3]+1),Math.Min(o[4],s[4]+1),Math.Min(o[5],s[5]+1)};
            double vol=0;double[] caixa=null;
            for(int nivel=0;nivel<2;nivel++)
            {
                double ex=r[3]-r[0],ey=r[4]-r[1],ez=r[5]-r[2];if(ex<0.05||ey<0.05||ez<0.05){if(nivel==0)vol=0;break;}
                var (nx,ny,nz)=Grade(ex,ey,ez,volumeMinimo);double cx=ex/nx,cy=ey/ny,cz=ez/nz;int acertos=0;
                var h=new[]{double.MaxValue,double.MaxValue,double.MaxValue,double.MinValue,double.MinValue,double.MinValue};
                for(int i=0;i<nx;i++)for(int j=0;j<ny;j++)for(int k=0;k<nz;k++)
                {
                    var p=new AsGe.Point3d(r[0]+(i+0.5)*cx,r[1]+(j+0.5)*cy,r[2]+(k+0.5)*cz);
                    contas++;if(!A.Corpo.Contains(p))continue;contas++;if(!B.Corpo.Contains(p))continue;
                    acertos++;h[0]=Math.Min(h[0],p.x-cx/2);h[1]=Math.Min(h[1],p.y-cy/2);h[2]=Math.Min(h[2],p.z-cz/2);h[3]=Math.Max(h[3],p.x+cx/2);h[4]=Math.Max(h[4],p.y+cy/2);h[5]=Math.Max(h[5],p.z+cz/2);
                }
                if(acertos==0){if(nivel==0)vol=0;break;}
                vol=acertos*cx*cy*cz;caixa=h;r=h;
            }
            return (vol,caixa,true);
        }

        [Ferramenta("interferencias",EsperaMaximaS=180)]
        static object Interferencias(JsonElement a)
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument??throw new RecusaMcp("Nenhum documento aberto no AS.");
            if(!File.Exists(doc.Name))throw new RecusaMcp("O documento ativo não é um modelo salvo do AS.");
            double volMin=Math.Clamp(A.Num(a,"volume_min_mm3",500),1,1e9);
            double espMin=Math.Clamp(A.Num(a,"espessura_min_mm",1.0),0,1000);
            int limite=Math.Clamp(A.Int(a,"limite",60),1,1000);
            double tempoMax=Math.Clamp(A.Num(a,"tempo_max_s",90),5,900);
            var so=new HashSet<string>(A.Lista(a,"handles").Select(h=>h.Trim().TrimStart('#')),StringComparer.OrdinalIgnoreCase);
            var relogio=Stopwatch.StartNew();
            var pecas=new List<Peca>();var fora=new SortedDictionary<string,int>(StringComparer.Ordinal);var semCorpo=new List<string>();
            var achados=new List<(double vol,object item)>();int candidatos=0,contatos=0,finos=0;long contas=0;bool estourou=false;
            DatabaseManager.GetModelObjectIds(out AsId[] ids);
            // acesso que permite gravar (é com ele que o fluxo lê corpos - PAG_Geometria - e foi com ele o ensaio no host), terminado
            // SEMPRE com DiscardAllChanges; os corpos são descartados antes, ainda dentro do acesso
            using(var acesso=new DocumentAccess(null,false))
            {
                try
                {
                    // handles pedidos podem vir como handle da entidade AutoCAD: resolve para o handle do AS
                    if(so.Count>0)
                    {
                        var resolvidos=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach(string h in so){using var o=McpModelo.Abrir(h)??throw new RecusaMcp("Objeto "+h+" não encontrado no modelo ativo.");resolvidos.Add(o.Handle);}
                        so=resolvidos;
                    }
                    foreach(var id in ids)
                    {
                        using var o=DatabaseManager.Open(id);
                        if(o is not AtomicElement ae)continue;
                        string tipo=o.GetType().Name;
                        if(o is not StraightBeam&&o.GetType()!=typeof(Plate)){fora[tipo]=fora.TryGetValue(tipo,out int n)?n+1:1;continue;}
                        Body corpo=null;
                        try{corpo=ae.GetModeler(Corpo.kDetailed);}catch{}
                        var vs=corpo?.Vertices;
                        if(vs==null||vs.Length==0){try{corpo?.Dispose();}catch{}semCorpo.Add(o.Handle);continue;}
                        var p=new Peca{Handle=o.Handle,Tipo=tipo,Corpo=corpo,
                            Cx=new[]{vs.Min(v=>v.x),vs.Min(v=>v.y),vs.Min(v=>v.z),vs.Max(v=>v.x),vs.Max(v=>v.y),vs.Max(v=>v.z)}};
                        try{p.Marca=ae.GetSinglePartPositionNumber();}catch{}
                        try{p.Conjunto=ae.GetMainPartPositionNumber(Loc.kInShop);}catch{}
                        pecas.Add(p);
                    }
                    foreach(string h in so)if(!pecas.Any(p=>string.Equals(p.Handle,h,StringComparison.OrdinalIgnoreCase)))
                        throw new RecusaMcp("O objeto "+h+" não entra na conferência (só viga reta e chapa plana têm leitura de corpo).");
                    for(int i=0;i<pecas.Count&&!estourou;i++)
                        for(int j=i+1;j<pecas.Count;j++)
                        {
                            var A_=pecas[i];var B_=pecas[j];
                            if(so.Count>0&&!so.Contains(A_.Handle)&&!so.Contains(B_.Handle))continue;
                            var o=Sobreposicao(A_.Cx,B_.Cx,0.2);if(o==null)continue;
                            if(relogio.Elapsed.TotalSeconds>tempoMax){estourou=true;break;}
                            candidatos++;
                            var (vol,caixa,contato)=Comum(A_,B_,o,volMin,ref contas);
                            if(contato)contatos++;
                            if(caixa==null||vol<volMin)continue;
                            double esp=Math.Min(caixa[3]-caixa[0],Math.Min(caixa[4]-caixa[1],caixa[5]-caixa[2]));
                            if(esp<espMin){finos++;continue;}
                            achados.Add((vol,new{
                                a=new{handle=A_.Handle,marca=A_.Marca,conjunto=A_.Conjunto,tipo=A_.Tipo},
                                b=new{handle=B_.Handle,marca=B_.Marca,conjunto=B_.Conjunto,tipo=B_.Tipo},
                                volume_aprox_mm3=R(vol,0),
                                caixa_mm=new{min=new[]{R(caixa[0]),R(caixa[1]),R(caixa[2])},max=new[]{R(caixa[3]),R(caixa[4]),R(caixa[5])}},
                                dimensoes_mm=new[]{R(caixa[3]-caixa[0]),R(caixa[4]-caixa[1]),R(caixa[5]-caixa[2])}}));
                        }
                }
                finally
                {
                    foreach(var p in pecas)try{p.Corpo?.Dispose();}catch{}
                    try{acesso.DiscardAllChanges();}catch{}
                }
            }
            var ordenados=achados.OrderByDescending(x=>x.vol).ToList();
            return new{
                modelo=doc.Name,pecas_conferidas=pecas.Count,pares_com_caixas_sobrepostas=candidatos,pares_em_contato=contatos,
                interferencias=ordenados.Count,mostradas=Math.Min(limite,ordenados.Count),
                criterio=new{volume_min_mm3=volMin,espessura_min_mm=espMin,corpo="detalhado (com cortes e furos)"},
                pares=ordenados.Take(limite).Select(x=>x.item).ToList(),
                encostos_finos_ignorados=finos>0?finos:(int?)null,
                fora_da_conferencia=fora.Count>0?fora:null,sem_corpo=semCorpo.Count>0?semCorpo:null,
                incompleto=estourou?"parou em "+R(relogio.Elapsed.TotalSeconds,0)+" s (tempo_max_s): há pares não conferidos; repita com handles=[...] ou tempo_max_s maior":null,
                ms=relogio.ElapsedMilliseconds,pontos_testados=contas,
                como_ler="volume e caixa são APROXIMADOS (amostragem por pontos dentro dos dois sólidos); caixa em mm do modelo. Veja com imagem_do_modelo handles=[a,b]. "
                    +"espessura_min_mm tira o encosto de modelagem (chapa de piso 0,8 mm dentro da viga); use 0 para ver tudo. "
                    +"Peças curvas/poligonais, parafusos e soldas não entram (fora_da_conferencia)."};
        }
    }
}
