// 28/10/2026 (ensaio de interface, item 1): o AS marca o desenho como alterado sozinho logo ao abrir (DBMOD 5) e alguns comandos
// do próprio plugin também deixam o DBMOD sujo. O botão seguinte respondia só "Salve o modelo antes de executar o AS RM 1.1.",
// sem oferecer salvar: quem acabou de abrir o DWG não entendia o que fazer. Agora os botões da faixa perguntam (Sim/Não) e, no
// Sim, salvam (QSAVE) e seguem; no Não, nada é feito. Regras puras (sem Autodesk/Windows), testadas offline em
// test-lote1-ensaio.ps1. A API local (sem janela) continua recusando o modelo não salvo, como antes.
namespace RMV1
{
    public enum SalvarDecisao{Seguir,SemArquivo,Perguntar}
    public static class SalvarModelo
    {
        public const string Titulo="AS RM 1.1 — salvar o modelo";
        public const string Pergunta="O modelo tem alterações não salvas.\n\nSalvar agora (QSAVE) e continuar?\n\nSim = salva o DWG e continua o comando.\nNão = nada é feito.";
        public const string NaoSalvo="Nada foi feito: o modelo tem alterações não salvas. Salve (Ctrl+S) ou clique de novo e responda Sim.";
        public const string SemArquivo="Este desenho ainda não foi salvo em disco. Salve o DWG (Ctrl+S, escolhendo a pasta da obra) e clique de novo. Nada foi feito.";
        public const string NaoConfirmado="O salvamento não foi confirmado (o DWG continua com alterações). Salve com Ctrl+S e clique de novo. Nada foi feito.";
        public const string Repetindo="salvando o modelo (QSAVE); o comando continua em seguida.";
        /// <summary>DBMOD bit 1 = objetos do desenho alterados (mesma regra do FlowPolicy.UnsavedObjectChanges).</summary>
        public static bool Sujo(int dbmod)=>(dbmod&1)!=0;
        public static SalvarDecisao Decidir(bool arquivoExiste,int dbmod)=>!arquivoExiste?SalvarDecisao.SemArquivo:Sujo(dbmod)?SalvarDecisao.Perguntar:SalvarDecisao.Seguir;
        /// <summary>Comando de sessão (sem contexto de documento): o QSAVE vai para a fila e o mesmo comando é repetido depois dele.</summary>
        public static string Fila(string comando)=>"_.QSAVE "+comando+" ";
        /// <summary>Fim de um comando do plugin que altera o modelo (Chapas do Revit, Detalhar chapas): salva só se o modelo estava
        /// limpo antes e ficou sujo por causa do comando. Alteração do usuário não salva nunca é gravada sem ele pedir.</summary>
        public static bool SalvarNoFim(bool sujoAntes,int dbmodDepois,bool arquivoExiste)=>arquivoExiste&&!sujoAntes&&Sujo(dbmodDepois);
    }
    /// <summary>Saída do comando sem erro: o usuário respondeu Não, ou o comando foi reenfileirado depois do QSAVE.
    /// Run escreve a mensagem só na linha de comando (sem janela de erro).</summary>
    public sealed class ComandoInterrompido:System.Exception{public ComandoInterrompido(string mensagem):base(mensagem){}}
}
