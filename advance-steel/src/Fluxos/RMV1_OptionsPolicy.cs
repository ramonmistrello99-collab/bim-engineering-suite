using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace RMV1.Fluxos
{
    // Editor rules stay independent of Windows/Autodesk, so checks need no visible windows.
    public static class OptionsPolicy
    {
        public const string PlatformParts="PLATAFORMA_PECAS";
        public static FlowProject Copy(FlowProject project)=>JsonSerializer.Deserialize<FlowProject>(JsonSerializer.Serialize(project));
        public static bool IsPlatform(string profile)=>profile=="PLATAFORMA_GUARDA_CORPO"||profile==PlatformParts;
        public static bool UsesPlatformPipeline(string profile)=>profile=="PLATAFORMA_GUARDA_CORPO";
        public static string[] EditorProfiles=>FlowPolicy.Profiles.Where(p=>p!=PlatformParts).ToArray();
        public static List<SheetGroup> ValidateGroups(IEnumerable<SheetGroup> groups)
        {
            var result=groups.Select(g=>new SheetGroup{Kind=g.Kind,Prefix=g.Prefix?.Trim(),Start=g.Start,ProcessKey=g.ProcessKey,ExpectedSelector=g.ExpectedSelector}).ToList();
            foreach(var row in result){
                if(row.Start<1)throw new InvalidOperationException("O primeiro número deve ser 1 ou maior.");
                if(row.ProcessKey<0)throw new InvalidOperationException("O processo de desenho deve ser 0 ou maior.");
                if(string.IsNullOrEmpty(row.Prefix)||!row.Prefix.All(c=>char.IsLetterOrDigit(c)||c=='_'))
                    throw new InvalidOperationException("Use um prefixo com letras e números, sem espaços. Exemplo: DP.");
            }
            if(result.Select(g=>g.Prefix).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=result.Count)
                throw new InvalidOperationException("Cada tipo de prancha precisa ter um prefixo diferente.");
            return result;
        }
        /// <summary>26/10/2026: um perfil escolhido pela primeira vez na janela nascia com "Somente peças escolhidas" e lote
        /// vazio (FlowPolicy.Defaults). Salvar assim era aceito e o erro só aparecia depois, em Gerar/Verificar
        /// ("Escopo vazio..."). O perfil novo passa a começar em "Modelo completo" - visível e explícito na janela,
        /// igual ao primeiro perfil criado por EnsureConfig(true). Perfis já salvos não mudam.</summary>
        public static FlowSettings NewProfile(string profile)
        {
            var settings=FlowPolicy.Defaults(profile);settings.WholeModel=true;return settings;
        }
        /// <summary>Pré-requisito do escopo conferido ao salvar (não só ao gerar). null = pode salvar.</summary>
        public static string SaveIssue(FlowSettings settings)
        {
            if(settings==null||UsesPlatformPipeline(settings.Profile)||settings.WholeModel)return null;
            if(settings.Handles==null||settings.Handles.Count==0)
                return "Você marcou \"Somente peças escolhidas\", mas nenhuma peça foi escolhida.\nClique em \"Escolher peças…\" e selecione as chapas e vigas do equipamento, ou marque \"Modelo completo\". As opções não foram salvas.";
            return null;
        }
        /// <summary>26/10/2026 (1.1.1): código do projeto e revisão viram nome de arquivo (PDF "CODIGO_REVxx.pdf", pastas de
        /// entrega). Caractere proibido em nome de arquivo só falhava na etapa PDF, depois das etapas nativas. Conferido ao
        /// salvar os Dados de emissão e antes de abrir a execução. null = válido (campos vazios são tratados à parte).</summary>
        public static string IssueFileNameIssue(string projectCode,string revision)
        {
            var invalid=System.IO.Path.GetInvalidFileNameChars();
            foreach(var (label,value) in new[]{("Código do projeto",projectCode??""),("Revisão",revision??"")})
                if(value.IndexOfAny(invalid)>=0||value!=value.Trim()||value.EndsWith("."))
                    return "O campo \""+label+"\" (\""+value+"\") tem caractere que não pode ir no nome do PDF/pasta da entrega (\\ / : * ? \" < > | ou espaço/ponto nas pontas).\nCorrija em Projeto > Dados de emissão e clique em Salvar. Nada foi executado.";
            return null;
        }
        /// <summary>28/10/2026 (ensaio, item 3): num DWG sem perfil salvo a janela vinha sempre com "Tanque / equipamento", até num
        /// modelo de plataforma com guarda-corpo. Sugestão pelo conteúdo (atributo 9 das peças): guarda-corpo/escada do plugin
        /// (RMV1GC:/RMV1CE:/PAGPE:) = plataforma; chapas de caldeiraria do Revit (PAGCH:) = tanque; nada ou os dois = sem sugestão
        /// (o usuário confirma o tipo ao salvar). null = sem sugestão.</summary>
        public static string SuggestProfile(IEnumerable<string> tags)
        {
            bool railing=false,plates=false;
            foreach(string t in tags??Enumerable.Empty<string>()){
                if(string.IsNullOrEmpty(t))continue;
                if(t.StartsWith("RMV1GC:",StringComparison.Ordinal)||t.StartsWith("RMV1CE:",StringComparison.Ordinal)||t.StartsWith("PAGPE:",StringComparison.Ordinal))railing=true;
                else if(t.StartsWith("PAGCH:",StringComparison.Ordinal))plates=true;
            }
            return railing==plates?null:railing?"PLATAFORMA_GUARDA_CORPO":"TANQUE";
        }
        public static string SuggestionText(string suggested)=>suggested==null
            ?"Este modelo ainda não tem tipo de trabalho salvo e o conteúdo do DWG não indica qual é. Escolha o tipo abaixo (o que aparece é só o padrão)."
            :"Este modelo ainda não tem tipo de trabalho salvo. Sugestão pelo conteúdo do DWG: "+FlowPolicy.Name(suggested).Replace(" (fluxo existente)","")
                +(suggested=="TANQUE"?" (há chapas importadas do Revit).":" (há guarda-corpo ou corrimão gerado pelo plugin).")+" Confira antes de salvar.";
        public const string ConfirmProfile="O tipo de trabalho não foi escolhido: \"{0}\" aparece só como padrão, porque o conteúdo do DWG não indica o tipo.\n\nSalvar este modelo como \"{0}\"?\n\nNão = voltar e escolher o tipo em \"1. Tipo de trabalho\".";
        public static string ScopeText(FlowSettings settings)=>UsesPlatformPipeline(settings.Profile)
            ?"Este fluxo trabalha com todo o DWG. As opções abaixo definem o que será gerado."
            :settings.WholeModel?"Entram todas as chapas e vigas do DWG."
            :settings.Handles.Count==0?"Nenhuma peça escolhida. Use Escolher peças antes de gerar.":settings.Handles.Count+" peças no lote selecionado.";
    }
}
