// AS RM 2.0 - MCP: ferramentas de LEITURA do modelo e das folhas. Reaproveitam o inventário do fluxo (Runtime.Inventory: mesmas
// massas da lista de materiais) e seguem as regras A-4 da API do AS: todo FilerObject aberto é descartado dentro do DocumentAccess;
// documentos derivados só dentro de UM acesso que permite gravar, terminado com DiscardAllChanges (ver RMV1_Runtime.Pranchas.cs).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DerivedDocuments;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AdvanceSteel.Modelling;
using Autodesk.AdvanceSteel.Services;
using RMV1.Fluxos;
using RMV1.Materials;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using AcDb=Autodesk.AutoCAD.DatabaseServices;
using AsId=Autodesk.AdvanceSteel.CADLink.Database.ObjectId;
using AsDocs=Autodesk.AdvanceSteel.DocumentManagement.DocumentManager;
using Loc=Autodesk.AdvanceSteel.ConstructionTypes.AtomicElement.eAssemblyLocation;

namespace RMV1.Mcp
{
    static class McpModelo
    {
        static double R(double v,int casas=1)=>Math.Round(v,casas);
        static double? R(double? v,int casas=1)=>v.HasValue?Math.Round(v.Value,casas):null;
        static string Doc()=>AcApp.DocumentManager.MdiActiveDocument?.Name??"";

        // ------------------------------------------------------------ estado
        [Ferramenta("estado",Contexto=Contexto.Livre,DuranteJob=true,EsperaMaximaS=30)]
        static object Estado(JsonElement a)
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            string modelo=doc?.Name??"";bool existe=File.Exists(modelo);
            bool? salvo=null;try{if(doc!=null)salvo=existe&&!FlowPolicy.UnsavedObjectChanges(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD")));}catch{}
            string perfil=null,perfilErro=null;try{if(existe)perfil=FlowStore.Read(modelo)?.ActiveProfile;}catch(Exception ex){perfilErro=ex.Message;}
            string sha=null;if(existe&&A.Bool(a,"sha",false))sha=Runtime.Hash(modelo).ToLowerInvariant();
            var abertos=new List<string>();foreach(Autodesk.AutoCAD.ApplicationServices.Document d in AcApp.DocumentManager)abertos.Add(d.Name);
            int insunits=-1;try{insunits=Convert.ToInt32(AcApp.GetSystemVariable("INSUNITS"));}catch{}
            return new{
                plugin=new{versao=Release.Version,dll=Path.GetFileName(typeof(McpHost).Assembly.Location),protocolo=McpHost.Protocolo,pid=Environment.ProcessId},
                modelo=new{arquivo=modelo,existe,salvo,guid=doc?.Database.FingerprintGuid.ToString(),sha256=sha,unidades=insunits==4?"mm":insunits.ToString(),
                    modificado=existe?File.GetLastWriteTime(modelo):(DateTime?)null,perfil,perfilErro,configuracao=existe&&File.Exists(FlowStore.ConfigPath(modelo))?FlowStore.ConfigPath(modelo):null},
                as_livre=doc!=null&&doc.Editor.IsQuiescent&&string.IsNullOrEmpty(doc.CommandInProgress),
                comando=doc?.CommandInProgress,
                job=new{ativo=PlatformExecutor.IsBusy,diario=PlatformExecutor.Journal},
                documentos_abertos=abertos,
                mcp=new{atendidos=McpHost.Atendidos,falhas=McpHost.Falhas,na_fila=McpHost.NaFila,clientes=McpHost.Clientes,auditoria=McpHost.Auditoria}};
        }

        // ------------------------------------------------------------ inventário
        static List<MaterialInstance> Inventario(out List<string> desenvolvidas)
        {
            if(!File.Exists(Doc()))throw new RecusaMcp("O documento ativo não é um modelo salvo do AS.");
            return Runtime.Inventory(out desenvolvidas);
        }
        static object Peca(MaterialInstance p)=>new{
            handle=p.Handle,tipo=p.Kind,marca=p.Item,conjunto=p.AssemblyMark,principal=p.MainPart,handle_principal=p.MainHandle,
            perfil=string.IsNullOrEmpty(p.NativeProfile)?null:p.NativeProfile,nome=p.NativeName,material=p.Material,
            comprimento_mm=R(p.LengthMm),largura_mm=R(p.WidthMm),espessura_mm=R(p.ThicknessMm,2),massa_kg=R(p.UnitMassKg,2),
            curva=p.Curved?true:(bool?)null,conferencia_massa=p.MassCheck};

        [Ferramenta("resumo_modelo")]
        static object ResumoModelo(JsonElement a)
        {
            var inv=Inventario(out var desenvolvidas);
            double massa=inv.Where(p=>p.UnitMassKg.HasValue).Sum(p=>p.UnitMassKg.Value);
            var perfis=inv.Where(p=>!string.IsNullOrEmpty(p.NativeProfile)).GroupBy(p=>p.NativeProfile)
                .Select(g=>new{perfil=g.Key,qtd=g.Count(),comprimento_total_m=R(g.Sum(p=>p.LengthMm??0)/1000.0,2),massa_kg=R(g.Sum(p=>p.UnitMassKg??0)),curvas=g.Count(p=>p.Curved)})
                .OrderByDescending(x=>x.massa_kg).ToList();
            var chapas=inv.Where(p=>p.Kind!="viga"&&p.ThicknessMm.HasValue).GroupBy(p=>Math.Round(p.ThicknessMm.Value,2))
                .Select(g=>new{espessura_mm=g.Key,qtd=g.Count(),massa_kg=R(g.Sum(p=>p.UnitMassKg??0))}).OrderBy(x=>x.espessura_mm).ToList();
            var materiais=inv.GroupBy(p=>p.Material??"(sem material)").Select(g=>new{material=g.Key,qtd=g.Count(),massa_kg=R(g.Sum(p=>p.UnitMassKg??0))}).OrderByDescending(x=>x.massa_kg).ToList();
            // objetos que não são peças de fabricação (parafusos, soldas, eixos, câmeras...): contagem por tipo, sem abrir geometria
            var tipos=new SortedDictionary<string,int>(StringComparer.Ordinal);
            var parafusos=new Dictionary<string,(int padroes,int qtd)>(StringComparer.Ordinal);   // chave: norma, classe, diâmetro, comprimento, local
            DatabaseManager.GetModelObjectIds(out AsId[] ids);
            using(var acesso=new DocumentAccess(null,true))
                foreach(var id in ids)
                {
                    using var o=DatabaseManager.Open(id);
                    if(o==null)continue;
                    string t=o.GetType().Name;tipos[t]=tipos.TryGetValue(t,out int n)?n+1:1;
                    if(o is BoltPattern bp)
                    {
                        string chave=t;int qtd=0;
                        try{qtd=bp.NumberOfScrews;}catch{}
                        if(o is ScrewBoltPattern sb){try{chave=sb.Standard+" "+sb.Grade+" Ø"+R(sb.ScrewDiameter,1).ToString(CultureInfo.InvariantCulture)+" x "+R(sb.ScrewLength,0).ToString(CultureInfo.InvariantCulture)+" ("+(sb.AssemblyLocation==Loc.kOnSite?"campo":"oficina")+")";}catch{}}
                        (int padroes,int qtd) atual=parafusos.TryGetValue(chave,out var v)?v:(0,0);parafusos[chave]=(atual.padroes+1,atual.qtd+qtd);
                    }
                }
            var alertas=new List<string>();
            int semMarca=inv.Count(p=>string.IsNullOrWhiteSpace(p.Item));if(semMarca>0)alertas.Add(semMarca+" peça(s) sem marca de peça (rode a numeração).");
            int semConj=inv.Count(p=>string.IsNullOrWhiteSpace(p.AssemblyMark));if(semConj>0)alertas.Add(semConj+" peça(s) sem marca de conjunto.");
            int semMassa=inv.Count(p=>!p.UnitMassKg.HasValue);if(semMassa>0)alertas.Add(semMassa+" peça(s) sem massa confiável (ver listar_pecas com sem_massa=true).");
            int semMaterial=inv.Count(p=>string.IsNullOrWhiteSpace(p.Material));if(semMaterial>0)alertas.Add(semMaterial+" peça(s) sem material.");
            return new{
                modelo=Doc(),
                pecas=new{total=inv.Count,chapas=inv.Count(p=>p.Kind!="viga"),vigas=inv.Count(p=>p.Kind=="viga"),chapas_caldeiraria=desenvolvidas.Count,
                    conjuntos=inv.Select(p=>p.AssemblyMark).Where(m=>!string.IsNullOrWhiteSpace(m)).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                    marcas_de_peca=inv.Select(p=>p.Item).Where(m=>!string.IsNullOrWhiteSpace(m)).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                    massa_total_kg=R(massa),sem_marca=semMarca,sem_massa=semMassa},
                perfis,chapas,materiais,
                parafusos=parafusos.Select(kv=>new{descricao=kv.Key,padroes=kv.Value.padroes,quantidade=kv.Value.qtd}).OrderByDescending(x=>x.quantidade).ToList(),
                objetos_por_tipo=tipos,alertas};
        }

        [Ferramenta("listar_pecas")]
        static object ListarPecas(JsonElement a)
        {
            var inv=Inventario(out _);
            IEnumerable<MaterialInstance> q=inv;
            string tipo=A.Texto(a,"tipo"),perfil=A.Texto(a,"perfil"),material=A.Texto(a,"material"),marca=A.Texto(a,"marca"),conjunto=A.Texto(a,"conjunto");
            var handles=new HashSet<string>(A.Lista(a,"handles"),StringComparer.OrdinalIgnoreCase);
            if(!string.IsNullOrWhiteSpace(tipo))q=q.Where(p=>string.Equals(p.Kind,tipo,StringComparison.OrdinalIgnoreCase));
            if(!string.IsNullOrWhiteSpace(perfil))q=q.Where(p=>(p.NativeProfile??"").Contains(perfil,StringComparison.OrdinalIgnoreCase)||(p.NativeName??"").Contains(perfil,StringComparison.OrdinalIgnoreCase));
            if(!string.IsNullOrWhiteSpace(material))q=q.Where(p=>(p.Material??"").Contains(material,StringComparison.OrdinalIgnoreCase));
            if(!string.IsNullOrWhiteSpace(marca))q=q.Where(p=>string.Equals(p.Item,marca,StringComparison.OrdinalIgnoreCase));
            if(!string.IsNullOrWhiteSpace(conjunto))q=q.Where(p=>string.Equals(p.AssemblyMark,conjunto,StringComparison.OrdinalIgnoreCase));
            if(handles.Count>0)q=q.Where(p=>handles.Contains(p.Handle));
            if(A.Bool(a,"sem_marca",false))q=q.Where(p=>string.IsNullOrWhiteSpace(p.Item));
            if(A.Bool(a,"sem_massa",false))q=q.Where(p=>!p.UnitMassKg.HasValue);
            if(A.Bool(a,"principais",false))q=q.Where(p=>p.MainPart);
            var lista=q.OrderBy(p=>p.AssemblyMark,StringComparer.OrdinalIgnoreCase).ThenBy(p=>p.MainPart?0:1).ThenBy(p=>p.Item,StringComparer.OrdinalIgnoreCase).ToList();
            int inicio=Math.Max(0,A.Int(a,"inicio",0)),limite=Math.Clamp(A.Int(a,"limite",200),1,2000);
            return new{total_no_modelo=inv.Count,encontradas=lista.Count,inicio,limite,
                pecas=lista.Skip(inicio).Take(limite).Select(Peca).ToList(),
                continua=inicio+limite<lista.Count?"use inicio="+(inicio+limite):null};
        }

        [Ferramenta("conjuntos")]
        static object Conjuntos(JsonElement a)
        {
            var inv=Inventario(out _);string so=A.Texto(a,"conjunto");
            var grupos=inv.GroupBy(p=>string.IsNullOrWhiteSpace(p.AssemblyMark)?"(sem conjunto)":p.AssemblyMark,StringComparer.OrdinalIgnoreCase)
                .Where(g=>string.IsNullOrWhiteSpace(so)||string.Equals(g.Key,so,StringComparison.OrdinalIgnoreCase))
                .OrderBy(g=>g.Key,StringComparer.OrdinalIgnoreCase)
                .Select(g=>{
                    var principal=g.FirstOrDefault(p=>p.MainPart);
                    return new{conjunto=g.Key,principal=principal==null?null:Peca(principal),pecas=g.Count(),massa_kg=R(g.Sum(p=>p.UnitMassKg??0)),
                        itens=g.GroupBy(p=>p.Item??"").Select(i=>new{marca=i.Key,qtd=i.Count(),descricao=i.First().NativeProfile is string s&&s.Length>0?s:i.First().NativeName,
                            massa_unit_kg=R(i.First().UnitMassKg,2)}).OrderBy(i=>i.marca,StringComparer.OrdinalIgnoreCase).ToList()};
                }).ToList();
            int limite=Math.Clamp(A.Int(a,"limite",300),1,3000);
            return new{total=grupos.Count,conjuntos=grupos.Take(limite).ToList(),continua=grupos.Count>limite?"use conjunto=<marca> para ver um só":null};
        }

        // ------------------------------------------------------------ um objeto
        /// <summary>Handle do AS ou da entidade AutoCAD (a entidade costuma ser o handle do AS + 1, mas não sempre: peça copiada).</summary>
        internal static FilerObject Abrir(string h)
        {
            h=(h??"").Trim().TrimStart('#');
            if(h.Length==0)throw new RecusaMcp("Informe o handle.");
            FilerObject fo=null;
            try{fo=FilerObject.GetFilerObjectByHandle(h);}catch{}
            if(fo!=null)return fo;
            try
            {
                var db=AcApp.DocumentManager.MdiActiveDocument.Database;
                if(db.TryGetObjectId(new AcDb.Handle(Convert.ToInt64(h,16)),out var acId)&&!acId.IsNull)
                {
                    var fid=DatabaseManager.GetFilerObjectId(new AsId(acId.OldIdPtr),false);
                    if(fid!=null&&!fid.IsNull())return DatabaseManager.Open(fid);
                }
            }
            catch{}
            return null;
        }
        static object P3(Autodesk.AdvanceSteel.Geometry.Point3d p)=>p==null?null:new[]{R(p.x),R(p.y),R(p.z)};
        static T Ler<T>(Func<T> f,Dictionary<string,string> erros,string nome){try{return f();}catch(Exception ex){erros[nome]=ex.Message;return default;}}

        [Ferramenta("objeto")]
        static object Objeto(JsonElement a)
        {
            string h=A.Texto(a,"handle");
            using var acesso=new DocumentAccess(null,true);
            using var o=Abrir(h)??throw new RecusaMcp("Objeto "+h+" não encontrado no modelo ativo (handle do AS ou da entidade AutoCAD).");
            var erros=new Dictionary<string,string>();
            var r=new Dictionary<string,object>{["handle_as"]=o.Handle,["tipo"]=o.GetType().Name,["camada"]=Ler(()=>o.Layer,erros,"camada")};
            var tipos=new List<string>();for(var t=o.GetType();t!=null&&t!=typeof(object);t=t.BaseType)tipos.Add(t.Name);r["heranca"]=tipos;
            if(o is ConstructionElement ce)
            {
                r["funcao"]=Ler(()=>ce.Role,erros,"funcao");
                var ext=Ler(()=>ce.GeomExtents,erros,"extensao");
                if(ext!=null)r["extensao_mm"]=new{min=P3(ext.MinPoint),max=P3(ext.MaxPoint)};
            }
            if(o is AtomicElement ae)
            {
                r["material"]=Ler(()=>ae.Material,erros,"material");r["revestimento"]=Ler(()=>ae.Coating,erros,"revestimento");
                r["marca_peca"]=Ler(()=>ae.GetSinglePartPositionNumber(),erros,"marca_peca");
                r["marca_conjunto_oficina"]=Ler(()=>ae.GetMainPartPositionNumber(Loc.kInShop),erros,"marca_conjunto");
                r["marca_conjunto_campo"]=Ler(()=>ae.GetMainPartPositionNumber(Loc.kOnSite),erros,"marca_conjunto_campo");
                r["prefixos"]=new{peca=Ler(()=>ae.SinglePartPrefix,erros,"prefixo"),conjunto=Ler(()=>ae.MainPartPrefix,erros,"prefixo_conj")};
                r["principal"]=Ler(()=>ae.IsMainPart,erros,"principal");r["anexada"]=Ler(()=>ae.IsAttachedPart,erros,"anexada");
                r["denominacao"]=Ler(()=>ae.Denotation,erros,"denominacao");r["nota"]=Ler(()=>ae.Note,erros,"nota");r["item"]=Ler(()=>ae.ItemNumber,erros,"item");
                r["conjunto_texto"]=Ler(()=>ae.Assembly,erros,"conjunto_texto");
                r["furos"]=Ler(()=>ae.NumberOfHoles,erros,"furos");r["features"]=Ler(()=>ae.NumFeatures(),erros,"features");
                r["volume_mm3"]=Ler(()=>R(ae.Volume,0),erros,"volume");r["densidade_bruta"]=Ler(()=>ae.SpecificGravity,erros,"densidade");
                var attrs=new Dictionary<string,string>();for(int i=0;i<=10;i++){try{var v=ae.GetUserAttribute(i);if(!string.IsNullOrEmpty(v))attrs[i.ToString()]=v;}catch{}}
                if(attrs.Count>0)r["atributos_usuario"]=attrs;
                var ligados=new List<object>();
                foreach(var local in new[]{Loc.kInShop,Loc.kOnSite})
                {
                    try
                    {
                        ae.GetConnectedObjects(out IEnumerable<AsId> lig,local);
                        foreach(var id in lig??Enumerable.Empty<AsId>()){using var c=DatabaseManager.Open(id);if(c!=null&&c.Handle!=o.Handle)ligados.Add(new{handle=c.Handle,tipo=c.GetType().Name,local=local==Loc.kInShop?"oficina":"campo"});}
                    }
                    catch(Exception ex){erros["ligados_"+local]=ex.Message;}
                }
                r["ligados"]=ligados;
            }
            if(o is Beam b)
            {
                r["perfil"]=new{tipo=Ler(()=>b.ProfSectionType,erros,"perfil_tipo"),nome=Ler(()=>b.ProfSectionName,erros,"perfil_nome"),espelhado=Ler(()=>b.IsCrossSectionMirrored,erros,"espelhado")};
                r["comprimento_mm"]=Ler(()=>R(b.GetLength()),erros,"comprimento");r["comprimento_sistema_mm"]=Ler(()=>R(b.SysLength),erros,"comprimento_sis");
                r["inicio"]=Ler(()=>P3(b.GetPointAtStart()),erros,"inicio");r["fim"]=Ler(()=>P3(b.GetPointAtEnd()),erros,"fim");
                r["rotacao_graus"]=Ler(()=>R(b.Angle,3),erros,"rotacao");r["eixo_referencia"]=Ler(()=>b.RefAxis.ToString(),erros,"eixo_ref");
                r["peso_por_metro_bruto"]=Ler(()=>b.GetWeightPerMeter(),erros,"peso_m");r["curva"]=b is BentBeamBase||b is PolyBeam;
                r["area_pintura_bruta"]=Ler(()=>b.GetPaintArea(),erros,"pintura");
            }
            if(o is PlateBase pl)
            {
                r["espessura_mm"]=Ler(()=>R(pl.Thickness,2),erros,"espessura");
                double c=0,l=0;try{pl.GetPhysLengthAndWidth(out c,out l);r["dimensoes_mm"]=new{comprimento=R(c),largura=R(l)};}catch(Exception ex){erros["dimensoes"]=ex.Message;}
                r["retangular"]=Ler(()=>pl.IsRectangular(),erros,"retangular");r["area_bruta"]=Ler(()=>pl.GetArea(),erros,"area");
                r["normal"]=Ler(()=>{var n=pl.PlateNormal;return new[]{R(n.x,4),R(n.y,4),R(n.z,4)};},erros,"normal");
                r["dobrada"]=o is FoldedPlate;
            }
            if(o is BoltPattern bp)
            {
                r["quantidade"]=Ler(()=>bp.NumberOfScrews,erros,"quantidade");
                if(o is ScrewBoltPattern sb)r["parafuso"]=new{norma=Ler(()=>sb.Standard,erros,"norma"),classe=Ler(()=>sb.Grade,erros,"classe"),diametro_mm=Ler(()=>sb.ScrewDiameter,erros,"diametro"),
                    comprimento_mm=Ler(()=>sb.ScrewLength,erros,"comprimento_paraf"),local=Ler(()=>sb.AssemblyLocation==Loc.kOnSite?"campo":"oficina",erros,"local"),folga_furo_mm=Ler(()=>sb.HoleTolerance,erros,"folga")};
            }
            if(erros.Count>0)r["nao_lidos"]=erros;
            return r;
        }

        // ------------------------------------------------------------ folhas (documentos derivados)
        [Ferramenta("folhas")]
        static object Folhas(JsonElement a)
        {
            if(!File.Exists(Doc()))throw new RecusaMcp("O documento ativo não é um modelo salvo do AS.");
            var lista=new List<(string arquivo,bool existe,int valido)>();bool numeracaoEmDia=true;
            using(var acesso=new DocumentAccess(null,false))
            {
                var docs=KernelServices.GetDerivedDocumentsForDwg(AsDocs.GetCurrentDocument().CurrentDatabase)??Array.Empty<DerivedDocument>();
                try
                {
                    foreach(var d in docs)
                    {
                        if(d.GetType()!=DerivedDocument.eDocType.kDetail)continue;
                        string f=Path.GetFullPath(d.GetFullFileName());bool existe=File.Exists(f);
                        int valido=existe?KernelServices.IsValidDetail(Array.Empty<string>(),d):-1;
                        if(!lista.Any(x=>x.arquivo.Equals(f,StringComparison.OrdinalIgnoreCase)))lista.Add((f,existe,valido));
                    }
                    numeracaoEmDia=KernelServices.IsNumberingUpToDate()!=0;
                }
                finally{foreach(var d in docs)if(d is IDisposable dd)try{dd.Dispose();}catch{} acesso.DiscardAllChanges();}
            }
            var detalhes=FlowRunner.DrawingDetails(lista.Where(x=>x.existe).Select(x=>x.arquivo));
            var folhas=lista.OrderBy(x=>x.arquivo,StringComparer.OrdinalIgnoreCase).Select(x=>new{
                arquivo=x.arquivo,codigo=SafeCode(x.arquivo),existe=x.existe,atualizada=x.valido==0,modificada=x.existe?File.GetLastWriteTime(x.arquivo):(DateTime?)null,
                detalhes=detalhes.Where(d=>d.File.Equals(x.arquivo,StringComparison.OrdinalIgnoreCase)).Select(d=>new{titulo=d.Title,tipo=d.Type,escala=d.Scale,
                    conjuntos=d.MainMarks,pecas=d.SingleMarks}).ToList()}).ToList();
            return new{modelo=Doc(),numeracao_em_dia=numeracaoEmDia,total=folhas.Count,desatualizadas=folhas.Count(f=>f.existe&&!f.atualizada),folhas};
        }
        static string SafeCode(string f){try{return Runtime.DrawingCode(f);}catch{return Path.GetFileNameWithoutExtension(f);}}

        // ------------------------------------------------------------ fluxo (leituras que já existiam na API antiga)
        [Ferramenta("fluxo_plano")]
        static object FluxoPlano(JsonElement a)=>Runtime.Plan(FlowRunner.Current());
        [Ferramenta("fluxo_verificar",EsperaMaximaS=300)]
        static object FluxoVerificar(JsonElement a)=>Runtime.Verify();
        // 08/11/2026 (ensaio do fluxo pelo MCP): só lê o diário do job; Livre = responde mesmo com o AS ocupado pelos comandos do job.
        [Ferramenta("fluxo_job",Contexto=Contexto.Livre,DuranteJob=true,EsperaMaximaS=30)]
        static object FluxoJob(JsonElement a)=>PlatformJob.Status();
    }
}
