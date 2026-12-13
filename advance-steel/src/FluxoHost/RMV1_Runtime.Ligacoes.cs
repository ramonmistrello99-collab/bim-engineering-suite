// RMV1_Runtime.Ligacoes.cs - AS RM 1.1: inventário nativo de FIXADORES e SOLDAS para a emissão (30/10/2026, tanque).
// Antes: MaterialsRequest.FastenerInventoryVerified / WeldInventoryVerified nunca eram marcados por código nenhum; toda emissão ficava com
// "FIXADORES: inventário nativo ... ainda não conferido" e "SOLDAS: ... ainda não conferido" para sempre (a pessoa não tinha comando para tirar).
// Agora o plugin lê o modelo: acha todo conector nativo (ScrewBoltPattern = fixador; WeldPattern/WeldPoint/WeldLine = solda; outro Connector =
// ligação não mapeada), liga cada um às peças do escopo pelo GetConnectedObjects da própria peça (kInShop e kOnSite) e só declara "conferido"
// quando TODO conector do modelo foi alcançado por alguma peça do escopo. Conector solto ou ligado só a peça fora do escopo vira
// LIGACAO_NAO_MAPEADA (a emissão segue bloqueada, como antes, mas agora com o objeto nomeado). Zero parafusos = zero fixadores conferidos.
// A impressão digital cobre tipo, handle e peças ligadas de cada conector: mudou a ligação, o inventário deixa de valer.
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AdvanceSteel.Modelling;
using RMV1.Materials;
using AsId=Autodesk.AdvanceSteel.CADLink.Database.ObjectId;
using Loc=Autodesk.AdvanceSteel.ConstructionTypes.AtomicElement.eAssemblyLocation;

namespace RMV1
{
    public sealed class ConnectionInventoryResult
    {
        public int Fasteners,Welds,Others;
        public bool FastenersVerified,WeldsVerified;
        public string Fingerprint="";
        public List<string> Unmapped=new();
    }
    public static partial class Runtime
    {
        /// <summary>Kind do conector: "fixador", "solda" ou "outro".</summary>
        static string ConnectorKind(FilerObject o)=>o is ScrewBoltPattern?"fixador":(o is WeldPattern||o is WeldPoint||o is WeldLine)?"solda":"outro";
        /// <param name="scope">handles das peças do escopo (o que vai para as pranchas)</param>
        public static ConnectionInventoryResult ConnectionInventory(IEnumerable<string> scope)
        {
            var result=new ConnectionInventoryResult();
            var inScope=new HashSet<string>(scope??Enumerable.Empty<string>(),StringComparer.OrdinalIgnoreCase);
            var all=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);                       // conector -> kind
            var reached=new Dictionary<string,SortedSet<string>>(StringComparer.OrdinalIgnoreCase);        // conector -> peças do escopo ligadas
            DatabaseManager.GetModelObjectIds(out AsId[] ids);
            using(var access=new DocumentAccess(null,true))
            {
                foreach(var id in ids)
                {
                    using var aberto=DatabaseManager.Open(id);   // descartado ao fim da volta (A-4)
                    if(aberto is Connector||ConnectorKind(aberto)!="outro"){all[aberto.Handle]=ConnectorKind(aberto);continue;}   // por tipo: WeldPoint/WeldLine podem não derivar de Connector
                    if(!(aberto is AtomicElement part)||!inScope.Contains(part.Handle))continue;
                    foreach(var location in new[]{Loc.kInShop,Loc.kOnSite})
                    {
                        IEnumerable<AsId> linked=null;try{part.GetConnectedObjects(out linked,location);}catch{continue;}   // peça sem ligações legíveis: segue (como Escada.cs)
                        foreach(var link in linked??Enumerable.Empty<AsId>())
                        {
                            using var child=DatabaseManager.Open(link);
                            if(!(child is Connector||ConnectorKind(child)!="outro"))continue;var c=child;
                            if(!all.ContainsKey(c.Handle))all[c.Handle]=ConnectorKind(c);
                            if(!reached.TryGetValue(c.Handle,out var set))reached[c.Handle]=set=new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                            set.Add(part.Handle);
                        }
                    }
                }
            }
            foreach(var c in all)
            {
                if(c.Value=="fixador")result.Fasteners++;else if(c.Value=="solda")result.Welds++;else result.Others++;
                if(!reached.ContainsKey(c.Key))result.Unmapped.Add(c.Key);
            }
            result.Unmapped=result.Unmapped.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToList();
            // Conferido = todo conector do tipo foi alcançado por peça do escopo e não há conector de tipo desconhecido solto.
            bool Complete(string kind)=>all.Where(c=>c.Value==kind).All(c=>reached.ContainsKey(c.Key));
            bool noOthers=all.Where(c=>c.Value=="outro").All(c=>reached.ContainsKey(c.Key));
            result.FastenersVerified=Complete("fixador")&&noOthers;
            result.WeldsVerified=Complete("solda")&&noOthers;
            result.Fingerprint=Digest(string.Join("\n",all.OrderBy(c=>c.Key,StringComparer.OrdinalIgnoreCase).Select(c=>c.Value+"|"+c.Key+"|"+(reached.TryGetValue(c.Key,out var s)?string.Join(",",s):"-"))));
            return result;
        }
        /// <summary>
        /// Conjuntos de parafusos do modelo (ScrewBoltPattern, inclusive chumbadores) para o QUADRO DE FIXAÇÕES do arranjo geral (30/10/2026): norma, classe,
        /// diâmetro, comprimento, quantidade, local (oficina/campo) e massa, como o AS informa. Propriedade ilegível vira vazio/0 (não derruba a lista).
        /// </summary>
        public static List<MaterialsAdapter.FastenerLine> FastenerLines()
        {
            var result=new List<MaterialsAdapter.FastenerLine>();
            DatabaseManager.GetModelObjectIds(out AsId[] ids);
            using(var access=new DocumentAccess(null,true))
            {
                foreach(var id in ids??Array.Empty<AsId>())
                {
                    using var aberto=DatabaseManager.Open(id);   // descartado ao fim da volta (A-4)
                    if(aberto is not ScrewBoltPattern bolt)continue;
                    T Try<T>(Func<T> f,T d){try{return f();}catch{return d;}}
                    result.Add(new MaterialsAdapter.FastenerLine{Diameter=Try(()=>bolt.ScrewDiameter,0.0),Length=Try(()=>bolt.ScrewLength,0.0),Standard=Try(()=>bolt.Standard,"")??"",Grade=Try(()=>bolt.Grade,"")??"",
                        Assembly=Try(()=>bolt.BoltAssembly,"")??"",OnSite=Try(()=>bolt.AssemblyLocation==Loc.kOnSite,false),Count=Math.Max(0,Try(()=>bolt.NumberOfScrews,0)),WeightKg=Try(()=>bolt.GetWeight()/1000.0,0.0)});
                }
            }
            return result;
        }
        /// <summary>Preenche no pedido de materiais o que o inventário nativo conferiu (ver acima).</summary>
        static void ApplyConnectionInventory(MaterialsRequest request,IEnumerable<string> scope)
        {
            var inv=ConnectionInventory(scope);
            request.FastenerInventoryVerified=inv.FastenersVerified;request.WeldInventoryVerified=inv.WeldsVerified;
            request.ConnectionInventoryFingerprint=inv.Fingerprint;request.UnmappedConnectionHandles=inv.Unmapped;
        }
    }
}
