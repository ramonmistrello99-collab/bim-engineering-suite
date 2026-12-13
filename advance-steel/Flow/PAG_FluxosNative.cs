using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AdvanceSteel.DerivedDocuments;
using Autodesk.AdvanceSteel.Modelling;
using Autodesk.AdvanceSteel.Services;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Windows;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;
using AcDb = Autodesk.AutoCAD.DatabaseServices;
using AsId = Autodesk.AdvanceSteel.CADLink.Database.ObjectId;
using Loc = Autodesk.AdvanceSteel.ConstructionTypes.AtomicElement.eAssemblyLocation;

[assembly: CommandClass(typeof(RMV1.Fluxos.FlowCommands))]
namespace RMV1.Fluxos
{
    public static class FlowStore
    {
        public static string Root => Path.Combine(Path.GetDirectoryName(typeof(FlowStore).Assembly.Location), "Flow");
        public static readonly JsonSerializerOptions Json = new JsonSerializerOptions { WriteIndented = true };
        public static string Model => AcApp.DocumentManager.MdiActiveDocument?.Name ?? "";
        public static string ConfigPath(string model) => model + ".rmv1.fluxo.json";
        public static string Output(string model, string profile) => Path.Combine(Path.GetDirectoryName(model), "Automacao_RMV1", Path.GetFileNameWithoutExtension(model), profile);
        public static FlowProject Read(string model)
        {
            string path = ConfigPath(model);
            return File.Exists(path) ? JsonSerializer.Deserialize<FlowProject>(File.ReadAllText(path, Encoding.UTF8)) : null;
        }
        public static void Write(string path, object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json), new UTF8Encoding(false));
            try { File.Move(tmp, path, true); } finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
        public static void Save(FlowProject project)
        {
            string path = ConfigPath(project.ModelPath);
            if (File.Exists(path)) File.Copy(path, path + ".bak-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"));
            Write(path, project);
        }
    }
    sealed class NativeModel
    {
        public readonly List<FlowPart> Parts = new List<FlowPart>();
        public readonly Dictionary<string, AsId> Ids = new Dictionary<string, AsId>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string,int> ExcludedTypes = new Dictionary<string,int>();
        // PlateBase também é a base de fundações de concreto. Aceitar somente classes de fabricação metálica.
        static bool FabricationPart(FilerObject obj) => obj is Beam || obj is Plate || obj is FoldedPlate;
        static string F(double value) => Math.Round(value, 3).ToString("0.000", CultureInfo.InvariantCulture);
        static double Distance(Autodesk.AdvanceSteel.Geometry.Point3d a, Autodesk.AdvanceSteel.Geometry.Point3d b)
            => Math.Sqrt(Math.Pow(a.x-b.x,2)+Math.Pow(a.y-b.y,2)+Math.Pow(a.z-b.z,2));
        /// <summary>Menor retângulo (passo de 3 graus, no plano da chapa) que cerca o contorno: (lado maior, lado menor) em mm. (0,0) se o contorno é degenerado.</summary>
        static (double L, double W) PlateFootprint(Autodesk.AdvanceSteel.Geometry.Point3d[] c)
        {
            var P = c.Select(q => new[] { q.x, q.y, q.z }).ToArray();
            double[] Sub(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
            double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
            double[] Cross(double[] a, double[] b) => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
            double Norm(double[] a) => Math.Sqrt(Dot(a, a));
            var u = Sub(P[1], P[0]); double nu = Norm(u); if (nu < 1e-9) return (0, 0);
            u = new[] { u[0] / nu, u[1] / nu, u[2] / nu };
            double[] n = null;
            for (int k = 2; k < P.Length && n == null; k++) { var cr = Cross(u, Sub(P[k], P[0])); double nc = Norm(cr); if (nc > 1e-6 * nu) n = new[] { cr[0] / nc, cr[1] / nc, cr[2] / nc }; }
            if (n == null) return (0, 0);
            var v = Cross(n, u);
            var xs = P.Select(q => Dot(Sub(q, P[0]), u)).ToArray(); var ys = P.Select(q => Dot(Sub(q, P[0]), v)).ToArray();
            double best = double.MaxValue, bl = 0, bw = 0;
            for (int deg = 0; deg < 90; deg += 3)
            {
                double t = deg * Math.PI / 180, ct = Math.Cos(t), st = Math.Sin(t), x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
                for (int i = 0; i < xs.Length; i++) { double rx = xs[i] * ct + ys[i] * st, ry = -xs[i] * st + ys[i] * ct; x0 = Math.Min(x0, rx); x1 = Math.Max(x1, rx); y0 = Math.Min(y0, ry); y1 = Math.Max(y1, ry); }
                double w = x1 - x0, h = y1 - y0;
                if (w * h < best) { best = w * h; bl = Math.Max(w, h); bw = Math.Min(w, h); }
            }
            return (bl, bw);
        }
        public static NativeModel Read()
        {
            var result = new NativeModel(); var links = new Dictionary<string, List<string>>();
            DatabaseManager.GetModelObjectIds(out AsId[] ids);
            using (var access = new DocumentAccess(null, true))
            {
                foreach (var id in ids)
                {
                    // 29/10/2026 (A-4): todo objeto aberto aqui é descartado ao fim da volta, dentro do DocumentAccess; nunca
                    // fica para o finalizador do GC (que fecharia o objeto nativo durante o DocumentAccess seguinte).
                    using var aberto = DatabaseManager.Open(id);
                    var ae = aberto as AtomicElement;
                    if (!FabricationPart(ae))
                    {
                        if(ae is PlateBase){string type=ae.GetType().Name;result.ExcludedTypes[type]=result.ExcludedTypes.TryGetValue(type,out int n)?n+1:1;}
                        continue;
                    }
                    var part = new FlowPart { Handle = ae.Handle, Kind = ae is Beam ? "viga" : "chapa", Role = ae.Role,
                        Item = ae.GetSinglePartPositionNumber(), Assembly = ae.GetMainPartPositionNumber(Loc.kInShop), MainPart = ae.IsMainPart, Material = ae.Material };
                    string shape;
                    try { part.Nome = ae is Beam nb ? FlowPolicy.NomeSecao(nb.ProfSectionName) : "CHAPA " + F(((PlateBase)ae).Thickness) + " mm"; } catch { }   // item 19: nome para as mensagens
                    if (ae is Beam beam)
                    {
                        shape = beam.GetType().Name + "|" + beam.ProfSectionName + "|" + F(Distance(beam.GetPointAtStart(), beam.GetPointAtEnd()));
                        try   // tamanho do detalhe para decidir folha única (RMV1_FolhaUnica.cs); falha = desconhecido = não junta
                        {
                            double chord = Distance(beam.GetPointAtStart(), beam.GetPointAtEnd());
                            bool curved = beam is BentBeamBase || beam is PolyBeam;
                            part.FootprintCurved = curved;
                            part.FootprintLength = curved ? Math.Max(chord, beam.GetLength() / Math.PI) : chord;
                        }
                        catch { }
                    }
                    else
                    {
                        var plate = (PlateBase)ae; plate.GetBaseContourPolygon(0, out Autodesk.AdvanceSteel.Geometry.Point3d[] contour);
                        if (contour == null || contour.Length < 3) throw new InvalidOperationException("Chapa " + part.Handle + ": contorno não legível.");
                        // Triagem invariável por posição/rotação. Não substitui a comparação nativa de peças/furos.
                        var distances = new List<double>();
                        for (int i=0;i<contour.Length;i++) for(int j=i+1;j<contour.Length;j++) distances.Add(Distance(contour[i],contour[j]));
                        shape = plate.GetType().Name + "|" + F(plate.Thickness) + "|" + string.Join(",",distances.OrderBy(x=>x).Select(F));
                        try { var (fl, fw) = PlateFootprint(contour); part.FootprintLength = fl; part.FootprintWidth = fw; } catch { }
                    }
                    part.Signature = FlowPolicy.Hash(shape + "|" + part.Material);
                    ae.GetConnectedObjects(out IEnumerable<AsId> connected, Loc.kInShop);
                    var handles = new List<string>();
                    foreach (var link in connected ?? Enumerable.Empty<AsId>())
                    {
                        using var child = DatabaseManager.Open(link);
                        if (FabricationPart(child) && child is AtomicElement member)
                            handles.Add(member.Handle);
                    }
                    links[part.Handle] = handles.Distinct(StringComparer.OrdinalIgnoreCase).Where(h=>h!=part.Handle).ToList();
                    part.HasConnections = links[part.Handle].Count > 0;
                    result.Parts.Add(part); result.Ids.Add(part.Handle, id);
                }
            }
            FlowPolicy.ResolveShopTopology(result.Parts,links);
            return result;
        }
        public static List<string> Selection(bool expandAssemblies)
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            var picked = doc.Editor.SelectImplied();
            if (picked.Status != PromptStatus.OK || picked.Value.Count == 0)
                picked = doc.Editor.GetSelection(new PromptSelectionOptions { MessageForAdding = "\nSelecione as chapas e vigas do equipamento/lote: " });
            if (picked.Status != PromptStatus.OK) return null;
            var handles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);int ignored=0;
            using (var access = new DocumentAccess(null, true))
                foreach (var id in picked.Value.GetObjectIds())
                {
                    FilerObject aberto;
                    try{var native = DatabaseManager.GetFilerObjectId(new AsId(id.OldIdPtr), false);aberto=DatabaseManager.Open(native);}
                    catch{ignored++;continue;}
                    using var obj=aberto;   // descartado ao fim da volta (A-4)
                    if (!FabricationPart(obj)){ignored++;continue;}
                    handles.Add(obj.Handle);
                    if(expandAssemblies&&obj is AtomicElement ae)
                    {
                        ae.GetConnectedObjects(out IEnumerable<AsId> attached,Loc.kInShop);

                        foreach(var childId in attached??Enumerable.Empty<AsId>())
                        {
                            using var child=DatabaseManager.Open(childId);
                            if(FabricationPart(child)&&child is AtomicElement member)handles.Add(child.Handle);
                        }
                    }
                }
            if(ignored>0)doc.Editor.WriteMessage("\n"+ignored+" objetos não eram chapas/vigas nativas e não entraram no escopo.\n");
            if(handles.Count==0)throw new InvalidOperationException("A seleção não contém chapas/vigas nativas do Advance Steel.");
            return handles.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
    sealed class RunState
    {
        public string Profile { get; set; }
        public string PlanFingerprint { get; set; }
        public string SavedModelHash { get; set; }
        public string Status { get; set; }
        public Dictionary<string,string> CompletedJobs { get; set; } = new Dictionary<string,string>();
        public List<SheetRecord> Sheets { get; set; } = new List<SheetRecord>();
    }
    public sealed class MarkFillResult
    {
        public string Engine { get; set; } = "PAG-AS-FLUXOS-1.1";
        public string Status { get; set; }
        public int Assigned { get; set; }
        public int ObjectsChecked { get; set; }
        public bool NumberingUpToDate { get; set; }
        public string Journal { get; set; }
        public string Message { get; set; }
        public List<MarkAssignment> Assignments { get; set; } = new List<MarkAssignment>();
    }
    public static class FlowRunner
    {
        static string FileHash(string path)
        { using(var stream = File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)) return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)); }
        public static FlowProject Current()
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null || !File.Exists(doc.Name)) throw new InvalidOperationException("Abra e salve um modelo do Advance Steel.");
            var project = FlowStore.Read(doc.Name) ?? throw new InvalidOperationException("Use Fluxo e opções para configurar este DWG.");
            FlowPolicy.Validate(project, doc.Name, doc.Database.FingerprintGuid.ToString());RequireHybrid(project); return project;
        }
        internal static void RequireHybrid(FlowProject project)
        {if(project.ActiveProfile=="PLATAFORMA_GUARDA_CORPO")throw new InvalidOperationException("Plataforma e guarda-corpo usam a rotina existente. Utilize Verificar, Gerar pranchas e Entregar na aba BIM Engineering Suite. As opções do módulo novo não alteram essa rotina.");}
        sealed class NativeMarkState
        {
            public string Handle { get; set; }
            public string Identity { get; set; }
            public string Type { get; set; }
            public bool Atomic { get; set; }
            public string Item { get; set; }
            public string Assembly { get; set; }
            public string DefaultAssembly { get; set; }
            public string SiteAssembly { get; set; }
            public string SinglePrefix { get; set; }
            public string SingleNumber { get; set; }
            public string MainPrefix { get; set; }
            public string MainNumber { get; set; }
        }
        // Chamar somente dentro de um DocumentAccess. As marcas pertencem aos AtomicElement,
        // incluindo os que não são chapas/vigas elegíveis para geração de desenhos.
        static List<NativeMarkState> CaptureMarks()
        {
            DatabaseManager.GetModelObjectIds(out AsId[] ids);
            var rows=new List<NativeMarkState>();
            foreach(var id in ids)
            {
                using var obj=DatabaseManager.Open(id);   // descartado ao fim da volta, dentro do DocumentAccess de quem chama (A-4)
                if(obj is not AtomicElement)continue; // Referências auxiliares sem wrapper não possuem campos de marca nesta API.
                var row=new NativeMarkState{Handle=obj.Handle,Identity=obj.GetUniqueId().ToString(),Type=obj.GetType().FullName};
                if(obj is AtomicElement e)
                {
                    row.Atomic=true;row.Item=e.GetSinglePartPositionNumber();row.Assembly=e.GetMainPartPositionNumber(Loc.kInShop);
                    row.DefaultAssembly=e.GetMainPartPositionNumber();row.SiteAssembly=e.GetMainPartPositionNumber(Loc.kOnSite);
                    row.SinglePrefix=e.SinglePartPrefix;row.SingleNumber=e.SinglePartNumber;
                    row.MainPrefix=e.MainPartPrefix;row.MainNumber=e.MainPartNumber;
                }
                rows.Add(row);
            }
            if(rows.Any(r=>string.IsNullOrWhiteSpace(r.Handle))||rows.Select(r=>r.Handle).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=rows.Count)
                throw new InvalidOperationException("Inventário de proteção de marcas contém identificadores inválidos/repetidos.");
            return rows.OrderBy(r=>r.Handle,StringComparer.OrdinalIgnoreCase).ToList();
        }
        static void CheckMarksUnchanged(List<NativeMarkState> before,List<NativeMarkState> after,IEnumerable<MarkAssignment> assignments)
        {
            var current=after.ToDictionary(r=>r.Handle,StringComparer.OrdinalIgnoreCase);
            var allowed=assignments.ToDictionary(a=>a.Handle+"|"+a.Kind,StringComparer.OrdinalIgnoreCase);
            if(before.Count!=after.Count)throw new InvalidOperationException("O conjunto de objetos mudou durante a preparação de marcas.");
            foreach(var old in before)
            {
                if(!current.TryGetValue(old.Handle,out var now)||now.Identity!=old.Identity||now.Type!=old.Type||now.Atomic!=old.Atomic)
                    throw new InvalidOperationException("Identidade de objeto alterada durante a preparação: "+old.Handle);
                if(!old.Atomic)continue;
                bool item=allowed.TryGetValue(old.Handle+"|item",out var ai),assembly=allowed.TryGetValue(old.Handle+"|conjunto",out var ac);
                if(item)
                {
                    if(FlowPolicy.ValidMark(old.Item)||now.Item!=ai.Mark||now.SinglePrefix!=""||now.SingleNumber!=ai.Mark)
                        throw new InvalidOperationException("ITEM "+old.Handle+": atribuição não preservou exatamente a marca solicitada.");
                }
                else if(now.Item!=old.Item||now.SinglePrefix!=old.SinglePrefix||now.SingleNumber!=old.SingleNumber)
                    throw new InvalidOperationException("ITEM preexistente ou fora do lote alterado: "+old.Handle);
                if(assembly)
                {
                    if(FlowPolicy.ValidMark(old.Assembly)||now.Assembly!=ac.Mark||now.MainPrefix!=""||now.MainNumber!=ac.Mark
                        ||(FlowPolicy.ValidMark(old.DefaultAssembly)&&now.DefaultAssembly!=old.DefaultAssembly)
                        ||(FlowPolicy.ValidMark(old.SiteAssembly)&&now.SiteAssembly!=old.SiteAssembly))
                        throw new InvalidOperationException("Conjunto "+old.Handle+": atribuição ou marca existente de outro nível divergente.");
                }
                else if(now.Assembly!=old.Assembly||now.MainPrefix!=old.MainPrefix||now.MainNumber!=old.MainNumber
                    ||now.DefaultAssembly!=old.DefaultAssembly||now.SiteAssembly!=old.SiteAssembly)
                    throw new InvalidOperationException("Marca de conjunto preexistente ou fora do lote alterada: "+old.Handle);
            }
        }
        public static MarkFillResult FillMissingMarks()
        {
            RMV1.PlatformExecutor.GuardIdle();
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            var project=FlowStore.Read(doc.Name)??throw new InvalidOperationException("Cadastre o perfil deste modelo antes de completar ITEM.");
            FlowPolicy.Validate(project,doc.Name,doc.Database.FingerprintGuid.ToString());
            if(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD"))!=0)throw new InvalidOperationException("Salve o DWG antes de completar marcas, para permitir backup da revisão exata.");
            string model=doc.Name,guid=doc.Database.FingerprintGuid.ToString(),guardPath=model+".pagmarcas.estado.json";
            if(File.Exists(guardPath))
            {
                using var previous=JsonDocument.Parse(File.ReadAllText(guardPath));
                string status=previous.RootElement.GetProperty("status").GetString();
                if(status=="EM_EXECUCAO"||status=="COMMIT_REQUER_RECUPERACAO"||status=="ROLLBACK_NAO_CONFIRMADO")
                    throw new InvalidOperationException("Há uma preparação de marcas que exige recuperação. Conferir o diário antes de repetir: "+guardPath);
            }
            var native=NativeModel.Read();
            List<NativeMarkState> before;
            using(var read=new DocumentAccess(null,true))before=CaptureMarks();
            // Reservar também as marcas de fundações/especiais e demais AtomicElement.
            // Esses registros não entram no escopo metálico nem podem receber atribuições.
            var reserved=before.Where(r=>r.Atomic&&!native.Ids.ContainsKey(r.Handle)).Select(r=>new FlowPart{Handle=r.Handle,Kind="reserva-numeracao",Item=r.Item,Assembly=r.Assembly});
            if(project.ActiveProfile=="PLATAFORMA_GUARDA_CORPO"){
                if(!project.Active.WholeModel)throw new InvalidOperationException("Configure o modelo completo para completar ITEM no perfil Plataforma e guarda-corpo.");
                project.Active.WholeModel=true;
                project.Active.Handles=FlowPolicy.ResolveScope(project.Active,native.Parts);
            }
            var assignments=FlowPolicy.MissingMarkAssignments(project,native.Parts.Concat(reserved));
            if(assignments.Count==0)return new MarkFillResult{Status="SEM_MARCAS_AUSENTES",ObjectsChecked=before.Count,NumberingUpToDate=KernelServices.IsNumberingUpToDate()!=0,Message="Nenhuma marca ausente elegível; todas as marcas existentes foram preservadas."};
            if(assignments.Any(a=>!native.Ids.ContainsKey(a.Handle)||(a.Kind!="item"&&a.Kind!="conjunto")||string.IsNullOrEmpty(a.Mark)||a.Mark.Any(c=>c<'0'||c>'9'))
                ||assignments.Select(a=>a.Handle+"|"+a.Kind).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=assignments.Count)
                throw new InvalidOperationException("Plano de preenchimento de marcas inconsistente; nenhuma marca alterada.");
            var protectedByHandle=before.ToDictionary(r=>r.Handle,StringComparer.OrdinalIgnoreCase);
            foreach(var a in assignments)
                if(!protectedByHandle.TryGetValue(a.Handle,out var old)||!old.Atomic||FlowPolicy.ValidMark(a.Kind=="item"?old.Item:old.Assembly))
                    throw new InvalidOperationException("O preenchimento tentou substituir uma marca já existente: "+a.Handle);
            string run=Path.Combine(FlowStore.Output(model,project.ActiveProfile),"preparacao-marcas",DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));
            Directory.CreateDirectory(run);string journal=Path.Combine(run,"estado.json");
            string initialHash=FileHash(model);File.Copy(model,Path.Combine(run,"modelo_antes.dwg"));
            FlowStore.Write(Path.Combine(run,"antes.json"),new{model,guid,initialHash,profile=project.ActiveProfile,assignments,objects=before});
            void Status(string status,object extra=null)
            {
                var state=new{status,engine="PAG-AS-FLUXOS-1.1",model,guid,profile=project.ActiveProfile,journal,assignments,extra,utc=DateTime.UtcNow};
                FlowStore.Write(journal,state);FlowStore.Write(guardPath,state);
            }
            Status("EM_EXECUCAO");bool committed=false;List<NativeMarkState> after=null;
            try
            {
                using(var access=new DocumentAccess(null,false))
                {
                    try
                    {
                        CheckMarksUnchanged(before,CaptureMarks(),Enumerable.Empty<MarkAssignment>());
                        foreach(var a in assignments)
                        {
                            var e=DatabaseManager.Open(native.Ids[a.Handle]) as AtomicElement??throw new InvalidOperationException("Peça não disponível: "+a.Handle);
                            if(a.Kind=="item"){e.SinglePartPrefix="";e.SinglePartNumber=a.Mark;}
                            else {e.MainPartPrefix="";e.MainPartNumber=a.Mark;}
                        }
                        after=CaptureMarks();CheckMarksUnchanged(before,after,assignments);
                        FlowStore.Write(Path.Combine(run,"verificado-antes-commit.json"),new{assignments,objects=after});
                        access.Commit();committed=true;
                    }
                    catch {access.DiscardAllChanges();throw;}
                }
                using(var read=new DocumentAccess(null,true)){after=CaptureMarks();CheckMarksUnchanged(before,after,assignments);}
                if(!string.Equals(doc.Name,model,StringComparison.OrdinalIgnoreCase)||doc.Database.FingerprintGuid.ToString()!=guid)
                    throw new InvalidOperationException("O documento ativo mudou durante a preparação de marcas.");
                if(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD"))!=0)doc.Editor.Command("_.QSAVE");
                if(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD"))!=0)throw new InvalidOperationException("O salvamento das novas marcas não foi confirmado.");
                using(var read=new DocumentAccess(null,true)){after=CaptureMarks();CheckMarksUnchanged(before,after,assignments);}
                bool numbered=KernelServices.IsNumberingUpToDate()!=0;
                var result=new MarkFillResult{Status="MARCAS_PREENCHIDAS_REQUER_CONFERENCIA",Assigned=assignments.Count,ObjectsChecked=before.Count,
                    NumberingUpToDate=numbered,Journal=journal,Assignments=assignments,
                    Message=assignments.Count+" marcas ausentes preenchidas e salvas; marcas preexistentes conferidas em "+before.Count+" objetos."
                        +(numbered?" A numeração nativa está atualizada.":" A numeração nativa continua desatualizada; a geração permanece bloqueada. Nenhuma numeração global foi executada.")};
                FlowStore.Write(Path.Combine(run,"depois.json"),new{objects=after,modelHash=FileHash(model),result});Status("CONCLUIDO_REQUER_CONFERENCIA",result);
                return result;
            }
            catch(System.Exception error)
            {
                string status="COMMIT_REQUER_RECUPERACAO",verification=null;
                if(!committed)
                {
                    try{using(var read=new DocumentAccess(null,true))CheckMarksUnchanged(before,CaptureMarks(),Enumerable.Empty<MarkAssignment>());status="ROLLBACK_VERIFICADO";}
                    catch(System.Exception rollback){status="ROLLBACK_NAO_CONFIRMADO";verification=rollback.Message;}
                }
                Status(status,new{error=error.Message,verification,committed});
                throw new InvalidOperationException(error.Message+"\nPreparação de marcas: "+status+". Conferir diário/backup: "+run,error);
            }
        }
        /// <summary>Tipos de folha da execução anterior (estado.json); null se não há. A decisão de juntar chapas e vigas numa folha olha isto: projeto já detalhado não muda de formato sozinho.</summary>
        static ISet<string> ExistingSheetKinds(FlowProject project, string model)
        {
            try
            {
                string statePath = Path.Combine(FlowStore.Output(model, project.ActiveProfile), "estado.json");
                if (!File.Exists(statePath)) return null;
                var st = JsonSerializer.Deserialize<RunState>(File.ReadAllText(statePath));
                return st?.Sheets == null || st.Sheets.Count == 0 ? null : new HashSet<string>(st.Sheets.Select(x => x.Kind), StringComparer.Ordinal);
            }
            catch { return null; }
        }
        public static FlowPlan Plan(FlowProject project)=>Plan(project,out _);
        static FlowPlan Plan(FlowProject project,out NativeModel native)
        {
            RequireHybrid(project);
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            native = NativeModel.Read();
            var plan = FlowPolicy.Plan(project, native.Parts, doc.Name, doc.Database.FingerprintGuid.ToString(), ExistingSheetKinds(project, doc.Name));
            // 28/10/2026 (ensaio, item 2): Modelo completo regrava a lista guardada com as peças atuais (as recriadas pelas Chapas do
            // Revit têm handles novos); o cadastro não fica com a lista velha
            if (project.Active.WholeModel) try
            {
                var gravado = FlowStore.Read(doc.Name);
                if (gravado != null && gravado.ActiveProfile == project.ActiveProfile && gravado.Active.WholeModel
                    && !(gravado.Active.Handles ?? new List<string>()).SequenceEqual(project.Active.Handles, StringComparer.OrdinalIgnoreCase))
                { gravado.Active.Handles = project.Active.Handles.ToList(); FlowStore.Save(gravado); }
            }
            catch (System.Exception e) { plan.Notes.Add("Lista de peças do cadastro não atualizada: " + e.Message); }
            foreach(var excluded in native.ExcludedTypes)plan.Notes.Add(excluded.Value+" objetos "+excluded.Key+" excluídos: não são chapas/vigas de fabricação metálica.");
            if (KernelServices.IsNumberingUpToDate() == 0) plan.Blockers.Add(FlowTextos.NumeracaoDesatualizada("gerar as pranchas"));
            plan.Notes.Add("Assinatura é triagem de contorno/seção/material. Furos e recortes dependem da comparação/numeração nativa do Advance Steel.");
            string output = FlowStore.Output(doc.Name, project.ActiveProfile); Directory.CreateDirectory(output);
            FlowStore.Write(Path.Combine(output,"plano.json"),plan);
            FlowStore.Write(Path.Combine(output,"inventario.json"),native.Parts.Where(p=>project.Active.Handles.Contains(p.Handle,StringComparer.OrdinalIgnoreCase)).ToList());
            return plan;
        }
        static List<ProcessInfo> VerifyProcesses(string folder, FlowPlan plan)
        {
            string path = Path.Combine(folder,"processos-verificados.json");
            var info = new ProcessStartInfo("powershell.exe") { UseShellExecute=false, CreateNoWindow=true, RedirectStandardError=true, RedirectStandardOutput=true };
            foreach(string arg in new[]{"-NoProfile","-File",Path.Combine(FlowStore.Root,"Ler_Processos.ps1"),"-Saida",path}) info.ArgumentList.Add(arg);
            using(var p=Process.Start(info))
            {
                var error=p.StandardError.ReadToEndAsync(); var stdout=p.StandardOutput.ReadToEndAsync();
                if(!p.WaitForExit(30000)) { p.Kill(); throw new InvalidOperationException("Consulta dos processos excedeu 30 s; nenhum desenho foi solicitado."); }
                if(p.ExitCode!=0||!File.Exists(path))throw new InvalidOperationException("Não foi possível verificar os processos de seleção no banco local: "+error.GetAwaiter().GetResult());
            }
            var rows=JsonSerializer.Deserialize<List<ProcessInfo>>(File.ReadAllText(path));
            FlowPolicy.CheckProcesses(plan,rows);
            return rows;
        }
        // A-4 (29/10/2026, host): documentos derivados só dentro de UM acesso que permite gravar, terminado com DiscardAllChanges.
        // Num acesso só de leitura GetDerivedDocumentsForDwg derrubou o AS (eNotOpenForWrite); fora de acesso, IsValidDetail
        // derrubou o AS (Access Violation). Os wrappers são descartados dentro do acesso, nunca pelo finalizador do GC.
        static List<string> Derived()
        {
            using var acesso=new DocumentAccess(null,false);
            var database=DocumentManager.GetCurrentDocument().CurrentDatabase;
            var documents=KernelServices.GetDerivedDocumentsForDwg(database) ?? new Autodesk.AdvanceSteel.DerivedDocuments.DerivedDocument[0];
            try
            {
                return documents
                    .Where(d=>d.GetType()==Autodesk.AdvanceSteel.DerivedDocuments.DerivedDocument.eDocType.kDetail)
                    .Select(d=>d.GetFullFileName()).Where(f=>!string.IsNullOrWhiteSpace(f)).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            finally{foreach(var d in documents)if(d is IDisposable dd)try{dd.Dispose();}catch{} acesso.DiscardAllChanges();}
        }
        /// <summary>Arquivo e tipo de cada documento derivado (API "inspect"), com a mesma regra de Derived (A-4).</summary>
        internal static List<object> DerivedList()
        {
            using var acesso=new DocumentAccess(null,false);
            var documents=KernelServices.GetDerivedDocumentsForDwg(DocumentManager.GetCurrentDocument().CurrentDatabase)??new DerivedDocument[0];
            try{return documents.Select(d=>(object)new{file=d.GetFullFileName(),type=d.GetType().ToString()}).ToList();}
            finally{foreach(var d in documents)if(d is IDisposable dd)try{dd.Dispose();}catch{} acesso.DiscardAllChanges();}
        }
        public static List<DetailRecord> DrawingDetails(IEnumerable<string> files)
        {
            var wanted=new HashSet<string>(files.Select(Path.GetFullPath),StringComparer.OrdinalIgnoreCase);
            var result=new List<DetailRecord>();
            // 29/10/2026 (A-4): os documentos derivados são descartados no fim DESTE acesso. Os metadados (GetInfo, GetDerivedObjects)
            // pertencem ao AS: descartá-los derrubou o AS no destrutor de DerivedDocumentInfo, e o finalizador faria o mesmo a qualquer
            // hora. Ficam vivos até o fim do acesso, como no exemplo da Autodesk, com o finalizador suprimido.
            var vivos=new List<IDisposable>();
            var presos=new List<object>();
            T Reter<T>(T x){if(x!=null){GC.SuppressFinalize(x);presos.Add(x);}return x;}
            // A-4 (29/10/2026): lista e metadados no MESMO acesso, que permite gravar e termina com DiscardAllChanges (ver Derived).
            using var access=new DocumentAccess(null,false);
            try{
            var documents=KernelServices.GetDerivedDocumentsForDwg(DocumentManager.GetCurrentDocument().CurrentDatabase)??new DerivedDocument[0];
            foreach(var d in documents)if(d is IDisposable dd)vivos.Add(dd);
            foreach(var document in documents)
            {
                if(document.GetType()!=DerivedDocument.eDocType.kDetail||!wanted.Contains(Path.GetFullPath(document.GetFullFileName())))continue;
                // Seguir a vida útil do exemplo oficial da Autodesk: os wrappers dos metadados
                // permanecem vivos durante o acesso ao documento; não descartá-los individualmente.
                var documentInfo=Reter(document.GetInfo());
                foreach(var derived in document.GetDerivedObjects())
                {
                    Reter(derived);
                    var info=Reter(derived.GetInfo());
                        if(info is DerivedObjectDetailInfo detail)
                        {
                            var record=new DetailRecord{File=Path.GetFullPath(document.GetFullFileName()),Title=detail.GetTitle(),
                                Type=detail.GetDetailType().ToString(),Scale=detail.GetScale().ToString(),
                                MainMarks=detail.GetMainPartsDetailed().ToList(),SingleMarks=detail.GetSinglePartsDetailed().ToList()};
                            if(record.MainMarks.Count==0&&record.SingleMarks.Count==0)record.MarkSource="unavailable";
                            result.Add(record);
                        }
                }
                GC.KeepAlive(documentInfo);
            }
            }finally{for(int i=vivos.Count-1;i>=0;i--)try{vivos[i].Dispose();}catch{} access.DiscardAllChanges();GC.KeepAlive(presos);}
            return result;
        }
        public static object Audit()
        {
            var project=Current();var plan=Plan(project,out var native);
            string output=FlowStore.Output(project.ModelPath,project.ActiveProfile);
            string statePath=Path.Combine(output,"estado.json");
            var state=JsonSerializer.Deserialize<RunState>(File.ReadAllText(statePath));
            var details=DrawingDetails(state.Sheets.Select(s=>s.File));
            var missing=FlowPolicy.RunCompletionIssues(project.Active,plan,state.Status,state.Sheets);
            missing.AddRange(FlowPolicy.CoverageIssues(plan,native.Parts,state.Sheets,details));
            missing.AddRange(NativeStatusIssues(state.Sheets.Where(s=>plan.Jobs.Any(j=>j.Kind==s.Kind))));
            var result=new{complete=plan.Blockers.Count==0&&missing.Count==0,executionStatus=state.Status,plan,details,issues=missing};
            FlowStore.Write(Path.Combine(output,"conferencia-cobertura.json"),result);return result;
        }
        static List<string> NativeStatusIssues(IEnumerable<SheetRecord> sheets)
        {
            using var acesso=new DocumentAccess(null,false);   // A-4: ver Derived
            var documents=KernelServices.GetDerivedDocumentsForDwg(DocumentManager.GetCurrentDocument().CurrentDatabase)??new DerivedDocument[0];
            var issues=new List<string>();
            try
            {
                foreach(var sheet in sheets)
                {
                    var matches=documents.Where(d=>d.GetType()==DerivedDocument.eDocType.kDetail&&string.Equals(Path.GetFullPath(d.GetFullFileName()),sheet.File,StringComparison.OrdinalIgnoreCase)).ToList();
                    if(matches.Count!=1)issues.Add(sheet.Code+": prancha ausente ou repetida no registro nativo.");
                    else if(!File.Exists(sheet.File))issues.Add(sheet.Code+": DWG registrado não encontrado no disco.");
                    else if(KernelServices.IsValidDetail(Array.Empty<string>(),matches[0])!=0)issues.Add(sheet.Code+": detalhe desatualizado na verificação nativa do AS.");
                }
            }
            finally{foreach(var d in documents)if(d is IDisposable dd)try{dd.Dispose();}catch{} acesso.DiscardAllChanges();}
            return issues;
        }
        static void Stamp(string file,string code,string backupFolder)
        {
            var open=AcApp.DocumentManager.Cast<Autodesk.AutoCAD.ApplicationServices.Document>().Any(d=>string.Equals(d.Name,file,StringComparison.OrdinalIgnoreCase));
            if(open)throw new InvalidOperationException("Feche a prancha antes de atualizar o carimbo: "+file);
            File.Copy(file,Path.Combine(backupFolder,Path.GetFileName(file)),false);
            using(var db=new AcDb.Database(false,true))
            {
                db.ReadDwgFile(file,AcDb.FileOpenMode.OpenForReadAndAllShare,true,"");db.CloseInput(true);
                int changed=0;
                using(var tr=db.TransactionManager.StartTransaction())
                {
                    var layouts=(AcDb.DBDictionary)tr.GetObject(db.LayoutDictionaryId,AcDb.OpenMode.ForRead);
                    foreach(AcDb.DBDictionaryEntry entry in layouts)
                    {
                        var layout=(AcDb.Layout)tr.GetObject(entry.Value,AcDb.OpenMode.ForRead);if(layout.ModelType)continue;
                        var space=(AcDb.BlockTableRecord)tr.GetObject(layout.BlockTableRecordId,AcDb.OpenMode.ForRead);
                        foreach(AcDb.ObjectId id in space)
                            if(tr.GetObject(id,AcDb.OpenMode.ForRead) is AcDb.BlockReference block)
                                foreach(AcDb.ObjectId aid in block.AttributeCollection)
                                    if(tr.GetObject(aid,AcDb.OpenMode.ForRead) is AcDb.AttributeReference ar&&ar.Tag.Equals("DRAWING_NO",StringComparison.OrdinalIgnoreCase))
                                    {ar.UpgradeOpen();ar.TextString=code;changed++;}
                    }
                    if(changed==0)throw new InvalidOperationException("Carimbo sem atributo DRAWING_NO: "+file);tr.Commit();
                }
                db.SaveAs(file,AcDb.DwgVersion.Current);
            }
        }
        public static string Execute()
        {
            RMV1.PlatformExecutor.GuardIdle();   // 1.1.1: também pela API/RMV1F_DETALHAR, não só pela faixa
            var project=Current(); if(project.ActiveProfile=="PLATAFORMA_GUARDA_CORPO")throw new InvalidOperationException("Este perfil usa o fluxo existente de plataforma. Use os comandos atuais após escolher o perfil.");
            if(project.Active.FillMissingMarks)
            {
                var prepared=FillMissingMarks();AcApp.DocumentManager.MdiActiveDocument.Editor.WriteMessage("\n"+prepared.Message+"\n");
                project=Current();
            }
            var plan=Plan(project,out var native);
            if(plan.Blockers.Count>0)throw new InvalidOperationException(FlowPolicy.BlockerSummary(plan));
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            FlowPolicy.CheckDerivedPaths(doc.Name,Derived());
            if(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD"))!=0)throw new InvalidOperationException("Salve o modelo antes de detalhar, para fixar a revisão e permitir comparação segura.");
            string output=FlowStore.Output(doc.Name,project.ActiveProfile), statePath=Path.Combine(output,"estado.json");
            var last=File.Exists(statePath)?JsonSerializer.Deserialize<RunState>(File.ReadAllText(statePath)):new RunState();
            FlowPolicy.CheckSheetCodes(last.Sheets); // Estado inconsistente não pode provocar geração ou alteração de carimbos.
            string modelHash=FileHash(doc.Name);
            if(last.Status=="CONCLUIDO_REQUER_CONFERENCIA"&&last.PlanFingerprint==plan.Fingerprint&&last.Sheets.All(s=>File.Exists(s.File)))
            {
                var issues=FlowPolicy.RunCompletionIssues(project.Active,plan,last.Status,last.Sheets);
                issues.AddRange(FlowPolicy.CoverageIssues(plan,native.Parts,last.Sheets,DrawingDetails(last.Sheets.Select(s=>s.File))));
                var active=last.Sheets.Where(s=>plan.Jobs.Any(j=>j.Kind==s.Kind)).ToList();
                issues.AddRange(NativeStatusIssues(active));
                if(issues.Count>0)throw new InvalidOperationException(string.Join("\n",issues));
                bool resaved=last.SavedModelHash!=modelHash;
                if(resaved)
                {
                    // Salvar/reabrir o DWG altera metadados sem necessariamente invalidar os desenhos.
                    // Só adotar a nova assinatura com o MESMO plano e cobertura/validade nativas completas.
                    string proof=Path.Combine(output,"revalidacoes",DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff")+"-"+Guid.NewGuid().ToString("N").Substring(0,6)+".json");
                    FlowStore.Write(proof,new{previousHash=last.SavedModelHash,currentHash=modelHash,planFingerprint=plan.Fingerprint,
                        drawings=active,checks="MESMO_PLANO_MARCAS_COMPLETAS_DETALHES_ATUALIZADOS",status="REAPROVEITADO_SEM_GERAR"});
                    last.SavedModelHash=modelHash;FlowStore.Write(statePath,last);
                }
                return (resaved?"Arquivo salvo novamente; plano e desenhos nativos conferidos. ":"Sem alterações no modelo/configuração. ")+active.Count+" pranchas ativas reaproveitadas; marcas e atualização conferidas na API nativa.";
            }
            if(last.Status=="EM_EXECUCAO"||last.Status=="INTERROMPIDO_REQUER_RECUPERACAO")throw new InvalidOperationException("Há uma execução interrompida deste perfil. Conferir os derivados registrados antes de reexecutar.");
            if(last.Sheets.Count>0&&last.SavedModelHash!=modelHash)throw new InvalidOperationException("Modelo alterado: há pranchas deste perfil. Reconciliar a atualização dos derivados antes de gerar outra vez; nenhuma prancha existente foi substituída.");
            var pending=plan.Jobs.Where(j=>!last.CompletedJobs.TryGetValue(j.Kind,out var hash)||hash!=FlowPolicy.JobFingerprint(j)).ToList();
            if(pending.Any(j=>last.Sheets.Any(s=>s.Kind==j.Kind)))throw new InvalidOperationException("O processo ou escopo de um grupo já detalhado mudou. Sua revisão precisa ser reconciliada para preservar as intervenções manuais.");
            string run=Path.Combine(output,"execucoes",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));Directory.CreateDirectory(run);
            VerifyProcesses(run,plan); // conferência de TODOS os processos antes de qualquer pedido de desenho.
            var added=new List<SheetRecord>();var log=new List<string>();
            var state=new RunState{Profile=project.ActiveProfile,PlanFingerprint=plan.Fingerprint,SavedModelHash=modelHash,Status="EM_EXECUCAO",Sheets=last.Sheets,CompletedJobs=last.CompletedJobs};
            FlowStore.Write(statePath,state);
            try
            {
                File.Copy(doc.Name,Path.Combine(run,"modelo_antes.dwg"));
                foreach(var job in pending)
                {
                    var before=new HashSet<string>(Derived(),StringComparer.OrdinalIgnoreCase);
                    var ids=job.Handles.Select(h=>native.Ids[h]).ToArray();
                    if(ids.Length==0)throw new InvalidOperationException("Escopo vazio em "+job.Kind);
                    FlowStore.Write(Path.Combine(run,"em-processo.json"),new{job,before,status="SOLICITADO_SEM_RESULTADO"});
                    List<string> created=null;
                    try{KernelServices.RunDetailProcess(job.ProcessKey,ids);}
                    finally
                    {
                        // Mesmo se a API lançar erro após criar uma folha, registrar o que já ficou associado ao modelo.
                        created=Derived().Where(f=>!before.Contains(f)).ToList();
                        added.AddRange(created.Select(f=>new SheetRecord{File=f,Kind=job.Kind}));
                        FlowStore.Write(Path.Combine(run,"em-processo.json"),new{job,before,created,status="RETORNOU_VERIFICAR_RESULTADO"});
                    }
                    FlowPolicy.CheckDerivedPaths(doc.Name,created);
                    if(created.Count==0)throw new InvalidOperationException(job.Kind+": nenhum novo desenho foi registrado. Conferir o Gerenciador de documentos; não foi assumido sucesso.");
                    if(created.Any(f=>!File.Exists(f)))throw new InvalidOperationException(job.Kind+": documento registrado sem DWG no disco. A execução permanece incompleta.");
                    var jobSheets=added.Where(s=>s.Kind==job.Kind).ToList();
                    var detailRecords=DrawingDetails(created);
                    var coverage=FlowPolicy.CoverageIssues(new FlowPlan{Jobs=new List<FlowJob>{job}},native.Parts,jobSheets,detailRecords);
                    FlowStore.Write(Path.Combine(run,"cobertura-"+job.Kind+".json"),new{job,details=detailRecords,issues=coverage});
                    if(coverage.Count>0)throw new InvalidOperationException(string.Join("\n",coverage));
                    state.CompletedJobs[job.Kind]=FlowPolicy.JobFingerprint(job);
                    log.Add(job.Kind+": "+ids.Length+" peças, "+created.Count+" desenhos.");
                    state.Sheets=FlowPolicy.AssignCodes(project.Active,last.Sheets,added);
                    FlowStore.Write(statePath,state);
                    FlowStore.Write(Path.Combine(run,"progresso.json"),new {plan,added,log});
                }
                state.Sheets=FlowPolicy.AssignCodes(project.Active,last.Sheets,added);
                var backup=Path.Combine(run,"backup-carimbos");Directory.CreateDirectory(backup);
                var activeKinds=new HashSet<string>(plan.Jobs.Select(j=>j.Kind));
                var activeSheets=state.Sheets.Where(s=>activeKinds.Contains(s.Kind)).ToList();
                FlowPolicy.CheckSheetLimit(project.Active,activeSheets);
                var stale=NativeStatusIssues(activeSheets);if(stale.Count>0)throw new InvalidOperationException(string.Join("\n",stale));
                if(project.Active.StampDrawingCode)foreach(var sheet in activeSheets)Stamp(sheet.File,sheet.Code,backup);
                // A geração pode alterar referências de documentos no modelo. Persiste após o backup.
                if(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD"))!=0)doc.Editor.Command("_.QSAVE");
                state.SavedModelHash=FileHash(doc.Name);
                state.Status="CONCLUIDO_REQUER_CONFERENCIA";
                FlowStore.Write(Path.Combine(output,"indice_pranchas.json"),activeSheets);
                FlowStore.Write(statePath,state);FlowStore.Write(Path.Combine(run,"resultado.json"),new {state,plan,log});
                return string.Join("\n",log)+"\nSequência: "+string.Join(", ",activeSheets.Select(s=>s.Code))+"\nConferir estilos, cortes, cotas, ligações e limites antes de emitir.\n"+output;
            }
            catch(System.Exception error)
            {
                state.Status="INTERROMPIDO_REQUER_RECUPERACAO";state.Sheets=FlowPolicy.AssignCodes(project.Active,last.Sheets,added);
                FlowStore.Write(statePath,state);FlowStore.Write(Path.Combine(run,"erro.json"),new {error=error.Message,state,plan,log});
                throw new InvalidOperationException(error.Message+"\nExecução interrompida. Desenhos já criados foram registrados; reexecução automática bloqueada para evitar duplicatas.\n"+run,error);
            }
        }
    }

    public sealed class FlowCommands
    {
        static void Run(Action action)
        {try{RMV1.PlatformExecutor.GuardIdle();action();}catch(System.Exception e){AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nPAG Fluxos: "+e.Message+"\n");AcApp.ShowAlertDialog(e.Message);}}
        static bool ConfigureModel(bool automatic)
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;if(doc==null||!File.Exists(doc.Name))throw new InvalidOperationException("Salve o modelo antes de configurar.");
            var project=FlowStore.Read(doc.Name)??new FlowProject{ModelPath=doc.Name,ModelGuid=doc.Database.FingerprintGuid.ToString(),ActiveProfile="TANQUE"};
            if(!string.Equals(project.ModelPath,doc.Name,StringComparison.OrdinalIgnoreCase)||project.ModelGuid!=doc.Database.FingerprintGuid.ToString())throw new InvalidOperationException("Configuração de outra cópia. Cadastre uma configuração própria para este DWG.");
            if(project.Profiles.Count==0){project.Profiles["TANQUE"]=FlowPolicy.Defaults("TANQUE");project.Active.WholeModel=automatic;}
            // 26/10/2026 (AS RM 1.1.1): "Escolher peças…" fechava esta janela sem selecionar nada (Retry != OK) e o modelo
            // completo era gravado sem as chapas de caldeiraria. Mesmo laço e mesma regra de Perfil e opções (RMV1_OPCOES).
            while(true)
            {
                using var form=new FlowOptionsForm(project);var result=AcApp.ShowModalDialog(form);
                if(form.PieceSelectionRequested){var handles=NativeModel.Selection(project.Active.Assemblies||project.Active.ConnectionSheets);if(handles!=null){project.Active.Handles=handles;project.Active.WholeModel=false;}continue;}
                if(result!=DialogResult.OK)return false;
                if(project.Active.WholeModel)project.Active.Handles=FlowPolicy.ScopeWithDevelopments(project.Active,NativeModel.Read().Parts);
                FlowStore.Save(project);return true;
            }
        }
        [CommandMethod("RMV1","RMV1F_CONFIG",CommandFlags.Modal)]
        public void Configure()=>Run(()=>ConfigureModel(false));
        [CommandMethod("RMV1","RMV1F_AUTO",CommandFlags.Modal|CommandFlags.UsePickSet)]
        public void Automatic()=>Run(()=>{
            if(FlowStore.Read(FlowStore.Model)==null&&!ConfigureModel(true))return;
            var project=FlowStore.Read(FlowStore.Model);
            FlowRunner.RequireHybrid(project);
            if(!project.Active.WholeModel&&project.Active.Handles.Count==0)
            {
                var handles=NativeModel.Selection(project.Active.Assemblies||project.Active.ConnectionSheets);if(handles==null)return;
                project.Active.Handles=handles;FlowStore.Save(project);
            }
            AcApp.ShowAlertDialog(FlowRunner.Execute());
        });
        [CommandMethod("RMV1","RMV1F_ESCOPO",CommandFlags.Modal|CommandFlags.UsePickSet)]
        public void Scope()=>Run(()=>{
            var project=FlowStore.Read(FlowStore.Model)??throw new InvalidOperationException("Configure primeiro o perfil em Fluxo e opções.");
            FlowRunner.RequireHybrid(project);
            var handles=NativeModel.Selection(project.Active.Assemblies||project.Active.ConnectionSheets);if(handles==null)return;
            project.Active.WholeModel=false;project.Active.Handles=handles;FlowPolicy.Validate(project,FlowStore.Model,AcApp.DocumentManager.MdiActiveDocument.Database.FingerprintGuid.ToString());FlowStore.Save(project);
            AcApp.DocumentManager.MdiActiveDocument.Editor.WriteMessage("\nEscopo salvo: "+handles.Count+" chapas/vigas.\n");
        });
        [CommandMethod("RMV1","RMV1F_PLANEJAR",CommandFlags.Modal)]
        public void Plan()=>Run(()=>{
            var p=FlowRunner.Plan(FlowRunner.Current());
            AcApp.ShowAlertDialog(p.Jobs.Count+" grupos planejados. "+p.Blockers.Count+" bloqueios.\n"+FlowPolicy.BlockerSummary(p)+"\n"+FlowStore.Output(p.ModelPath,p.Profile));
        });
        [CommandMethod("RMV1","RMV1F_DETALHAR",CommandFlags.Modal)]
        public void Detail()=>Run(()=>AcApp.ShowAlertDialog(FlowRunner.Execute()));
        [CommandMethod("RMV1","RMV1F_MARCAS",CommandFlags.Modal)]
        public void FillMarks()=>Run(()=>AcApp.ShowAlertDialog(FlowRunner.FillMissingMarks().Message));
        [CommandMethod("RMV1","RMV1F_API",CommandFlags.Modal)]
        public void Api()
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            var p=doc.Editor.GetString(new PromptStringOptions("\nArquivo JSON da execução: "){AllowSpaces=true});if(p.Status!=PromptStatus.OK)return;
            string spec=p.StringResult.Trim().Trim('"');
            string requestId=null,action=null;
            try
            {
                using(var json=JsonDocument.Parse(File.ReadAllText(spec,Encoding.UTF8)))
                {
                    var j=json.RootElement;
                    requestId=j.TryGetProperty("requestId",out var token)?token.GetString():null;
                    if(!string.Equals(Path.GetFullPath(j.GetProperty("model").GetString()),Path.GetFullPath(doc.Name),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Documento alvo diferente do ativo.");
                    action=j.GetProperty("action").GetString();object result;
                    if(action=="inventory")result=NativeModel.Read().Parts;
                    else if(action=="capabilities")result=new{build=typeof(FlowCommands).Assembly.GetName().Name,
                        services=typeof(KernelServices).GetMethods().Where(m=>m.DeclaringType==typeof(KernelServices)).Select(m=>m.ToString()).OrderBy(x=>x).ToArray()};
                    else if(action=="inspect")result=new{parts=NativeModel.Read().Parts,drawings=FlowRunner.DerivedList(),numberingUpToDate=KernelServices.IsNumberingUpToDate()!=0};
                    else if(action=="configure")
                    {
                        string profile=j.GetProperty("profile").GetString();var settings=FlowPolicy.Defaults(profile);
                        if(j.TryGetProperty("settings",out var options))settings=JsonSerializer.Deserialize<FlowSettings>(options.GetRawText());
                        if(settings.Profile!=profile)throw new InvalidOperationException("Perfil das opções diferente do solicitado.");
                        string scope=j.GetProperty("scope").GetString();
                        if(scope=="all_native"){settings.WholeModel=true;settings.Handles=FlowPolicy.ResolveScope(settings,NativeModel.Read().Parts);}
                        else if(scope=="handles"){settings.WholeModel=false;settings.Handles=j.GetProperty("handles").EnumerateArray().Select(h=>h.GetString()).ToList();}
                        else throw new InvalidOperationException("Informe scope all_native ou handles explicitamente.");
                        var project=FlowStore.Read(doc.Name)??new FlowProject{ModelPath=doc.Name,ModelGuid=doc.Database.FingerprintGuid.ToString()};
                        project.ActiveProfile=profile;project.Profiles[profile]=settings;
                        FlowPolicy.Validate(project,doc.Name,doc.Database.FingerprintGuid.ToString());FlowStore.Save(project);result=project;
                    }
                    else if(action=="plan")result=FlowRunner.Plan(FlowRunner.Current());
                    else if(action=="fill_missing_marks")result=FlowRunner.FillMissingMarks();
                    else if(action=="execute")result=FlowRunner.Execute();
                    else if(action=="audit")result=FlowRunner.Audit();
                    else throw new InvalidOperationException("Ação desconhecida.");
                    FlowStore.Write(spec+".result.json",new{success=true,engine="PAG-AS-FLUXOS-1.1",requestId,action,model=doc.Name,guid=doc.Database.FingerprintGuid.ToString(),result});
                }
            }
            catch(System.Exception error){FlowStore.Write(spec+".result.json",new{success=false,requestId,action,error=error.Message,model=doc?.Name});doc?.Editor.WriteMessage("\nRMV1F_API: "+error.Message+"\n");}
        }
        [CommandMethod("RMV1","RMV1F_SERVICO",CommandFlags.Modal)]
        public void Service()=>Run(()=>FlowQueue.Start());
        [CommandMethod("RMV1","RMV1F_PARAR",CommandFlags.Modal)]
        public void StopService()=>FlowQueue.Stop();
    }
    static class FlowQueue
    {
        static string model,guid,lastId;static DateTime nextPoll;
        static string Folder=>Path.Combine(FlowStore.Root,"apoio","fila");
        public static void Start()
        {
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            if(doc==null||!File.Exists(doc.Name))throw new InvalidOperationException("Abra a cópia salva antes de iniciar a fila.");
            model=Path.GetFullPath(doc.Name);guid=doc.Database.FingerprintGuid.ToString();lastId=null;
            // Reiniciar o serviço nunca repete um pedido anterior que ficou na pasta.
            string pending=Path.Combine(Folder,"pedido.json");
            if(File.Exists(pending))try{using var old=JsonDocument.Parse(File.ReadAllText(pending));lastId=old.RootElement.GetProperty("requestId").GetString();}catch(System.Exception){}
            Directory.CreateDirectory(Folder);FlowStore.Write(Path.Combine(Folder,"servico.json"),new{status="ATIVO",model,guid,engine="PAG-AS-FLUXOS-1.1",pid=Environment.ProcessId,build=typeof(FlowQueue).Assembly.GetName().Name,startedUtc=DateTime.UtcNow});
            doc.Editor.WriteMessage("\nPAG: fila de API vinculada somente a "+model+". RMV1F_PARAR encerra.\n");
        }
        public static void Stop(){model=null;FlowStore.Write(Path.Combine(Folder,"servico.json"),new{status="PARADO"});}
        public static void Poll()
        {
            if(model==null||DateTime.UtcNow<nextPoll)return;nextPoll=DateTime.UtcNow.AddSeconds(1);
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            if(doc==null||!string.Equals(Path.GetFullPath(doc.Name),model,StringComparison.OrdinalIgnoreCase)
                ||doc.Database.FingerprintGuid.ToString()!=guid||!doc.Editor.IsQuiescent)return;
            string path=Path.Combine(Folder,"pedido.json");if(!File.Exists(path))return;
            try
            {
                using(var parsed=JsonDocument.Parse(File.ReadAllText(path,Encoding.UTF8)))
                {
                    var json=parsed.RootElement;string id=json.GetProperty("requestId").GetString();
                    if(string.IsNullOrWhiteSpace(id)||lastId==id)return;
                    string target=Path.GetFullPath(json.GetProperty("model").GetString());
                    if(!string.Equals(target,model,StringComparison.OrdinalIgnoreCase))return;
                    lastId=id;
                    // Uma solicitação, um comando nativo. Uma chamada sem resultado não é repetida automaticamente.
                    doc.SendStringToExecute("RMV1F_API\n\""+path+"\"\n",true,false,false);
                }
            }
            catch(System.Exception error){FlowStore.Write(Path.Combine(Folder,"servico-erro.json"),new{error=error.Message,model});}
        }
    }
    public sealed class FlowApplication:IExtensionApplication
    {
        public void Initialize(){AcApp.Idle+=Idle;AcApp.DocumentManager.DocumentActivated+=Activated;}
        void Activated(object sender,Autodesk.AutoCAD.ApplicationServices.DocumentCollectionEventArgs e){Ribbon();}
        void Idle(object sender,EventArgs e){Ribbon();FlowQueue.Poll();}
        void Ready(object sender,RibbonItemEventArgs e){if(ComponentManager.Ribbon==null)return;ComponentManager.ItemInitialized-=Ready;Ribbon();}
        public void Terminate(){AcApp.Idle-=Idle;AcApp.DocumentManager.DocumentActivated-=Activated;}
        sealed class Handler:System.Windows.Input.ICommand
        {
            public event EventHandler CanExecuteChanged{add{}remove{}}
            public bool CanExecute(object p)=>true;
            public void Execute(object p){if(p is RibbonButton b)AcApp.DocumentManager.MdiActiveDocument?.SendStringToExecute((string)b.CommandParameter+" ",true,false,false);}
        }
        static void Ribbon()
        {
            var ribbon=ComponentManager.Ribbon;if(ribbon==null)return;var tab=ribbon.Tabs.FirstOrDefault(t=>t.Id=="RMV1_BASE_AS_TAB");
            if(tab==null)return; // aguarda a aba do plugin existente, sem tomar seu identificador.
            if(tab.Panels.Any(p=>p.Source.Id=="RMV1_FLOW_PANEL"))return;
            var source=new RibbonPanelSource{Id="RMV1_FLOW_PANEL",Title="Fluxos de projeto"};tab.Panels.Add(new RibbonPanel{Source=source});
            foreach(var item in new[]{("Detalhar\nautomático","RMV1F_AUTO"),("Fluxo e\nopções","RMV1F_CONFIG"),("Escolher\npeças","RMV1F_ESCOPO"),("Conferir\nplano","RMV1F_PLANEJAR"),("Completar\nmarcas","RMV1F_MARCAS")})
                source.Items.Add(new RibbonButton{Text=item.Item1,ShowText=true,ShowImage=true,Image=FlowIcons.For(item.Item2),LargeImage=FlowIcons.For(item.Item2),Size=RibbonItemSize.Large,CommandParameter=item.Item2,CommandHandler=new Handler(),ToolTip="Perfis separados e escopo salvo por DWG; detalhamento nativo do Advance Steel."});
        }
    }
    static class FlowIcons
    {
        public static System.Windows.Media.ImageSource For(string command)
        {
            string path=command=="RMV1F_MARCAS"?"M 3,5 L 19,5 L 29,16 L 19,27 L 3,27 Z M 8,10 L 8,11 M 14,12 L 14,22 M 10,17 L 20,17"
                :command=="RMV1F_AUTO"?"M 6,3 L 22,3 L 26,7 L 26,29 L 6,29 Z M 19,10 L 13,19 L 18,19 L 15,25 L 24,15 L 19,15 Z"
                :command=="RMV1F_CONFIG"?"M 4,8 L 28,8 M 4,16 L 28,16 M 4,24 L 28,24 M 10,4 L 10,12 M 22,12 L 22,20 M 14,20 L 14,28"
                :command=="RMV1F_ESCOPO"?"M 3,11 L 3,3 L 11,3 M 21,3 L 29,3 L 29,11 M 29,21 L 29,29 L 21,29 M 11,29 L 3,29 L 3,21 M 10,10 L 22,10 L 22,22 L 10,22 Z"
                :"M 4,3 L 26,3 L 26,29 L 4,29 Z M 9,10 L 12,13 L 19,7 M 9,21 L 12,24 L 20,16";
            var drawing=new System.Windows.Media.GeometryDrawing(null,new System.Windows.Media.Pen(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(218,177,68)),1.8),System.Windows.Media.Geometry.Parse(path));
            var image=new System.Windows.Media.DrawingImage(drawing);image.Freeze();return image;
        }
    }
}
