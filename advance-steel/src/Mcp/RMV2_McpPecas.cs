// AS RM 2.0 (11/11/2026) - MCP: corte de ponta de viga por um plano (cortar_peca). É o que foi feito à mão, com C# livre, nas
// quatro mãos-francesas da plataforma 1010 (o topo entrava 26 mm na viga; passou a plano horizontal rente por baixo dela):
// BeamShortening.Set(ponto, normal, ponta). Aqui vira ferramenta com o mesmo cuidado de então: mede antes, aplica, mede depois e
// confere pelos vértices do corpo que a ponta ficou NO plano; simular=true faz tudo isso e desfaz (nada gravado).
// Provado no host (csharp_leitura, tudo desfeito): o sentido da normal não muda o resultado; ponta sem corte aceita
// AddFeature(new BeamShortening(ponta,0)) + Set (viga 1029: 1339,98 -> 1289,98 mm com o plano 50 mm antes do fim).
// Todo FilerObject é descartado ANTES de gravar ou desfazer o acesso (regra A-4 da API do AS).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AdvanceSteel.Modelling;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using AsGe=Autodesk.AdvanceSteel.Geometry;
using Corpo=Autodesk.AdvanceSteel.Modeler.BodyContext.eBodyContext;

namespace RMV1.Mcp
{
    static class McpPecas
    {
        static double R(double v,int casas=1)=>Math.Round(v,casas);
        static double[] Vetor(JsonElement a,string nome)
        {
            if(a.ValueKind!=JsonValueKind.Object||!a.TryGetProperty(nome,out var v)||v.ValueKind!=JsonValueKind.Array||v.GetArrayLength()!=3)
                throw new RecusaMcp("Informe '"+nome+"' como [x, y, z] em mm, coordenadas do mundo.");
            var r=new double[3];int i=0;
            foreach(var x in v.EnumerateArray()){if(!x.TryGetDouble(out r[i])||double.IsNaN(r[i])||double.IsInfinity(r[i]))throw new RecusaMcp("'"+nome+"' tem valor que não é número.");i++;}
            return r;
        }
        sealed class Medida{public double[] Min,Max;public double Comprimento,Volume;}
        static Medida Medir(Beam b)
        {
            var e=b.GeomExtents;
            return new Medida{Min=new[]{R(e.MinPoint.x),R(e.MinPoint.y),R(e.MinPoint.z)},Max=new[]{R(e.MaxPoint.x),R(e.MaxPoint.y),R(e.MaxPoint.z)},
                Comprimento=R(b.GetLength()),Volume=R(b.Volume,0)};
        }
        static object Sai(Medida m)=>new{extensao_mm=new{min=m.Min,max=m.Max},comprimento_mm=m.Comprimento,volume_mm3=m.Volume};

        [Ferramenta("cortar_peca",Escrita=true,PodeSemSalvar=true,EsperaMaximaS=120)]
        static object CortarPeca(JsonElement a)
        {
            string h=A.Texto(a,"handle");
            string ponta=(A.Texto(a,"ponta")??"").Trim().ToLowerInvariant();
            if(ponta!="ini"&&ponta!="fim")throw new RecusaMcp("Informe 'ponta': \"ini\" ou \"fim\" (veja inicio/fim em objeto).");
            var lado=ponta=="ini"?Beam.eEnd.kStart:Beam.eEnd.kEnd;
            var p=Vetor(a,"ponto");var n=Vetor(a,"normal");
            double nn=Math.Sqrt(n[0]*n[0]+n[1]*n[1]+n[2]*n[2]);
            if(nn<1e-9)throw new RecusaMcp("'normal' não pode ser o vetor nulo.");
            n=new[]{n[0]/nn,n[1]/nn,n[2]/nn};
            bool simular=A.Bool(a,"simular",false);
            // gravar: o arquivo salvo é o ponto de volta (a mesma regra das outras escritas); simular roda com o modelo como estiver
            if(!simular)Guardas.ModeloSalvo();
            var doc=AcApp.DocumentManager.MdiActiveDocument??throw new RecusaMcp("Nenhum documento aberto no AS.");
            using var acesso=new DocumentAccess(null,false);
            using var tr=doc.Database.TransactionManager.StartTransaction();
            bool fechado=false;
            try
            {
                string handleAs,marca="",tipo,falha=null;Medida antes,depois;object conferencia;bool ok=true,criado=false;
                using(var o=McpModelo.Abrir(h)??throw new RecusaMcp("Objeto "+h+" não encontrado no modelo ativo (handle do AS ou da entidade AutoCAD)."))
                {
                    var b=o as Beam??throw new RecusaMcp("O objeto "+h+" é "+o.GetType().Name+": cortar_peca só vale para vigas/perfis.");
                    handleAs=o.Handle;tipo=o.GetType().Name;
                    try{marca=b.GetSinglePartPositionNumber();}catch{}
                    antes=Medir(b);
                    var cortes=new List<string>();BeamShortening corte=null;
                    try
                    {
                        foreach(var id in b.GetFeatures(false))
                        {
                            var f=DatabaseManager.Open(id);
                            if(f is BeamShortening sh&&sh.End==lado){cortes.Add(f.Handle);if(corte==null){corte=sh;continue;}}
                            f?.Dispose();
                        }
                        if(cortes.Count>1)throw new RecusaMcp("A ponta \""+ponta+"\" da peça "+h+" tem "+cortes.Count+" cortes ("+string.Join(", ",cortes)+"); não sei qual trocar. Nada foi alterado.");
                        if(corte==null){corte=new BeamShortening(lado,0);b.AddFeature(corte);criado=true;}
                        corte.Set(new AsGe.Point3d(p[0],p[1],p[2]),new AsGe.Vector3d(n[0],n[1],n[2]),lado);
                    }
                    finally{try{corte?.Dispose();}catch{}}
                    depois=Medir(b);
                    // conferência pelos vértices do corpo (só viga reta: é o tipo com leitura de corpo segura): a ponta tem de estar NO plano
                    // e a peça inteira de um lado só dele
                    if(b is StraightBeam)
                    {
                        using var corpo=b.GetModeler(Corpo.kDetailed);
                        var vs=corpo?.Vertices??Array.Empty<AsGe.Point3d>();
                        double dmin=double.MaxValue,dmax=double.MinValue;int noPlano=0;
                        foreach(var v in vs){double d=(v.x-p[0])*n[0]+(v.y-p[1])*n[1]+(v.z-p[2])*n[2];dmin=Math.Min(dmin,d);dmax=Math.Max(dmax,d);if(Math.Abs(d)<0.05)noPlano++;}
                        bool umLado=vs.Length>0&&(dmin>-0.05||dmax<0.05);
                        ok=vs.Length>0&&noPlano>=3&&umLado;
                        if(!ok)falha=vs.Length==0?"o AS não devolveu o corpo da peça depois do corte"
                            :noPlano<3?"depois do corte só "+noPlano+" vértice(s) da peça ficaram no plano (o plano não corta esta ponta? ponta trocada?)"
                            :"a peça ficou dos dois lados do plano (de "+R(dmin)+" a "+R(dmax)+" mm): outro recurso da peça passa do corte";
                        conferencia=new{vertices=vs.Length,vertices_no_plano=noPlano,de_um_lado_so=umLado,
                            distancia_min_mm=vs.Length>0?R(dmin,2):(double?)null,distancia_max_mm=vs.Length>0?R(dmax,2):(double?)null};
                    }
                    else conferencia=new{nao_conferido="peça curva/poligonal: sem leitura de corpo; confira com objeto e imagem_do_modelo"};
                }
                // daqui para baixo nenhum objeto do AS está aberto
                if(!ok&&!simular)throw new RecusaMcp("Corte NÃO gravado na peça "+h+" ("+marca+"): "+falha+". Rode com simular=true para ver antes/depois.");
                bool gravado=false;
                if(simular){tr.Abort();acesso.DiscardAllChanges();fechado=true;}
                else
                {
                    tr.Commit();acesso.Commit();fechado=true;gravado=true;
                    McpHost.Registrar("cortar_peca",handleAs+" ("+marca+") ponta "+ponta+": comprimento "+antes.Comprimento.ToString(CultureInfo.InvariantCulture)+" -> "+depois.Comprimento.ToString(CultureInfo.InvariantCulture)+" mm",true,0,"escrita");
                }
                bool mudou=Math.Abs(depois.Volume-antes.Volume)>=1||Math.Abs(depois.Comprimento-antes.Comprimento)>=0.05;
                return new{handle=handleAs,marca,tipo,ponta,simulado=simular,gravado,corte_criado=criado,
                    plano=new{ponto=new[]{R(p[0],2),R(p[1],2),R(p[2],2)},normal=new[]{R(n[0],5),R(n[1],5),R(n[2],5)}},
                    antes=Sai(antes),depois=Sai(depois),
                    variacao=new{comprimento_mm=R(depois.Comprimento-antes.Comprimento),volume_mm3=R(depois.Volume-antes.Volume,0)},
                    sem_mudanca=mudou?(bool?)null:true,conferencia,problema=ok?null:falha,
                    proximo=simular?"nada foi gravado; repita com simular=false para gravar (exige o modelo salvo)"
                        :"salve o modelo; a geometria mudou: as folhas e o NC desta marca ficaram desatualizados (fluxo_executar etapa=refazer); confira um desenho de CONJUNTO ou imagem_do_modelo e rode interferencias"};
            }
            catch
            {
                if(!fechado){try{tr.Abort();}catch{}try{acesso.DiscardAllChanges();}catch{}}
                throw;
            }
        }
    }
}
