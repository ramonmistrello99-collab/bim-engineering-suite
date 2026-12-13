using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PAGold.RevitTools
{
    /// <summary>Tubulação Revit -> AutoCAD Plant 3D (05/11/2026, fluxo do PRJ0001 água de serviço e PRJ0001 ar comprimido):
    /// pastas, conversores e leitura do relatório, SEM API do Revit (testável offline). O comando (CmdTubulacaoPlant) lê a rede
    /// de tubos/conexões/acessórios, grava o JSON em Plugins\Ferramentas\Plant3D_PAG\saida\&lt;modelo&gt;\ e chama o conversor Python,
    /// que grava um PCF por linha (importar no Plant: faixa PAG Tubulação > Importar PCF). Fluxo completo:
    /// Plugins\Ferramentas\Plant3D_PAG\FLUXO_REVIT_PLANT3D.md.</summary>
    public static class TubulacaoPlant
    {
        public sealed class Conversor
        {
            public string Script, Nome, Descricao;
        }

        /// <summary>Conversores conhecidos, na ordem em que aparecem na janela; só os que existem na pasta.</summary>
        static readonly (string script, string nome, string desc)[] Conhecidos =
        {
            ("revit_para_pcf.py", "Solda de topo - aço carbono (spec PAG-AU150)",
             "Água de serviço/limpeza: tês de redução B16.9, curvas raio longo, válvula + niple + engate nos pontos de uso, barras de 6 m."),
            ("revit_para_pcf_roscado.py", "Roscado - galvanizado BSP (spec PAG-GALV-BSP)",
             "Ar comprimido e similares: tubo NBR 5580 galvanizado, conexões roscadas TUPY BSP, uniões, buchas."),
        };

        /// <summary>Relatório do conversor na pasta dos PCF: RELATORIO_CORRECOES.txt (solda de topo) ou RELATORIO_CONVERSAO.txt
        /// (roscado); null se não houver.</summary>
        public static string Relatorio(string pastaPcf)
        {
            if (!Directory.Exists(pastaPcf)) return null;
            foreach (string n in new[] { "RELATORIO_CORRECOES.txt", "RELATORIO_CONVERSAO.txt" })
            {
                string f = Path.Combine(pastaPcf, n);
                if (File.Exists(f)) return f;
            }
            return Directory.GetFiles(pastaPcf, "RELATORIO*.txt").OrderBy(x => x).FirstOrDefault();
        }

        /// <summary>Plugins\Ferramentas\Plant3D_PAG a partir da pasta do plugin (Plugins\RVT_RM, Nucleo.Raiz).</summary>
        public static string PastaFerramentas(string raizRvt) => Path.GetFullPath(Path.Combine(raizRvt, "..", "Ferramentas", "Plant3D_PAG"));

        /// <summary>Nome de pasta a partir do título do modelo: "ÁGUA DE LIMPEZA REV01" -> "ÁGUA_DE_LIMPEZA_REV01".</summary>
        public static string NomePasta(string titulo)
        {
            string t = Path.GetFileNameWithoutExtension((titulo ?? "").Trim());
            var sb = new StringBuilder();
            foreach (char ch in t) sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
            string r = Regex.Replace(sb.ToString(), "_+", "_").Trim('_');
            return r.Length == 0 ? "MODELO" : r;
        }

        public static string PastaSaida(string ferramentas, string titulo) => Path.Combine(ferramentas, "saida", NomePasta(titulo));

        public static List<Conversor> Conversores(string ferramentas) =>
            Conhecidos.Where(c => File.Exists(Path.Combine(ferramentas, c.script)))
                      .Select(c => new Conversor { Script = Path.Combine(ferramentas, c.script), Nome = c.nome, Descricao = c.desc }).ToList();

        /// <summary>Python do runtime da pasta Plugins (_runtime\rmv1\v015\python) se existir; senão o do PATH. Os conversores só usam
        /// a biblioteca padrão.</summary>
        public static string Python(string raizRvt)
        {
            string p = Path.GetFullPath(Path.Combine(raizRvt, "..", "_runtime", "rmv1", "v015", "python", "python.exe"));
            return File.Exists(p) ? p : "python";
        }

        static string Aspas(string s) => "\"" + (s ?? "").Replace("\"", "\\\"") + "\"";

        /// <summary>Linha de comando do conversor: script, rede (.json), pasta dos PCF e prefixo das linhas (ex.: 700-AUG).</summary>
        public static string Argumentos(string script, string json, string pastaPcf, string prefixo) =>
            "-I " + Aspas(script) + " " + Aspas(json) + " " + Aspas(pastaPcf) + " " + prefixo;

        /// <summary>Prefixo das linhas: área-código, só letras maiúsculas, dígitos e hífen (ex.: 700-AUG, 700-AR).</summary>
        public static bool PrefixoValido(string p) => p != null && Regex.IsMatch(p, @"^[A-Z0-9]+(-[A-Z0-9]+)+$");

        /// <summary>Do RELATORIO_CORRECOES.txt do conversor: origem, linhas geradas, avisos (ATENCAO) e quantitativo, para a janela
        /// final (o arquivo completo fica na pasta).</summary>
        public static List<string> ResumoRelatorio(string texto, int maxCorrecoes = 8)
        {
            var r = new List<string>();
            if (string.IsNullOrWhiteSpace(texto)) return r;
            string secao = "";
            int corr = 0, omitidas = 0;
            foreach (string bruta in texto.Replace("\r", "").Split('\n'))
            {
                string l = bruta.TrimEnd();
                if (l.Length == 0) continue;
                if (l.StartsWith("ORIGEM:")) { r.Add(l); continue; }
                if (!l.StartsWith(" ")) { secao = l.TrimEnd(':'); if (secao != "CORRECOES" && !secao.StartsWith("CONVERSAO")) r.Add(l); continue; }
                if (secao == "CORRECOES")
                {
                    if (l.Contains("ATENCAO") || corr < maxCorrecoes) { r.Add(l); corr++; } else omitidas++;
                    continue;
                }
                r.Add(l);
            }
            if (omitidas > 0) r.Add($"  ... mais {omitidas} correção(ões): ver RELATORIO_CORRECOES.txt");
            return r;
        }
    }
}
