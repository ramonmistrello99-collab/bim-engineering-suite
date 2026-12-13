using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DerivedDocuments;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AdvanceSteel.Modelling;
using Autodesk.AdvanceSteel.Services;
using RMV1.Fluxos;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using AcDb=Autodesk.AutoCAD.DatabaseServices;
using AsId=Autodesk.AdvanceSteel.CADLink.Database.ObjectId;
using Loc=Autodesk.AdvanceSteel.ConstructionTypes.AtomicElement.eAssemblyLocation;

namespace RMV1
{
    /// <summary>Executa somente pedidos de emissão preparados. Sem COM, SendKeys, conexão SQL ou numeração.</summary>
    public static class EmissionHost
    {
        static readonly JsonSerializerOptions Json=new JsonSerializerOptions {WriteIndented=true};
        static void Need(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        static string S(JsonElement e,string name)=>e.GetProperty(name).GetString();
        static string Full(string path)=>Path.GetFullPath(path);
        static bool Same(string a,string b)=>string.Equals(Full(a),Full(b),StringComparison.OrdinalIgnoreCase);
        static bool Under(string path,string root)=>Full(path).StartsWith(Full(root).TrimEnd('\\','/')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
        static string GuidText(string text)=>Guid.Parse(text.Trim('{','}')).ToString("D");
        static string Sha(string path){using(var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();}
        static object Output(string path)=>new {path=Full(path),sha256=Sha(path),bytes=new FileInfo(path).Length};
        static JsonDocument Read(string path)
        {
            var document=JsonDocument.Parse(File.ReadAllText(path,Encoding.UTF8),new JsonDocumentOptions {MaxDepth=64});
            void Unique(JsonElement e)
            {
                if(e.ValueKind==JsonValueKind.Object){var seen=new HashSet<string>(StringComparer.Ordinal);foreach(var p in e.EnumerateObject()){Need(seen.Add(p.Name),"Chave JSON repetida.");Unique(p.Value);}}
                if(e.ValueKind==JsonValueKind.Array)foreach(var child in e.EnumerateArray())Unique(child);
            }
            try{Unique(document.RootElement);return document;}catch{document.Dispose();throw;}
        }
        static void Write(string path,object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));string temp=Path.Combine(Path.GetDirectoryName(path),".rmv1-"+Guid.NewGuid().ToString("N").Substring(0,8)+".tmp");
            try{File.WriteAllText(temp,JsonSerializer.Serialize(value,Json),new UTF8Encoding(false));File.Move(temp,path,true);}finally{if(File.Exists(temp))File.Delete(temp);}
        }
        static void Bound(JsonElement request)
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            Need(doc!=null&&File.Exists(doc.Name),"Abra e salve o modelo do escopo antes de emitir.");
            Need(Same(doc.Name,S(request,"modelPath"))&&GuidText(doc.Database.FingerprintGuid.ToString())==GuidText(S(request,"modelGuid")),"O pedido não pertence ao documento ativo.");
            Need(!FlowPolicy.UnsavedObjectChanges(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD"))),"Há alterações não salvas; salve e prepare uma emissão atual.");
            Need(Sha(doc.Name)==S(request,"sourceModelSha256"),"O modelo salvo mudou desde a preparação.");
        }
        static void Protect(JsonElement state)
        {
            foreach(var source in state.GetProperty("protectedSources").EnumerateArray())
                Need(File.Exists(S(source,"path"))&&Sha(S(source,"path"))==S(source,"sha256"),"Uma origem foi alterada durante a emissão: "+S(source,"path"));
            foreach(var sheet in state.GetProperty("sheets").EnumerateArray())
                Need(Sha(S(sheet,"nativeCopy"))==S(sheet,"sourceSha256"),"A cópia nativa protegida do pacote foi alterada.");
        }
        static object Coverage(JsonElement request)
        {
            var sheets=request.GetProperty("sheets").EnumerateArray().ToList();
            var all=sheets.Select(s=>new SheetRecord {File=Full(S(s,"sourceDwg")),Code=S(s,"code"),Kind=S(s,"kind")}).ToList();
            // folhas de planificação (FP): não são derivados nativos do AS; conferidas pela evidência própria (arquivo/código/hash/marcas PAGCH)
            // arranjo geral do tanque (DM, kind "montagem"): também não é detalhe nativo; evidência própria (arranjo.json)
            var records=all.Where(s=>s.Kind!=PlanificacaoPolicy.Kind&&s.Kind!=PlanificacaoPolicy.ArranjoKind).ToList();
            var gaSelected=sheets.Where(s=>S(s,"kind")==PlanificacaoPolicy.ArranjoKind).Select(s=>(File:Full(S(s,"sourceDwg")),Code:S(s,"code"),Sha256:S(s,"sourceSha256"))).ToList();
            ArranjoEvidencia ga=null;
            if(request.TryGetProperty("arranjoEvidence",out var gae)&&gae.ValueKind==JsonValueKind.Object)
            {
                Need(Sha(S(gae,"path"))==S(gae,"sha256").ToLowerInvariant(),"A evidência do arranjo geral mudou.");
                ga=JsonSerializer.Deserialize<ArranjoEvidencia>(File.ReadAllText(S(gae,"path")));
            }
            var gaIssues=PlanificacaoPolicy.ArranjoEmissionIssues(ga,gaSelected);Need(gaIssues.Count==0,string.Join("\n",gaIssues));
            var fpSelected=sheets.Where(s=>S(s,"kind")==PlanificacaoPolicy.Kind).Select(s=>(File:Full(S(s,"sourceDwg")),Code:S(s,"code"),Sha256:S(s,"sourceSha256"))).ToList();
            FpEvidence fp=null;
            if(request.TryGetProperty("planificacaoEvidence",out var fpe)&&fpe.ValueKind==JsonValueKind.Object)
            {
                Need(Sha(S(fpe,"path"))==S(fpe,"sha256").ToLowerInvariant(),"A evidência das folhas de planificação mudou.");
                fp=PlanificacaoPolicy.Load(S(fpe,"path"));
            }
            var fpIssues=PlanificacaoPolicy.EmissionIssues(fp,fpSelected);Need(fpIssues.Count==0,string.Join("\n",fpIssues));
            var selected=new HashSet<string>(records.Select(s=>s.File),StringComparer.OrdinalIgnoreCase);
            string model=S(request,"modelPath"),profilePath=S(request,"profileConfigPath");
            Need(Same(profilePath,FlowStore.ConfigPath(model))&&Sha(profilePath)==S(request,"profileConfigSha256"),"Configuração AS RM 1.1 alterada ou fora do modelo vinculado.");
            var project=FlowStore.Read(model);Need(project!=null&&project.ActiveProfile==S(request,"profile"),"Perfil AS RM 1.1 ativo diverge do pedido.");
            var native=NativeModel.Read();
            if(records.Count==0&&fp!=null&&FlowPolicy.NativeScopeEmpty(project.Active,native.Parts))return FpOnlyCoverage(request,sheets,project,fp,all);
            var plan=FlowPolicy.Plan(project,native.Parts,model,AcApp.DocumentManager.MdiActiveDocument.Database.FingerprintGuid.ToString());
            Need(plan.Blockers.Count==0,FlowPolicy.BlockerSummary(plan));
            var scope=request.GetProperty("scope");string mode=S(scope,"mode");
            var requestedHandles=scope.GetProperty("handles").EnumerateArray().Select(v=>v.GetString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Need(mode==(project.Active.WholeModel?"all_native":"handles")&&(mode=="all_native"||requestedHandles.SetEquals(project.Active.Handles)),"Escopo preparado diverge do perfil AS RM 1.1 atual.");
            Need(records.All(s=>plan.Jobs.Any(j=>j.Kind==s.Kind)),"Prancha selecionada pertence a grupo desligado ou sem peças elegíveis.");
            Need(plan.Jobs.All(j=>records.Any(s=>s.Kind==j.Kind)),"Há grupo habilitado sem pranchas na seleção de emissão.");
            FlowPolicy.CheckSheetCodes(all);FlowPolicy.CheckSheetLimit(project.Active,records);
            Need(all.Select(s=>s.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count()==all.Count,"Código de prancha repetido na seleção.");
            var valid=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // A-4 (29/10/2026, host): documentos derivados só dentro de UM acesso que permite gravar, terminado com DiscardAllChanges;
            // fora de acesso IsValidDetail derrubou o AS (Access Violation) e num acesso só de leitura a lista derrubou (eNotOpenForWrite).
            using(var access=new DocumentAccess(null,false))
            {
                var documents=Array.Empty<DerivedDocument>();
                try
                {
                    Need(KernelServices.IsNumberingUpToDate()!=0,FlowTextos.NumeracaoDesatualizada("emitir as pranchas"));
                    documents=KernelServices.GetDerivedDocumentsForDwg(DocumentManager.GetCurrentDocument().CurrentDatabase)??Array.Empty<DerivedDocument>();
                    foreach(var document in documents)
                    {
                        if(document.GetType()!=DerivedDocument.eDocType.kDetail)continue;
                        string file=Full(document.GetFullFileName());if(!selected.Contains(file))continue;
                        Need(!valid.Contains(file),"Registro nativo duplicado para a prancha: "+file);
                        Need(KernelServices.IsValidDetail(Array.Empty<string>(),document)==0,"Detalhe nativo desatualizado: "+file);
                        valid.Add(file);
                    }
                }
                finally{foreach(var d in documents)if(d is IDisposable dd)try{dd.Dispose();}catch{} access.DiscardAllChanges();}   // A-4: nunca pelo finalizador do GC
            }
            Need(valid.SetEquals(selected),"Há prancha selecionada fora do registro nativo deste modelo.");
            var details=FlowRunner.DrawingDetails(selected);
            var issues=FlowPolicy.CoverageIssues(plan,native.Parts,records,details);
            Need(issues.Count==0,string.Join("\n",issues));
            var lookup=native.Parts.ToDictionary(p=>p.Handle,StringComparer.OrdinalIgnoreCase);
            var groups=new List<object>();var expectedSingles=new HashSet<string>(StringComparer.Ordinal);var actualSingles=new HashSet<string>(StringComparer.Ordinal);
            foreach(var job in plan.Jobs)
            {
                string kind=job.Kind;
                bool single=RMV1.Fluxos.FlowPolicy.IsPartSheetKind(kind);
                var expected=job.Handles.Select(h=>single?lookup[h].Item:lookup[h].Assembly).ToHashSet(StringComparer.Ordinal);
                var files=records.Where(s=>s.Kind==kind).Select(s=>s.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var actual=details.Where(d=>files.Contains(d.File)).SelectMany(d=>single?d.SingleMarks:d.MainMarks).ToList();
                var distinct=actual.ToHashSet(StringComparer.Ordinal);
                if(single){expectedSingles.UnionWith(expected);actualSingles.UnionWith(distinct);}
                groups.Add(new {kind,expectedMarks=expected.OrderBy(x=>x,StringComparer.Ordinal).ToArray(),coveredMarks=distinct.OrderBy(x=>x,StringComparer.Ordinal).ToArray(),missingMarks=Array.Empty<string>()});
            }
            Need(groups.Count>0,"A emissão requer cobertura de peças/conjuntos; montagem isolada precisa de conferência própria.");
            if(fp!=null)
            {
                groups.Add(new {kind=PlanificacaoPolicy.Kind,expectedMarks=fp.ExpectedMarks.ToArray(),coveredMarks=PlanificacaoPolicy.Covered(fp).Where(m=>fp.ExpectedMarks.Contains(m)).ToArray(),missingMarks=Array.Empty<string>()});
                // marcas PAGCH (fora das DP) entram nos ITEM cobertos: autorizam os NC/DXF das chapas no pacote
                expectedSingles.UnionWith(fp.ExpectedMarks);actualSingles.UnionWith(fp.ExpectedMarks);
            }
            return new {contract="rmv1.emission.coverage",schemaVersion=1,modelPath=S(request,"modelPath"),modelGuid=S(request,"modelGuid"),
                modelSha256=S(request,"sourceModelSha256"),profile=S(request,"profile"),nativeDetailsCurrent=true,
                expectedItems=expectedSingles.OrderBy(x=>x,StringComparer.Ordinal).ToArray(),coveredItems=actualSingles.OrderBy(x=>x,StringComparer.Ordinal).ToArray(),
                missingItems=Array.Empty<string>(),groups,
                sheets=sheets.Select(s=>new {path=S(s,"sourceDwg"),sha256=S(s,"sourceSha256"),code=S(s,"code"),valid=true}).ToArray(),
                engineeringApproved=false,globalNumberingCalled=false,checkedAtUtc=DateTime.UtcNow.ToString("O")};
        }
        /// <summary>Emissão só com folhas de planificação (escopo sem chapas/vigas nativas): cobertura = marcas PAGCH da evidência FP.</summary>
        static object FpOnlyCoverage(JsonElement request,List<JsonElement> sheets,FlowProject project,FpEvidence fp,List<SheetRecord> all)
        {
            var scope=request.GetProperty("scope");string mode=S(scope,"mode");
            var requestedHandles=scope.GetProperty("handles").EnumerateArray().Select(v=>v.GetString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Need(mode==(project.Active.WholeModel?"all_native":"handles")&&(mode=="all_native"||requestedHandles.SetEquals(project.Active.Handles)),"Escopo preparado diverge do perfil AS RM 1.1 atual.");
            Need(all.Count>0&&all.All(s=>s.Kind==PlanificacaoPolicy.Kind),"Emissão só de planificação aceita apenas folhas FP.");
            FlowPolicy.CheckSheetCodes(all);
            using(var access=new DocumentAccess(null,true))Need(KernelServices.IsNumberingUpToDate()!=0,FlowTextos.NumeracaoDesatualizada("emitir as pranchas"));
            var marks=fp.ExpectedMarks.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            Need(marks.Length>0&&marks.All(m=>PlanificacaoPolicy.Covered(fp).Contains(m)),"Cobertura das chapas PAGCH incompleta nas folhas de planificação.");
            return new {contract="rmv1.emission.coverage",schemaVersion=1,modelPath=S(request,"modelPath"),modelGuid=S(request,"modelGuid"),
                modelSha256=S(request,"sourceModelSha256"),profile=S(request,"profile"),nativeDetailsCurrent=true,
                expectedItems=marks,coveredItems=marks,missingItems=Array.Empty<string>(),
                groups=new object[]{new {kind=PlanificacaoPolicy.Kind,expectedMarks=marks,coveredMarks=marks,missingMarks=Array.Empty<string>()}},
                sheets=sheets.Select(s=>new {path=S(s,"sourceDwg"),sha256=S(s,"sourceSha256"),code=S(s,"code"),valid=true}).ToArray(),
                planificacaoOnly=true,engineeringApproved=false,globalNumberingCalled=false,checkedAtUtc=DateTime.UtcNow.ToString("O")};
        }
        static object Materials(JsonElement request)
        {
            bool supplied=request.TryGetProperty("materialsEvidence",out var evidence)&&evidence.ValueKind==JsonValueKind.Object;
            Need(supplied,"A emissão exige a evidência de materiais ReadyForEmission do AS RM 1.1.");
            string path=S(evidence,"path");Need(Sha(path)==S(evidence,"sha256"),"A evidência de materiais mudou.");
            var package=JsonSerializer.Deserialize<RMV1.Materials.MaterialPackage>(File.ReadAllText(path));
            // a prova de materiais cobre só as pranchas nativas: as folhas FP não têm lista (isenção de BOM)
            var sheets=request.GetProperty("sheets").EnumerateArray().Where(s=>!PlanificacaoPolicy.IsBomExempt(S(s,"kind"))).Select(s=>new RMV1.Materials.MaterialSheet {
                File=S(s,"sourceDwg"),Code=S(s,"code"),Kind=S(s,"kind"),FileSha256=S(s,"sourceSha256")});
            Need(RMV1.Materials.MaterialsAdapter.VerifyForEmission(package,S(request,"profile"),S(request,"sourceModelSha256"),RMV1.Materials.MaterialsAdapter.ComputeSheetSetHash(sheets)),"Materiais incompletos, sem readback ou de outra revisão/seleção.");
            Need(Same(package.ModelPath,S(request,"modelPath")),"Materiais pertencem a outro caminho de modelo.");
            return new {path=Full(path),sha256=Sha(path),readyForEmission=true,readbackVerified=true,proofHash=package.ProofHash,readbackProofHash=package.ReadbackProofHash};
        }
        static void ValidateJob(JsonElement job,string run)
        {
            string command=S(job,"command"),method=S(job,"methodName");
            Need((command=="RMV1T_PUBLICAR"&&method=="Publicar")||(command=="RMV1T_DWG_AUTOCAD"&&method=="ExportarAutoCAD"),"Comando de emissão fora da whitelist.");
            Need(S(job,"typeName")=="RMV1.Base.Desenho.Desenhista","Tipo de executor inválido.");
            string spec=S(job,"specPath");Need(Under(spec,run)&&Sha(spec)==S(job,"specSha256"),"Spec de emissão alterada ou fora do run.");
            var arguments=job.GetProperty("arguments").EnumerateArray().Select(v=>v.GetString()).ToList();
            Need(arguments.Count==1&&Same(arguments[0],spec),"Argumentos de emissão inválidos.");
            Need(Under(S(job,"receiptPath"),run),"Recibo fora do run.");
            var allowed=job.GetProperty("allowedSourcePaths").EnumerateArray().Select(v=>Full(v.GetString())).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Need(allowed.Count>0&&allowed.All(p=>Under(p,Path.Combine(run,"working","native"))&&File.Exists(p)),"Fontes devem ser cópias próprias dentro do run.");
            var outputs=job.GetProperty("requiredOutputs").EnumerateArray().Select(v=>Full(v.GetString())).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Need(outputs.Count>0&&outputs.All(p=>Under(p,run)&&!allowed.Contains(p)),"Saídas inválidas ou sobrepostas às entradas.");
            using var doc=Read(spec);var root=doc.RootElement;
            if(command=="RMV1T_PUBLICAR")
            {
                var inputs=root.GetProperty("pranchas").EnumerateArray().Select(v=>Full(v.GetString())).ToList();
                Need(inputs.Count==allowed.Count&&inputs.Distinct(StringComparer.OrdinalIgnoreCase).Count()==inputs.Count&&allowed.SetEquals(inputs),"PDF inclui pranchas fora da seleção.");
                Need(outputs.Count==1&&outputs.Contains(Full(S(root,"pdf")))&&Under(S(root,"pdf"),Path.Combine(run,"working","published")),"Destino PDF fora do staging.");
            }
            else
            {
                var items=root.GetProperty("itens").EnumerateArray().ToList();
                Need(items.Count==allowed.Count&&allowed.SetEquals(items.Select(i=>Full(S(i,"origem"))))&&outputs.SetEquals(items.Select(i=>Full(S(i,"destino")))),"DWG inclui origens/destinos fora da seleção.");
                Need(items.All(i=>Under(S(i,"destino"),Path.Combine(run,"pacote","02 - DWG Pranchas","AutoCAD"))),"Destino AutoCAD fora da pasta autorizada.");
            }
        }
        static object DwgReadback(string file)
        {
            int entities=0,proxy=0,advance=0;
            using(var db=new AcDb.Database(false,true))
            {
                db.ReadDwgFile(file,AcDb.FileOpenMode.OpenForReadAndAllShare,true,"");
                using(var transaction=db.TransactionManager.StartOpenCloseTransaction())
                {
                    var blocks=(AcDb.BlockTable)transaction.GetObject(db.BlockTableId,AcDb.OpenMode.ForRead);
                    foreach(AcDb.ObjectId id in blocks)
                    {
                        var block=(AcDb.BlockTableRecord)transaction.GetObject(id,AcDb.OpenMode.ForRead);
                        foreach(AcDb.ObjectId objectId in block)
                        {
                            if(!(transaction.GetObject(objectId,AcDb.OpenMode.ForRead) is AcDb.Entity entity)||entity.IsErased)continue;
                            entities++;string name=entity.GetRXClass().Name;
                            if(entity is AcDb.ProxyEntity||name.IndexOf("Proxy",StringComparison.OrdinalIgnoreCase)>=0)proxy++;
                            if(name.StartsWith("Ast",StringComparison.OrdinalIgnoreCase)||entity.GetType().FullName.StartsWith("Autodesk.AdvanceSteel",StringComparison.Ordinal))advance++;
                        }
                    }
                }
            }
            Need(entities>0&&proxy==0&&advance==0,"DWG exportado ainda contém proxies/entidades AS ou está vazio: "+file);
            return new {path=Full(file),readable=true,proxyEntityCount=proxy,advanceSteelEntityCount=advance,entityCount=entities};
        }
        static void ExistingReceipt(JsonElement request,JsonElement job)
        {
            using var document=Read(S(job,"receiptPath"));var receipt=document.RootElement;
            Need(S(receipt,"contract")=="rmv1.emission.receipt"&&S(receipt,"requestId")==S(request,"requestId")&&S(receipt,"jobId")==S(job,"id")
                &&S(receipt,"status")=="success"&&S(receipt,"specSha256")==S(job,"specSha256"),"Recibo anterior falhou ou pertence a outro pedido; preparar novo run.");
            foreach(var output in receipt.GetProperty("outputs").EnumerateArray())Need(Sha(S(output,"path"))==S(output,"sha256"),"Saída de execução anterior foi alterada.");
        }
        public static string ExecuteRequest(string requestPath)
        {
            requestPath=Full(requestPath);using var document=Read(requestPath);var request=document.RootElement;
            Need(S(request,"contract")=="rmv1.emission.host-request"&&request.GetProperty("schemaVersion").GetInt32()==1,"Contrato de emissão desconhecido.");
            Need(!request.GetProperty("globalNumberingAllowed").GetBoolean()&&!request.GetProperty("fabricationGenerationAllowed").GetBoolean()
                &&!request.GetProperty("sourceSheetsMayBeModified").GetBoolean(),"Políticas do pedido não permitem esta rota de emissão.");
            string run=Full(S(request,"runDirectory"));
            Need(Under(requestPath,run)&&Same(requestPath,Path.Combine(run,"host-request.json")),"Pedido fora da pasta preparada.");
            using var stateDocument=Read(Path.Combine(run,"run.json"));var state=stateDocument.RootElement;
            Need(S(state,"hostRequestSha256")==Sha(requestPath)&&S(state,"requestId")==S(request,"requestId"),"Pedido/manifesto de emissão alterado.");
            var jobs=request.GetProperty("jobs").EnumerateArray().ToList();Need(jobs.Count==2&&jobs.Select(j=>S(j,"id")).SequenceEqual(new[]{"pdf","dwg"}),"Ordem/tipo dos jobs não corresponde ao pipeline AS RM 1.1.");
            foreach(var job in jobs)ValidateJob(job,run);
            Bound(request);Protect(state);var materialsValidation=Materials(request);
            string journal=Path.Combine(run,"host-execution-journal.json"),resultPath=Path.Combine(run,"host-result.json");
            if(File.Exists(journal)){using var old=Read(journal);Need(S(old.RootElement,"status")=="success","Execução anterior inconclusiva; preparar novo run após revisar os resultados.");}
            using(var docLock=AcApp.DocumentManager.MdiActiveDocument.LockDocument())
            {
                try
                {
                    var coverage=Coverage(request);string coveragePath=S(request,"coveragePath"),coverageReceipt=S(request,"coverageReceiptPath");
                    Need(Under(coveragePath,run)&&Under(coverageReceipt,run),"Cobertura fora da pasta preparada.");
                    Write(coveragePath,coverage);Write(coverageReceipt,new {contract="rmv1.emission.coverage.receipt",schemaVersion=1,requestId=S(request,"requestId"),status="success",coveragePath,coverageSha256=Sha(coveragePath)});
                    Write(journal,new {status="RUNNING",requestId=S(request,"requestId"),modelPath=S(request,"modelPath"),startedAtUtc=DateTime.UtcNow.ToString("O")});
                    foreach(var job in jobs)
                    {
                        Bound(request);Protect(state);
                        string receiptPath=S(job,"receiptPath");
                        if(File.Exists(receiptPath)){ExistingReceipt(request,job);continue;}
                        try
                        {
                            string output=S(job,"command")=="RMV1T_PUBLICAR"
                                ?RMV1.Base.Desenho.Desenhista.Publicar(S(job,"specPath"))
                                :RMV1.Base.Desenho.Desenhista.ExportarAutoCAD(S(job,"specPath"));
                            string logPath=S(job,"specPath")+".log";
                            string log=File.Exists(logPath)?File.ReadAllText(logPath,Encoding.UTF8):output;
                            Need(!Regex.IsMatch(log??"",@"\bERRO\b|\bEXCEPTION\b",RegexOptions.IgnoreCase),"O exportador registrou erro: "+log);
                            var paths=job.GetProperty("requiredOutputs").EnumerateArray().Select(v=>v.GetString()).ToList();
                            // o exportador abre a cópia e salva por cima (CloseAndSave): com ISAVEBAK o AutoCAD deixa <código>.bak ao lado do DWG
                            // puro - arquivo alheio ao pacote. Só o .bak de cada saída exigida, dentro do run, é removido.
                            foreach(string p in paths.Where(x=>Path.GetExtension(x).Equals(".dwg",StringComparison.OrdinalIgnoreCase)))
                            {string bak=Path.ChangeExtension(p,".bak");if(Under(bak,run)&&File.Exists(bak))File.Delete(bak);}
                            Need(paths.All(p=>File.Exists(p)&&new FileInfo(p).Length>128),"O exportador não gerou todas as saídas.");
                            var dwg=paths.Where(p=>Path.GetExtension(p).Equals(".dwg",StringComparison.OrdinalIgnoreCase)).Select(DwgReadback).ToArray();
                            Bound(request);Protect(state);
                            Write(receiptPath,new {contract="rmv1.emission.receipt",schemaVersion=1,requestId=S(request,"requestId"),jobId=S(job,"id"),
                                modelPath=S(request,"modelPath"),modelGuid=S(request,"modelGuid"),sourceModelSha256=S(request,"sourceModelSha256"),specSha256=S(job,"specSha256"),
                                status="success",outputs=paths.Select(Output).ToArray(),dwgValidation=dwg,materialsValidation,finishedAtUtc=DateTime.UtcNow.ToString("O")});
                        }
                        catch(Exception ex)
                        {
                            Write(receiptPath,new {contract="rmv1.emission.receipt",schemaVersion=1,requestId=S(request,"requestId"),jobId=S(job,"id"),
                                modelPath=S(request,"modelPath"),modelGuid=S(request,"modelGuid"),specSha256=S(job,"specSha256"),status="failed",error=ex.ToString()});throw;
                        }
                    }
                    Bound(request);Protect(state);Write(journal,new {status="success",requestId=S(request,"requestId"),finishedAtUtc=DateTime.UtcNow.ToString("O")});
                    Write(resultPath,new {status="NATIVE_OUTPUTS_VERIFIED_PENDING_OFFLINE_FINALIZATION",runDirectory=run,requestId=S(request,"requestId"),globalNumberingCalled=false,fabricationGenerated=false,sourceFilesUnchanged=true});
                    return resultPath;
                }
                catch(Exception ex)
                {
                    Write(journal,new {status="failed",requestId=S(request,"requestId"),error=ex.ToString()});
                    Write(resultPath,new {status="BLOCKED_NATIVE_EMISSION",runDirectory=run,error=ex.ToString(),fabricationReleased=false});throw;
                }
            }
        }
        static string RuntimeRoot()
        {
            string here=Path.GetDirectoryName(typeof(EmissionHost).Assembly.Location);
            // pacote instalado (Contents) ou bin\ da pasta RMV1 (pasta Plugins portátil): sem caminho absoluto de máquina
            foreach(string candidate in new[]{here,Path.GetFullPath(Path.Combine(here,".."))})
                if(File.Exists(Path.Combine(candidate,"scripts","emissao_rmv1.py"))&&File.Exists(Path.Combine(candidate,"dependencias.json")))return candidate;
            throw new InvalidOperationException("Scripts/dependências AS RM 1.1 não encontrados ao lado do plugin.");
        }
        static string Python(string root,string explicitPath)
        {
            if(!string.IsNullOrWhiteSpace(explicitPath)){Need(File.Exists(explicitPath),"Python explícito não encontrado.");return Full(explicitPath);}
            using var document=Read(Path.Combine(root,"dependencias.json"));string path=S(document.RootElement,"pythonExecutable");
            if(!Path.IsPathRooted(path))path=Path.GetFullPath(Path.Combine(root,path));   // relativo à pasta do dependencias.json
            Need(File.Exists(path)&&Path.GetFileName(path).Equals("python.exe",StringComparison.OrdinalIgnoreCase),"Python configurado não encontrado.");return Full(path);
        }
        static string RunPython(string python,string script,params string[] args)
        {
            var start=new ProcessStartInfo(python){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            start.ArgumentList.Add("-I");start.ArgumentList.Add("-X");start.ArgumentList.Add("utf8");start.ArgumentList.Add(script);
            foreach(string arg in args)start.ArgumentList.Add(arg);
            using var process=Process.Start(start);var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
            if(!process.WaitForExit(60000)){process.Kill(true);throw new TimeoutException("A etapa Python excedeu 60 s; revisar a pasta de emissão criada.");}
            string output=stdout.GetAwaiter().GetResult(),error=stderr.GetAwaiter().GetResult();
            Need(process.ExitCode==0,"A etapa offline não concluiu. "+output+" "+error);return output;
        }
        public static string Execute(string configPath,string pythonPath=null)
        {
            string root=RuntimeRoot(),python=Python(root,pythonPath),script=Path.Combine(root,"scripts","emissao_rmv1.py");
            RunPython(python,script,"verificar-dependencias");
            string prepared=RunPython(python,script,"preparar","--config",Full(configPath));
            using var response=JsonDocument.Parse(prepared);string run=S(response.RootElement,"runDirectory");
            ExecuteRequest(Path.Combine(run,"host-request.json"));
            RunPython(python,script,"finalizar","--run",run);
            return Path.Combine(run,"relatorio-emissao.json");
        }
    }
}
