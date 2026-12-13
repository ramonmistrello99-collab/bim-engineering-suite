// 28/10/2026 (ensaio de interface, item 12): o Detalhar chapas rodava o Python lendo stdout e DEPOIS stderr, sem tempo limite. Com
// mais de ~4 KB no stderr (avisos, traceback) o Python parava esperando e o AS travava junto, sem mensagem. Agora as duas saídas
// são lidas ao mesmo tempo e há tempo limite: estourou = o processo é encerrado e a mensagem diz o que aconteceu.
// Puro (System.Diagnostics), testado em test-lote1-ensaio.ps1 com um Python real (saída grande nos dois canais e processo parado).
using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace PAGold.Chapas
{
    public static class Processo
    {
        public const int MinutosGerador=20,MinutosQa=10;
        public static string Estourou(string script,int ms)=>Path.GetFileName(script)+" não terminou em "+(ms>=60000?(ms/60000)+" min":(ms/1000.0).ToString("0.#",System.Globalization.CultureInfo.InvariantCulture)+" s")
            +" e foi encerrado. Nada mais foi desenhado; o que já estava no modelo e nas folhas anteriores ficou como estava. Feche outros programas pesados e tente de novo; se repetir, envie a pasta Planificacao ao suporte.";
        /// <summary>Roda python -I -X utf8 script args; devolve o stdout. Código ≠ 0 = erro com stderr+stdout; tempo estourado = erro claro.</summary>
        public static string RodaPython(string python,string script,int tempoMs,params string[] args)
        {
            var psi=new ProcessStartInfo(python){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            psi.ArgumentList.Add("-I");psi.ArgumentList.Add("-X");psi.ArgumentList.Add("utf8");psi.ArgumentList.Add(script);
            foreach(var a in args)psi.ArgumentList.Add(a);
            using var pr=Process.Start(psi)??throw new InvalidOperationException("Não foi possível iniciar o Python ("+python+").");
            var o=pr.StandardOutput.ReadToEndAsync();var er=pr.StandardError.ReadToEndAsync();   // as duas ao mesmo tempo: nenhuma enche e trava a outra
            if(!pr.WaitForExit(tempoMs))
            {
                try{pr.Kill(true);}catch{}
                try{pr.WaitForExit(5000);}catch{}
                throw new TimeoutException(Estourou(script,tempoMs));
            }
            pr.WaitForExit();   // garante o fim da leitura assíncrona
            string so=o.GetAwaiter().GetResult(),se=er.GetAwaiter().GetResult();
            if(pr.ExitCode!=0)throw new InvalidOperationException(Path.GetFileName(script)+" falhou: "+se+so);
            return so;
        }
    }
}
