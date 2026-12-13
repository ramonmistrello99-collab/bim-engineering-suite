using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DocumentManagement;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using AsId=Autodesk.AdvanceSteel.CADLink.Database.ObjectId;

namespace RMV1
{
    public static class PlatformJob
    {
        public sealed class NumberingMarks
        {
            internal readonly Dictionary<string,string[]> Values=new(StringComparer.OrdinalIgnoreCase);
            internal readonly Dictionary<string,(AsId Id,string Identity)> Objects=new(StringComparer.OrdinalIgnoreCase);
            internal string Model;
            internal Guid ModelGuid;
            public int Count=>Values.Count;
            public int MarkedCount=>MarkedParts(Values);
        }
        static bool Included(AtomicElement part)=>part is not Autodesk.AdvanceSteel.Modelling.BoltPattern&&part is not Autodesk.AdvanceSteel.Modelling.WeldPattern;
        static string[] Marks(AtomicElement part)=>new[]{part.GetSinglePartPositionNumber()??"",part.GetMainPartPositionNumber(AtomicElement.eAssemblyLocation.kInShop)??""};
        public static Dictionary<string,string[]> ReadMarks(bool accessAlreadyOpen=false)
        {
            var result=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
            using var access=accessAlreadyOpen?null:new DocumentAccess(null,true);
            DatabaseManager.GetModelObjectIds(out AsId[] ids);
            foreach(var id in ids)
            {
                // 29/10/2026 (A-4): cada objeto aberto é descartado ao fim da volta, dentro do DocumentAccess. Wrapper largo para o
                // finalizador do GC fecha o objeto nativo fora de hora (suspeita do eNotOpenForWrite no Gerar após um Verificar).
                using var aberto=DatabaseManager.Open(id);
                if(aberto is not AtomicElement part)continue;
                if(!Included(part))continue;
                result.Add(part.Handle,Marks(part));
            }
            return result;
        }
        public static NumberingMarks CaptureNumberingMarks()
        {
            using var access=new DocumentAccess(null,true);
            var doc=AcApp.DocumentManager.MdiActiveDocument??throw new InvalidOperationException("Nenhum modelo ativo para conferir a numeração.");
            var snapshot=new NumberingMarks{Model=Path.GetFullPath(doc.Name),ModelGuid=Guid.Parse(doc.Database.FingerprintGuid.ToString())};
            DatabaseManager.GetModelObjectIds(out AsId[] ids);
            foreach(var id in ids)
            {
                using var aberto=DatabaseManager.Open(id);
                if(aberto is not AtomicElement part||!Included(part))continue;
                snapshot.Values.Add(part.Handle,Marks(part));
                snapshot.Objects.Add(part.Handle,(id,part.GetUniqueId().ToString()));
            }
            if(snapshot.Count==0)throw new InvalidOperationException("Nenhuma peça pôde ser lida para proteger a numeração. A numeração não foi solicitada.");
            return snapshot;
        }
        public static void RequireNumberingMarksUnchanged(NumberingMarks before)
        {
            if(before==null)return;
            var doc=AcApp.DocumentManager.MdiActiveDocument;
            if(doc==null||!Guid.TryParse(doc.Database.FingerprintGuid.ToString(),out var currentGuid)||currentGuid!=before.ModelGuid||!Path.GetFullPath(doc.Name).Equals(before.Model,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("O modelo ativo mudou durante a numeração; resultado não confirmado.");
            // EqualParts can refresh native access. Retain IDs, never wrappers, and reopen in a fresh read scope.
            // Do not infer deletion from a global enumeration inside the original numbering write scope.
            using var access=new DocumentAccess(null,true);
            var after=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
            foreach(var pair in before.Objects)
            {
                using var aberto=DatabaseManager.Open(pair.Value.Id);
                if(aberto is not AtomicElement part||!Included(part)||!part.Handle.Equals(pair.Key,StringComparison.OrdinalIgnoreCase)||part.GetUniqueId().ToString()!=pair.Value.Identity)
                    throw new InvalidOperationException("Não foi possível confirmar a identidade da peça "+pair.Key+" após numerar. Confira o modelo antes de gerar novamente.");
                after.Add(pair.Key,Marks(part));
            }
            CheckMarks(before.Values,after,true);
        }
        static bool Valid(string s)=>RMV1.Fluxos.FlowPolicy.ValidMark(s);
        public static int MarkedParts(Dictionary<string,string[]> values)=>values.Values.Count(v=>v.Any(Valid));
        public static void RequireMarksUnchanged(Dictionary<string,string[]> before,bool accessAlreadyOpen=false)
        {
            if(before==null)return;
            var after=ReadMarks(accessAlreadyOpen);
            if(before.Count>0&&after.Count==0)throw new InvalidOperationException("A releitura não encontrou peças do modelo para conferir as marcas. Resultado não confirmado; confira o modelo antes de gerar novamente.");
            CheckMarks(before,after,false);
        }
        static void CheckMarks(Dictionary<string,string[]> before,Dictionary<string,string[]> after,bool numeracaoNaoGravada)
        {
            var changes=new List<string>();
            foreach(var pair in before)
            {
                if(!after.TryGetValue(pair.Key,out var now)){changes.Add(pair.Key+": peça removida");continue;}
                for(int i=0;i<2;i++)if(Valid(pair.Value[i])&&pair.Value[i]!=now[i])changes.Add(pair.Key+": "+pair.Value[i]+" -> "+now[i]);
            }
            if(changes.Count>0)throw new InvalidOperationException(RMV1.Fluxos.FlowTextos.PreservacaoDeMarcas(changes,numeracaoNaoGravada));   // 29/10/2026: diz o que houve e o que fazer
        }
        public static object Start(bool materialsOnly=false)=>PlatformExecutor.Start(materialsOnly?"materials":"generate");
        public static object Status()=>PlatformExecutor.Status();
    }
}
