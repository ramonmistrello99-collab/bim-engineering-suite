using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace RMV1
{
    public static class NativeReview
    {
        // Uses the existing geometric reviewer: native views, dimension lines,
        // annotations and detail boundaries. Never changes a drawing or its scale.
        public static object Run(string config,string output)
        {
            using var cfg=JsonDocument.Parse(File.ReadAllText(config));string dir=cfg.RootElement.GetProperty("detalhes").GetString();
            var files=Directory.GetFiles(dir,"*.dwg").OrderBy(x=>x).ToArray();
            var hashes=files.ToDictionary(f=>f,Runtime.Hash,StringComparer.OrdinalIgnoreCase);
            string spec=Path.Combine(output,"review-spec.json"),result=Path.Combine(output,"native-drawing-review.json");
            Runtime.Save(spec,new{itens=files.Select(f=>new{arquivo=f,conjunto=Path.GetFileName(f).Contains("Assembl",StringComparison.OrdinalIgnoreCase)||Path.GetFileName(f).StartsWith("10")}),saida=result});
            string log=Base.Desenho.Desenhista.RevisarCotas(spec);
            foreach(var f in files)if(Runtime.Hash(f)!=hashes[f])throw new InvalidOperationException("A conferência alterou uma prancha; entrega permanece em preparação: "+f);
            using var review=JsonDocument.Parse(File.ReadAllText(result));var sheets=review.RootElement.GetProperty("folhas").EnumerateArray().ToArray();
            if(sheets.Length!=files.Length||log.Contains("ERRO",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("A revisão geométrica não leu todas as pranchas: "+log);
            int issues=sheets.Sum(s=>s.GetProperty("problemas").GetArrayLength());
            Runtime.Save(Path.Combine(output,"review-hashes.json"),new{drawingCount=files.Length,issues,readOnlyVerified=true,drawings=hashes,report=result});
            return new{drawingCount=files.Length,issues,readOnlyVerified=true,report=result};
        }
    }
}
