// AS RM 2.0 (08/11/2026) - MCP, fase F3: correções finas nas FOLHAS (DWG das pranchas) pela IA, com o mesmo motor que o fluxo usa
// para os ajustes da revisão do Claude (Desenhista.CorrigirRevisao, base/Revisao/PAG_RevCorrigir.cs): só o objeto apontado, só se o
// lugar novo estiver livre (ou o lugar livre mais perto, até 6 mm em volta, sem passar de 15 mm), rótulo do AS com a ponta presa na
// peça, cota apagada só se for REPETIDA. Antes de cada correção a folha é copiada (folha_desfazer volta a cópia). O PDF da folha
// sai pela publicação do plugin (Desenhista.Publicar), sem abrir a folha na tela, para a IA conferir o resultado.
// A correção abre a folha no editor do AS por alguns segundos (os objetos do AS só andam com a folha aberta) e volta ao documento
// que estava ativo - por isso só roda com o AS livre e com a permissão do usuário (ferramenta de escrita).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using RMV1.Base.Desenho;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace RMV1.Mcp
{
    static class McpFolhas
    {
        static readonly HashSet<string> Tipos=new(StringComparer.Ordinal){"mover_texto","mover_numero_cota","mover_linha_cota","apagar_cota","apagar_marca","trocar_marcas"};
        // 08/11/2026 (usuário: "continua sendo espremidos ... organizar essas marcas?"): 40 mm para levar as marcas de uma região apertada
        // até uma coluna no espaço livre. O motor aceita o lugar exato pedido se estiver livre; a busca do lugar livre mais perto continua
        // limitada a 15 mm (PAG_RevCorrigir.cs), então um pedido longo só é aplicado se o destino exato estiver livre.
        // 11/11/2026 (usuário: "organize melhor essas marcas ... não está tendo como ver a seta"): o TEXTO de uma marca pode ir até 120 mm
        // (coluna fora de uma vista de ~100 mm, como o fluxo faz com organizar_marcas.py); número e linha de cota continuam em 40 mm.
        const double MaxMove=40,MaxMoveTexto=120;const int MaxAjustes=40;
        static string PastaBackup=>Path.Combine(McpHost.Pasta,"backup_folhas");
        static readonly JsonSerializerOptions JsonOpt=new(){WriteIndented=true};

        /// <summary>Arquivo da folha: caminho do DWG, ou código (DF-02) / nome ("Sheet 002") procurado na pasta Details do modelo ativo.</summary>
        internal static string ResolverFolha(string f)
        {
            f=(f??"").Trim().Trim('"');
            if(f.Length==0)throw new RecusaMcp("Informe a folha (caminho do DWG, código como DF-02 ou nome como \"Sheet 002\").");
            if(File.Exists(f))return Path.GetFullPath(f);
            string modelo=AcApp.DocumentManager.MdiActiveDocument?.Name??"";
            string det=Path.Combine(Path.GetDirectoryName(modelo)??"",Path.GetFileNameWithoutExtension(modelo),"Details");
            if(!Directory.Exists(det))throw new RecusaMcp("Folha não achada: "+f+" (e não há pasta Details do modelo ativo em "+det+").");
            var dwgs=Directory.GetFiles(det,"*.dwg");
            var achados=dwgs.Where(d=>{string c="";try{c=Runtime.DrawingCode(d);}catch{}return string.Equals(c,f,StringComparison.OrdinalIgnoreCase);}).ToList();
            if(achados.Count==0)achados=dwgs.Where(d=>Path.GetFileNameWithoutExtension(d).StartsWith(f,StringComparison.OrdinalIgnoreCase)).ToList();
            if(achados.Count!=1)throw new RecusaMcp(achados.Count==0?"Folha "+f+" não achada em "+det:"Mais de uma folha casa com "+f+": "+string.Join(", ",achados.Select(Path.GetFileName)));
            return achados[0];
        }
        static bool AbertaNoEditor(string arq)=>AcApp.DocumentManager.Cast<Autodesk.AutoCAD.ApplicationServices.Document>()
            .Any(d=>string.Equals(Path.GetFullPath(d.Name),arq,StringComparison.OrdinalIgnoreCase));

        [Ferramenta("folha_corrigir",Escrita=true,PodeSemSalvar=true,Contexto=Contexto.Sessao,EsperaMaximaS=180)]
        static object Corrigir(JsonElement a)
        {
            string arq=ResolverFolha(A.Texto(a,"folha"));
            if(AbertaNoEditor(arq))throw new RecusaMcp("A folha "+Path.GetFileName(arq)+" está aberta no AS (talvez com alterações do usuário): feche-a antes; nada foi feito.");
            if(!a.TryGetProperty("ajustes",out var lista)||lista.ValueKind!=JsonValueKind.Array||lista.GetArrayLength()==0)throw new RecusaMcp("Informe 'ajustes' (lista).");
            if(lista.GetArrayLength()>MaxAjustes)throw new RecusaMcp($"No máximo {MaxAjustes} ajustes por chamada.");
            var ajustes=new List<object>();int n=0;
            foreach(var x in lista.EnumerateArray())
            {
                n++;string tipo=A.Texto(x,"tipo")??"",alvo=(A.Texto(x,"alvo")??"").Trim(),alvo2=(A.Texto(x,"alvo2")??"").Trim();
                if(!Tipos.Contains(tipo))throw new RecusaMcp($"Ajuste {n}: tipo deve ser {string.Join(", ",Tipos)}.");
                if(alvo.Length==0)throw new RecusaMcp($"Ajuste {n}: informe 'alvo' (o texto ou o número da cota como aparece na folha).");
                if(tipo=="trocar_marcas"&&alvo2.Length==0)throw new RecusaMcp($"Ajuste {n}: trocar_marcas precisa de 'alvo2'.");
                var cx=A.Lista(x,"caixa_mm").Select(s=>double.TryParse(s,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var v)?v:double.NaN).ToList();
                if(cx.Count!=4||cx.Any(double.IsNaN))throw new RecusaMcp($"Ajuste {n}: 'caixa_mm' = [x0,y0,x1,y1] em mm do papel (origem inferior esquerda), como texto_da_folha devolve.");
                double dx=A.Num(x,"dx",0),dy=A.Num(x,"dy",0),d=A.Num(x,"d",0);
                double lim=tipo=="mover_texto"?MaxMoveTexto:MaxMove;
                if(Math.Abs(dx)>lim||Math.Abs(dy)>lim||Math.Abs(d)>lim)throw new RecusaMcp($"Ajuste {n}: deslocamento acima de {lim} mm.");
                if((tipo=="mover_texto"||tipo=="mover_numero_cota")&&Math.Abs(dx)<0.1&&Math.Abs(dy)<0.1)throw new RecusaMcp($"Ajuste {n}: informe dx/dy.");
                if(tipo=="mover_linha_cota"&&Math.Abs(d)<0.1)throw new RecusaMcp($"Ajuste {n}: mover_linha_cota precisa de 'd' (mm, perpendicular à cota).");
                ajustes.Add(new{problema="M"+n,arquivo=arq,folha=Path.GetFileNameWithoutExtension(arq),tipo,alvo,alvo2=alvo2.Length>0?alvo2:null,
                    r=new[]{Math.Min(cx[0],cx[2]),Math.Min(cx[1],cx[3]),Math.Max(cx[0],cx[2]),Math.Max(cx[1],cx[3])},dx,dy,d,motivo=A.Texto(x,"motivo","")});
            }
            // cópia da folha antes de mexer (folha_desfazer volta a mais recente)
            string carimbo=DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            string dirB=Path.Combine(PastaBackup,carimbo);Directory.CreateDirectory(dirB);
            string copia=Path.Combine(dirB,Path.GetFileName(arq));File.Copy(arq,copia);
            File.WriteAllText(Path.Combine(dirB,"origem.txt"),arq,new UTF8Encoding(false));
            string trab=Path.Combine(McpHost.Pasta,"correcoes",carimbo);Directory.CreateDirectory(trab);
            string rev=Path.Combine(trab,"sem_problemas.json"),aj=Path.Combine(trab,"ajustes.json"),res=Path.Combine(trab,"resultado.json"),spec=Path.Combine(trab,"spec.json");
            File.WriteAllText(rev,"{\"folhas\":[]}",new UTF8Encoding(false));
            File.WriteAllText(aj,JsonSerializer.Serialize(new{ajustes},JsonOpt),new UTF8Encoding(false));
            File.WriteAllText(spec,JsonSerializer.Serialize(new{revisao=rev,ajustes_claude=aj,resultado_claude=res},JsonOpt),new UTF8Encoding(false));
            long tamAntes=new FileInfo(arq).Length;DateTime dtAntes=File.GetLastWriteTimeUtc(arq);
            string log=Desenhista.CorrigirRevisao(spec);
            var resultados=File.Exists(res)?JsonSerializer.Deserialize<List<Dictionary<string,string>>>(File.ReadAllText(res,Encoding.UTF8)):new();
            bool mudou=File.GetLastWriteTimeUtc(arq)!=dtAntes||new FileInfo(arq).Length!=tamAntes;
            int aplicados=resultados.Count(r=>r.TryGetValue("status",out var s)&&s=="aplicado");
            if(!mudou){try{Directory.Delete(dirB,true);}catch{}}
            else if(A.Bool(a,"proteger",false))ProtecaoFolhas.Proteger(arq,"corrigida pela IA (MCP folha_corrigir)");
            McpHost.Registrar("folha_corrigir",$"{Path.GetFileName(arq)}: {aplicados}/{ajustes.Count} aplicado(s)"+(mudou?" (cópia: "+copia+")":""),true,0,"escrita");
            return new{folha=arq,aplicados,de=ajustes.Count,
                resultados=resultados.Select(r=>new{ajuste=r.GetValueOrDefault("problema"),status=r.GetValueOrDefault("status"),motivo=string.IsNullOrEmpty(r.GetValueOrDefault("motivo"))?null:r.GetValueOrDefault("motivo")}).ToList(),
                gravada=mudou,copia_antes=mudou?copia:null,protegida=mudou&&A.Bool(a,"proteger",false),
                log=log.Length>3000?log.Substring(0,3000):log,
                proximo=mudou?"confira: folha_pdf com esta folha e depois imagem_da_folha na região corrigida; para voltar: folha_desfazer":null};
        }

        [Ferramenta("folha_pdf",Contexto=Contexto.Sessao,EsperaMaximaS=300)]
        static object Pdf(JsonElement a)
        {
            var folhas=A.Lista(a,"folhas");if(folhas.Count==0&&A.Texto(a,"folha")!=null)folhas.Add(A.Texto(a,"folha"));
            if(folhas.Count==0)throw new RecusaMcp("Informe 'folhas' (lista de DWG, códigos ou nomes).");
            if(folhas.Count>30)throw new RecusaMcp("No máximo 30 folhas por chamada.");
            var arqs=folhas.Select(ResolverFolha).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            string dir=Path.Combine(McpHost.Pasta,"pdf",DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));Directory.CreateDirectory(dir);
            string pdf=Path.Combine(dir,(arqs.Count==1?Path.GetFileNameWithoutExtension(arqs[0]):"folhas")+".pdf");
            string spec=Path.Combine(dir,"publicar.json");
            File.WriteAllText(spec,JsonSerializer.Serialize(new{pranchas=arqs,pdf,titulo="MCP "+DateTime.Now.ToString("dd/MM HH:mm"),midia="ISO_full_bleed_A1_(841.00_x_594.00_MM)"},JsonOpt),new UTF8Encoding(false));
            string log=Desenhista.Publicar(spec);
            if(!File.Exists(pdf))throw new RecusaMcp("A publicação não gerou o PDF: "+log);
            return new{pdf,paginas=arqs.Select((f,i)=>new{pagina=i+1,folha=f}).ToList(),log,
                proximo="imagem_da_folha / texto_da_folha / conferir_folhas com este pdf (pagina = a da folha)"};
        }

        /// <summary>Revisão GEOMÉTRICA do plugin (Desenhista.RevisarCotas, a mesma da etapa qualidade do fluxo): o que a conferência pelo PDF
        /// não vê - número de cota riscado por outra cota, rótulo encostado na linha de cota, cota perto/longe da peça, vista sobre vista, nome
        /// de vista longe, cota sem sentido. Abre cada folha só para leitura e volta ao documento ativo.</summary>
        [Ferramenta("folha_revisar",Contexto=Contexto.Sessao,EsperaMaximaS=300)]
        static object Revisar(JsonElement a)
        {
            var folhas=A.Lista(a,"folhas");if(folhas.Count==0&&A.Texto(a,"folha")!=null)folhas.Add(A.Texto(a,"folha"));
            if(folhas.Count==0)throw new RecusaMcp("Informe 'folhas' (lista de DWG, códigos ou nomes).");
            if(folhas.Count>30)throw new RecusaMcp("No máximo 30 folhas por chamada.");
            var arqs=folhas.Select(ResolverFolha).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var abertas=arqs.Where(AbertaNoEditor).ToList();
            string dir=Path.Combine(McpHost.Pasta,"revisao",DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));Directory.CreateDirectory(dir);
            string saida=Path.Combine(dir,"revisao_cotas.json"),spec=Path.Combine(dir,"spec.json");
            bool Conjunto(string f){string c="";try{c=Runtime.DrawingCode(f);}catch{}return c.StartsWith("DF",StringComparison.OrdinalIgnoreCase)||Path.GetFileName(f).Contains("Assembl",StringComparison.OrdinalIgnoreCase);}
            File.WriteAllText(spec,JsonSerializer.Serialize(new{itens=arqs.Select(f=>new{arquivo=f,conjunto=Conjunto(f)}),saida},JsonOpt),new UTF8Encoding(false));
            string log=Desenhista.RevisarCotas(spec);
            if(!File.Exists(saida))throw new RecusaMcp("A revisão não gerou resultado: "+log);
            using var j=JsonDocument.Parse(File.ReadAllText(saida,Encoding.UTF8));
            var res=j.RootElement.GetProperty("folhas").EnumerateArray().Select(f=>new{
                folha=f.GetProperty("arquivo").GetString(),
                problemas=f.GetProperty("problemas").EnumerateArray().Select(p=>new{tipo=p.GetProperty("tipo").GetString(),texto=p.GetProperty("txt").GetString(),
                    caixa_mm=p.GetProperty("r").EnumerateArray().Select(v=>v.GetDouble()).ToArray()}).ToList()}).ToList();
            return new{total=res.Sum(f=>f.problemas.Count),folhas=res,abertas_no_editor=abertas.Count>0?abertas:null,log=log.Length>2000?log.Substring(0,2000):log,
                como_ler="caixa_mm em mm do papel (origem inferior esquerda); os tipos são os da revisão geométrica do fluxo (ver asrm://conhecimento/revisao_folhas)"};
        }

        /// <summary>08/11/2026 (ensaio da escala 1:10): o fluxo trata a folha corrigida pela IA como EDITADA À MÃO e a protege (a etapa
        /// refazer_conjuntos parou: "refazer jogaria a edição fora"). Liberar = o mesmo do botão "Liberar folha" da janela de edição manual
        /// (ProtecaoFolhas.Liberar): o próximo "Gerar pranchas"/refazer pode refazer a folha e as correções se perdem.</summary>
        [Ferramenta("folha_liberar",Escrita=true,PodeSemSalvar=true,Contexto=Contexto.Sessao,EsperaMaximaS=60)]
        static object Liberar(JsonElement a)
        {
            string arq=ResolverFolha(A.Texto(a,"folha"));
            if(AbertaNoEditor(arq))throw new RecusaMcp("A folha está aberta no AS: salve e feche antes de liberar.");
            bool estava=ProtecaoFolhas.Protegida(arq);
            ProtecaoFolhas.Liberar(arq);
            McpHost.Registrar("folha_liberar",arq,true,0,"escrita");
            return new{folha=arq,estava_protegida=estava,liberada=true,aviso="o próximo Gerar pranchas / refazer_conjuntos pode refazer esta folha; as edições (à mão ou da IA) se perdem"};
        }

        [Ferramenta("folha_desfazer",Escrita=true,PodeSemSalvar=true,Contexto=Contexto.Sessao,EsperaMaximaS=60)]
        static object Desfazer(JsonElement a)
        {
            string arq=ResolverFolha(A.Texto(a,"folha"));
            if(AbertaNoEditor(arq))throw new RecusaMcp("A folha está aberta no AS: feche-a antes de desfazer.");
            if(!Directory.Exists(PastaBackup))throw new RecusaMcp("Não há cópia de folha corrigida pelo MCP.");
            var copias=Directory.GetDirectories(PastaBackup).OrderByDescending(x=>x,StringComparer.Ordinal)
                .Where(d=>File.Exists(Path.Combine(d,"origem.txt"))&&string.Equals(File.ReadAllText(Path.Combine(d,"origem.txt")).Trim(),arq,StringComparison.OrdinalIgnoreCase)).ToList();
            if(copias.Count==0)throw new RecusaMcp("Não há cópia desta folha (só as corrigidas pelo MCP têm).");
            string dir=copias[0],copia=Path.Combine(dir,Path.GetFileName(arq));
            string atual=Path.Combine(dir,"desfeita_"+DateTime.Now.ToString("HHmmss")+"_"+Path.GetFileName(arq));
            File.Copy(arq,atual);File.Copy(copia,arq,true);
            File.Move(Path.Combine(dir,"origem.txt"),Path.Combine(dir,"origem.desfeita.txt"));   // a próxima chamada volta a cópia anterior
            McpHost.Registrar("folha_desfazer",arq+" <- "+copia,true,0,"escrita");
            return new{folha=arq,voltou_para=copia,versao_desfeita_guardada_em=atual,restam_copias=copias.Count-1};
        }
    }
}
