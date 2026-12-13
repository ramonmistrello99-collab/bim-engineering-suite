// 28/10/2026 (ensaio de interface, item 13): o diário do job (job.json, job.log) fica na pasta da obra, sincronizada pelo OneDrive.
// Um "Acesso negado"/arquivo em uso passageiro (OneDrive, antivírus) derrubava a leitura/gravação, e no Idle virava exceção no
// AutoCAD. Mesma regra do emissao_rmv1.py (REPLACE_WAITS): repete 6 vezes, com esperas de 0,05 a 1,6 s (~3,2 s); se não passar,
// devolve o erro original. Arquivo/pasta inexistente não é passageiro (não repete). Puro, testado em test-lote1-ensaio.ps1.
using System;
using System.IO;
using System.Threading;

namespace RMV1
{
    public static class ArquivoRepetido
    {
        public static readonly int[] EsperasMs={50,100,200,400,800,1600};
        public static bool Passageiro(Exception e)=>e is UnauthorizedAccessException||(e is IOException&&e is not FileNotFoundException&&e is not DirectoryNotFoundException);
        public static T Repetir<T>(Func<T> f,Action<int> dormir=null)
        {
            for(int i=0;;i++)
            {
                try{return f();}
                catch(Exception e) when(Passageiro(e)&&i<EsperasMs.Length){(dormir??Thread.Sleep)(EsperasMs[i]);}
            }
        }
        public static void Repetir(Action a,Action<int> dormir=null)=>Repetir<bool>(()=>{a();return true;},dormir);
    }
}
