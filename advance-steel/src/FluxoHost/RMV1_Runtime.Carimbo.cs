// RMV1_Runtime.Carimbo.cs - AS RM 1.1: carimbo e lista das pranchas do fluxo (TANQUE etc.) no mesmo padrão da plataforma (30/10/2026).
// Antes: o spec de tabelas do fluxo (MaterialsAdapter.LegacySheet) só levava a tabela; o carimbo saía com DES., PROJ., CLIENTE, LOCAL, N° BIM Engineering Suite
// e a linha de REVISÕES em branco, e a lista nativa do AS (camada LISTS) ficava por baixo da tabela do plugin (texto riscado, duas massas
// totais). A plataforma (montar_tabelas.py + padrao_PAGold.json) manda "atributos", "revisao" e "apagar_camadas" ao desenhista; aqui o fluxo
// manda os mesmos. As posições da linha de revisão são as de padrao_PAGold.json (revisao_celulas); o teste test-carimbo-fluxo.ps1 confere.
using System;
using System.Collections.Generic;
using System.Linq;
using RMV1.Materials;

namespace RMV1
{
    public static partial class Runtime
    {
        /// <summary>Camadas nativas apagadas antes de desenhar a lista do plugin (padrao_PAGold.json: apagar_camadas).</summary>
        public static readonly string[] CamadasListaNativa={"LISTS"};
        /// <summary>revisao_celulas de padrao_PAGold.json: y e, por campo, xa/xb (mm, papel).</summary>
        public const double REVISAO_Y=37.4;
        public static readonly (string Campo,double Xa,double Xb,string Al)[] REVISAO_CELULAS=
        {
            ("rev",471,480.5,"c"),("te",480.5,490,"c"),("descricao",490,577,"e"),("proj",577,590,"c"),
            ("des",590,603,"c"),("ver",603,614,"c"),("apr",614,628,"c"),("se",628,640,"c"),("data",640,655,"c")
        };
        /// <summary>Atributos do carimbo (tag do bloco -> valor) a partir dos dados de emissão. Vazio não entra.</summary>
        public static Dictionary<string,string> StampAttributes(IssueSettings issue,DateTime today)
        {
            var a=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            void Put(string tag,string value){if(!string.IsNullOrWhiteSpace(value))a[tag]=value.Trim();}
            Put("PROJECT",issue.ProjectName);Put("PROJECT_NO",issue.ProjectCode);Put("CLIENT",string.IsNullOrWhiteSpace(issue.Client)?"BIM Engineering Suite":issue.Client);
            Put("BUILDING_LOCATION",issue.Location);Put("DESIGNER",issue.Designer);Put("DETAILER",issue.Detailer);Put("REVISION_INDEX",issue.Revision);
            Put("PLOT_DATE",today.ToString("dd/MM/yyyy",System.Globalization.CultureInfo.InvariantCulture));
            return a;
        }
        /// <summary>Células da linha de revisão do carimbo (rev, T.E., descrição, PROJ., DES., data), só as preenchidas.</summary>
        public static List<RevisionCell> RevisionCells(IssueSettings issue,DateTime today)
        {
            var values=new Dictionary<string,string>
            {
                ["rev"]=issue.Revision,["te"]=issue.IssueType,["descricao"]=string.Equals((issue.Revision??"").Trim().TrimStart('0'),"",StringComparison.Ordinal)?"EMISSÃO INICIAL":"REVISÃO "+issue.Revision,
                ["proj"]=issue.Designer,["des"]=issue.Detailer,["data"]=today.ToString("dd/MM/yy",System.Globalization.CultureInfo.InvariantCulture)
            };
            var cells=new List<RevisionCell>();
            foreach(var c in REVISAO_CELULAS)
                if(values.TryGetValue(c.Campo,out var text)&&!string.IsNullOrWhiteSpace(text))cells.Add(new RevisionCell{Text=text.Trim(),Xa=c.Xa,Xb=c.Xb,Align=c.Al,Y=REVISAO_Y});
            return cells;
        }
        static void ApplyStamp(MaterialsRequest request)
        {
            var issue=Issue();var today=DateTime.Today;
            request.StampAttributes=StampAttributes(issue,today);request.RevisionCells=RevisionCells(issue,today);request.EraseLayers=CamadasListaNativa.ToList();
        }
    }
}
