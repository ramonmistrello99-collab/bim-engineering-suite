// R.M.V1: regras do grupo "planificacao" (folhas FP das chapas de caldeiraria PAGCH). Sem AutoCAD/Advance Steel: testável offline.
// As folhas FP não são derivados nativos do AS: são desenhadas pelo Detalhamento (PAG_Chapas) e registradas numa evidência própria
// (<saída do perfil>\planificacao.json) com código, hash e marcas de cada folha. Não entram na lista de materiais (sem BOM nas FP),
// mas entram na conferência (cobertura das marcas PAGCH + hash) e na entrega (PDF, DWG, lista de documentos) depois do grupo chapas.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RMV1
{
    public sealed class FpSheet
    {
        public string File {get;set;}="";
        public string Code {get;set;}="";
        public string Sha256 {get;set;}="";
        public List<string> Marks {get;set;}=new();
    }
    /// <summary>Massa pela planificação (gerador: _planificacao_massas.json): área líquida do NC x espessura x densidade.</summary>
    public sealed class FpMass
    {
        [System.Text.Json.Serialization.JsonPropertyName("marca")] public string Mark {get;set;}="";
        [System.Text.Json.Serialization.JsonPropertyName("nc")] public string Nc {get;set;}="";
        [System.Text.Json.Serialization.JsonPropertyName("area_m2")] public double AreaM2 {get;set;}
        [System.Text.Json.Serialization.JsonPropertyName("esp_mm")] public double ThicknessMm {get;set;}
        [System.Text.Json.Serialization.JsonPropertyName("mat")] public string Material {get;set;}="";
        [System.Text.Json.Serialization.JsonPropertyName("densidade_kg_m3")] public double DensityKgM3 {get;set;}
        [System.Text.Json.Serialization.JsonPropertyName("massa_kg")] public double MassKg {get;set;}
        [System.Text.Json.Serialization.JsonPropertyName("origem")] public string Source {get;set;}="";
    }
    /// <summary>NC DSTV-DXF da marca (produto de fabricação da caldeiraria), registrado com hash na geração.</summary>
    public sealed class FpNc
    {
        public string Mark {get;set;}="";
        public string File {get;set;}="";
        public string Sha256 {get;set;}="";
    }
    /// <summary>Folha do arranjo geral do tanque (DM-nn) registrada em arranjo.json (gravada por RMV1_Runtime.ArranjoTanque.cs).</summary>
    public sealed class ArranjoFolha
    {
        public string File{get;set;}="";public string Code{get;set;}="";public string Sha256{get;set;}="";
        /// <summary>Título do carimbo/emissão; vazio = "ARRANJO GERAL - PLANTA, ELEVAÇÕES E ISOMÉTRICA" (evidências antigas continuam válidas).</summary>
        public string Title{get;set;}="";
    }
    /// <summary>Evidência do arranjo geral do tanque: arquivo, código e hash de cada folha + impressão digital das peças do plano.</summary>
    public sealed class ArranjoEvidencia
    {
        public string Contract{get;set;}="rmv1.arranjo";
        public int SchemaVersion{get;set;}=1;
        public string ModelPath{get;set;}="";
        public string PlanFingerprint{get;set;}="";
        public string Scale{get;set;}="";
        public int Objects{get;set;}
        public List<string> OutsideBody{get;set;}=new();
        public List<ArranjoFolha> Sheets{get;set;}=new();
        public string GeneratedUtc{get;set;}="";
        public string Log{get;set;}="";
    }
    public sealed class FpEvidence
    {
        /// <summary>Erros bloqueantes do gerador (_planificacao_erros.json), ex.: furo de tubo menor que o Ø pedido ou (28/10/2026)
        /// "ref"/"raio" faltando no plano ou "ref" desconhecido.</summary>
        public List<string> Errors {get;set;}=new();
        public List<FpMass> Masses {get;set;}=new();
        public List<FpNc> NcFiles {get;set;}=new();
        public string Contract {get;set;}=PlanificacaoPolicy.Contract;
        public int SchemaVersion {get;set;}=1;
        public string Kind {get;set;}=PlanificacaoPolicy.Kind;
        public string Prefix {get;set;}=PlanificacaoPolicy.Prefix;
        public string Folder {get;set;}="";
        public string ModelPath {get;set;}="";
        public string ModelSha256 {get;set;}="";
        public List<string> ExpectedMarks {get;set;}=new();
        public List<FpSheet> Sheets {get;set;}=new();
        public string GeneratedUtc {get;set;}="";
        public string Log {get;set;}="";
    }
    public static class PlanificacaoPolicy
    {
        public const string Kind="planificacao",Prefix="FP",Title="Planificação de chapas - caldeiraria",Contract="rmv1.planificacao",Tag="PAGCH:";
        static readonly Regex CodeRx=new(@"^FP-\d{2,}$",RegexOptions.CultureInvariant),TitleRx=new(@"^MARCA\s+(\S+)\s+\(",RegexOptions.CultureInvariant);
        /// <summary>Folhas FP não levam lista de materiais nem readback de BOM; o hash do arquivo continua conferido.</summary>
        /// <summary>Tipo do arranjo geral do tanque (DM-nn) na emissão; o mesmo "montagem" de SHEET_KINDS em emissao_rmv1.py.</summary>
        public const string ArranjoKind="montagem";
        public static bool IsBomExempt(string kind)=>kind==Kind||kind==ArranjoKind;   // FP e arranjo geral (DM) não levam lista de materiais
        /// <summary>Conferência do arranjo geral na emissão: a seleção deve ser exatamente a da evidência (arquivo, código, hash), como as folhas FP.</summary>
        public static List<string> ArranjoEmissionIssues(ArranjoEvidencia e,IEnumerable<(string File,string Code,string Sha256)> selected)
        {
            var issues=new List<string>();var sel=selected.ToList();
            if(e==null){if(sel.Count>0)issues.Add("Folhas de arranjo geral selecionadas sem evidência de registro.");return issues;}
            var reg=e.Sheets.ToDictionary(s=>Path.GetFullPath(s.File),StringComparer.OrdinalIgnoreCase);
            foreach(var s in sel)
                if(!reg.TryGetValue(Path.GetFullPath(s.File),out var r)||!string.Equals(r.Code,s.Code,StringComparison.OrdinalIgnoreCase)||!string.Equals(r.Sha256,s.Sha256,StringComparison.OrdinalIgnoreCase))
                    issues.Add("Folha de arranjo geral fora do registro/código/hash: "+s.File);
            if(sel.Count!=reg.Count)issues.Add("A emissão deve levar todas as folhas de arranjo geral registradas.");
            return issues;
        }
        public static string Folder(string model)=>Path.Combine(Path.GetDirectoryName(model)??"",Path.GetFileNameWithoutExtension(model),"Planificacao");
        static JsonDocument Json(string file)=>JsonDocument.Parse(System.IO.File.ReadAllText(file));
        /// <summary>Folhas da última geração: _planificacao_tabelas.json (arquivo + DRAWING_NO) e marcas pelos títulos de _planificacao_ops.json.</summary>
        public static List<FpSheet> ReadSheets(string folder)
        {
            string tab=Path.Combine(folder,"_planificacao_tabelas.json"),ops=Path.Combine(folder,"_planificacao_ops.json");
            if(!System.IO.File.Exists(tab)||!System.IO.File.Exists(ops))return new();
            var marks=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);
            using(var d=Json(ops))foreach(var s in d.RootElement.EnumerateArray())
            {
                var list=new List<string>();
                foreach(var op in s.GetProperty("ops").EnumerateArray())
                    if(op.TryGetProperty("op",out var o)&&o.GetString()=="titulo"){var m=TitleRx.Match(op.GetProperty("txt").GetString()??"");if(m.Success)list.Add(m.Groups[1].Value);}
                marks[Path.GetFullPath(s.GetProperty("arquivo").GetString())]=list;
            }
            var r=new List<FpSheet>();
            using(var d=Json(tab))foreach(var s in d.RootElement.EnumerateArray())
            {
                string file=Path.GetFullPath(s.GetProperty("arquivo").GetString());
                string code=s.TryGetProperty("atributos",out var at)&&at.TryGetProperty("DRAWING_NO",out var dn)?dn.GetString()??"":"";
                r.Add(new FpSheet{File=file,Code=code,Marks=marks.TryGetValue(file,out var l)?l:new()});
            }
            return r;
        }
        /// <summary>Marcas esperadas: chapas PAGCH do detalhe (chapas.detalhe.json) com marca; com escopo, só as do escopo.</summary>
        public static List<string> ExpectedMarks(string detalheJson,ICollection<string> scopeHandles)
        {
            var set=new SortedSet<string>(StringComparer.Ordinal);
            using var d=Json(detalheJson);
            foreach(var it in d.RootElement.EnumerateArray())
            {
                string marca=it.TryGetProperty("marca",out var m)?m.GetString()??"":"",handle=it.TryGetProperty("handle",out var h)?h.GetString()??"":"";
                if(marca.Trim()=="")continue;
                if(scopeHandles!=null&&!scopeHandles.Contains(handle,StringComparer.OrdinalIgnoreCase))continue;
                set.Add(marca.Trim());
            }
            return set.ToList();
        }
        public static List<string> Covered(FpEvidence e)=>e.Sheets.SelectMany(s=>s.Marks).Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToList();
        /// <summary>Pendências da evidência FP: códigos, arquivos/hash, cobertura das marcas e prefixo distinto dos grupos nativos.</summary>
        public static List<string> Issues(FpEvidence e,Func<string,string> hash,IEnumerable<string> nativePrefixes)
        {
            var issues=new List<string>();
            if(e==null||e.Contract!=Contract||e.Kind!=Kind){issues.Add("Evidência das folhas de planificação ausente ou de outro contrato.");return issues;}
            if(nativePrefixes.Any(p=>string.Equals(p,Prefix,StringComparison.OrdinalIgnoreCase)))issues.Add("Prefixo FP já usado por um grupo nativo; altere a sequência de pranchas.");
            if(e.Sheets.Count==0)issues.Add("Nenhuma folha de planificação registrada.");
            foreach(var g in e.Sheets.GroupBy(s=>s.Code,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1))issues.Add("Código FP repetido: "+g.Key);
            foreach(var s in e.Sheets)
            {
                if(!CodeRx.IsMatch(s.Code))issues.Add("Código de folha de planificação inválido: '"+s.Code+"' ("+Path.GetFileName(s.File)+").");
                if(!System.IO.File.Exists(s.File))issues.Add(s.Code+": folha de planificação ausente: "+s.File);
                else if(!string.Equals(hash(s.File),s.Sha256,StringComparison.OrdinalIgnoreCase))issues.Add(s.Code+": folha de planificação alterada depois do registro; gere novamente.");
                if(s.Marks.Count==0)issues.Add(s.Code+": folha sem marcas nos títulos.");
            }
            var covered=Covered(e);
            var missing=e.ExpectedMarks.Except(covered,StringComparer.Ordinal).ToList();
            if(missing.Count>0)issues.Add("Chapas PAGCH sem folha de planificação: "+string.Join(", ",missing));
            if(e.ExpectedMarks.Count==0)issues.Add("Nenhuma chapa PAGCH com marca no detalhe; numere as chapas antes de detalhar.");
            issues.AddRange(e.Errors??new());      // trava do gerador (furo de tubo menor que o pedido): bloqueia a entrega
            return issues;
        }
        /// <summary>Ordem dos grupos para entrega: a dos nativos com "planificacao" logo depois de "chapas" (no fim se não houver chapas).</summary>
        public static List<string> KindOrder(IEnumerable<string> nativeKinds)
        {
            var r=nativeKinds.Where(k=>k!=Kind).ToList();int i=r.IndexOf("chapas");if(i<0)i=r.IndexOf("pecas");r.Insert(i<0?r.Count:i+1,Kind);return r;
        }
        public static List<T> Order<T>(IEnumerable<T> sheets,Func<T,string> kind,IEnumerable<string> nativeKinds)
        {
            var order=KindOrder(nativeKinds);
            return sheets.Select((s,i)=>(s,i)).OrderBy(x=>{int k=order.IndexOf(kind(x.s));return k<0?int.MaxValue:k;}).ThenBy(x=>x.i).Select(x=>x.s).ToList();
        }
        /// <summary>Conferência das FP na emissão: a seleção deve ser exatamente a da evidência (arquivo, código, hash) e cobrir as marcas.</summary>
        public static List<string> EmissionIssues(FpEvidence e,IEnumerable<(string File,string Code,string Sha256)> selected)
        {
            var issues=new List<string>();var sel=selected.ToList();
            if(e==null){if(sel.Count>0)issues.Add("Folhas de planificação selecionadas sem evidência de registro.");return issues;}
            var reg=e.Sheets.ToDictionary(s=>Path.GetFullPath(s.File),StringComparer.OrdinalIgnoreCase);
            foreach(var s in sel)
                if(!reg.TryGetValue(Path.GetFullPath(s.File),out var r)||!string.Equals(r.Code,s.Code,StringComparison.OrdinalIgnoreCase)||!string.Equals(r.Sha256,s.Sha256,StringComparison.OrdinalIgnoreCase))
                    issues.Add("Folha de planificação fora do registro/hash/código: "+s.File);
            if(sel.Count!=reg.Count)issues.Add("A emissão deve levar todas as folhas de planificação registradas ("+reg.Count+"), selecionadas "+sel.Count+".");
            var missing=e.ExpectedMarks.Except(Covered(e),StringComparer.Ordinal).ToList();
            if(missing.Count>0||e.ExpectedMarks.Count==0)issues.Add("Cobertura das chapas PAGCH incompleta nas folhas de planificação.");
            issues.AddRange(e.Errors??new());
            return issues;
        }
        /// <summary>NC de cada marca: o arquivo indicado pelo gerador (massas.nc) na pasta DSTV\NC ao lado de Planificacao.</summary>
        public static List<FpNc> NcFiles(string planFolder,IEnumerable<FpMass> masses,Func<string,string> hash)
        {
            string nc=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(planFolder))??"","DSTV","NC");
            return masses.Where(m=>!string.IsNullOrWhiteSpace(m.Nc)).GroupBy(m=>m.Mark,StringComparer.Ordinal)
                .Select(g=>{string f=Path.Combine(nc,Path.GetFileName(g.First().Nc));return new FpNc{Mark=g.Key,File=f,Sha256=System.IO.File.Exists(f)?hash(f):""};})
                .OrderBy(x=>x.Mark,StringComparer.Ordinal).ToList();
        }
        /// <summary>Pendências dos NC: toda marca esperada com NC registrado, existente e sem alteração.</summary>
        public static List<string> NcIssues(FpEvidence e,Func<string,string> hash)
        {
            var r=new List<string>();var byMark=e.NcFiles.ToDictionary(x=>x.Mark,StringComparer.Ordinal);
            foreach(var m in e.ExpectedMarks)
            {
                if(!byMark.TryGetValue(m,out var n)||string.IsNullOrEmpty(n.Sha256))r.Add("Marca "+m+": NC DSTV-DXF não registrado nas folhas de planificação; gere novamente.");
                else if(!System.IO.File.Exists(n.File))r.Add("Marca "+m+": NC ausente: "+n.File);
                else if(!string.Equals(hash(n.File),n.Sha256,StringComparison.OrdinalIgnoreCase))r.Add("Marca "+m+": NC alterado depois do registro; gere novamente.");
            }
            return r;
        }
        /// <summary>Erros bloqueantes da última geração (_planificacao_erros.json: {"erros":[{"msg":...}]}). Arquivo ilegível = erro
        /// (não deixa passar uma trava que não foi lida); ausente = gerador antigo, sem erros.</summary>
        public static List<string> ReadErrors(string folder)
        {
            string f=Path.Combine(folder,"_planificacao_erros.json");var r=new List<string>();
            if(!System.IO.File.Exists(f))return r;
            try
            {
                using var d=Json(f);
                foreach(var x in d.RootElement.GetProperty("erros").EnumerateArray())
                    r.Add(x.TryGetProperty("msg",out var m)&&!string.IsNullOrWhiteSpace(m.GetString())?m.GetString():"Erro da planificação: "+x.GetRawText());
            }
            catch(Exception ex){r.Add("Erros da planificação ilegíveis ("+Path.GetFileName(f)+"): "+ex.Message+"; gere novamente.");}
            return r;
        }
        public static List<FpMass> ReadMasses(string folder)
        {
            string f=Path.Combine(folder,"_planificacao_massas.json");
            return System.IO.File.Exists(f)?JsonSerializer.Deserialize<List<FpMass>>(System.IO.File.ReadAllText(f))??new():new();
        }
        /// <summary>Massa unitária pela planificação para a marca (null quando não há valor positivo e coerente).</summary>
        public static double? MassFor(FpEvidence e,string mark)
        {
            var m=e?.Masses.Where(x=>x.Mark==mark&&x.Source==Kind&&x.MassKg>0&&x.AreaM2>0&&x.ThicknessMm>0&&x.DensityKgM3>1000).ToList();
            if(m==null||m.Count==0)return null;
            double v=m[0].MassKg;return m.All(x=>Math.Abs(x.MassKg-v)<1e-6)?v:null;
        }
        /// <summary>Modelo movido (mesmo nome de DWG, outra pasta): troca o prefixo da pasta antiga do modelo pela atual em todos os
        /// caminhos da evidência (folhas, NC, pasta). Os hashes continuam valendo (arquivos movidos intactos).</summary>
        public static bool Rebase(FpEvidence e,string currentModel)
        {
            if(e==null||string.IsNullOrWhiteSpace(e.ModelPath)||string.IsNullOrWhiteSpace(currentModel))return false;
            string a=Path.GetFullPath(e.ModelPath),b=Path.GetFullPath(currentModel);
            if(string.Equals(a,b,StringComparison.OrdinalIgnoreCase)||!string.Equals(Path.GetFileName(a),Path.GetFileName(b),StringComparison.OrdinalIgnoreCase))return false;
            string od=Path.GetDirectoryName(a)+Path.DirectorySeparatorChar,nd=Path.GetDirectoryName(b)+Path.DirectorySeparatorChar;
            string R(string p)=>!string.IsNullOrEmpty(p)&&p.StartsWith(od,StringComparison.OrdinalIgnoreCase)?nd+p.Substring(od.Length):p;
            e.Folder=R(e.Folder);foreach(var s in e.Sheets)s.File=R(s.File);foreach(var n in e.NcFiles)n.File=R(n.File);e.ModelPath=currentModel;
            return true;
        }
        public static FpEvidence Load(string file)=>System.IO.File.Exists(file)?JsonSerializer.Deserialize<FpEvidence>(System.IO.File.ReadAllText(file)):null;
    }
}
