using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.Modelling;
using Autodesk.AdvanceSteel.DocumentManagement;
using RMV1.Fluxos;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace RMV1
{
    public static partial class PlatformExecutor
    {
        // 26/10/2026 (1.1.1): o fluxo antigo (RMV1P_ETAPA/PAINEL/REVISAO/ENTREGAR e a aba "BIM Engineering Suite" recriada por RMV1P_ABA)
        // roda o MESMO Fluxo_Pranchas em outro processo, sem passar por este executor. Antes, um não enxergava o outro e os
        // dois podiam editar as mesmas pranchas ao mesmo tempo. "Ocupado" passa a considerar os dois.
        static bool LegacyRunning{get{try{return RMV1.Base.Painel.Executor.Rodando;}catch{return false;}}}
        /// <summary>Execução da aba AS RM ou do fluxo antigo em andamento nesta instância do Advance Steel.</summary>
        public static bool HostBusy=>IsBusy||LegacyRunning;
        /// <summary>Motivo acionável para recusar uma operação agora; null = livre.</summary>
        public static string BusyReason(bool includeLegacy=true)
        {
            if(IsBusy)return awaitingModel&&boundModel!=null
                ?"A execução terminou as etapas e aguarda a conferência final no modelo "+Path.GetFileName(boundModel)+".\nAtive (ou reabra) esse DWG; a conferência roda sozinha e os botões voltam a ficar disponíveis. Detalhes em Andamento."
                :"Aguarde a execução atual ou solicite Cancelar após a etapa no painel Andamento.";
            if(includeLegacy&&LegacyRunning)return "O fluxo antigo de pranchas (comandos RMV1P_..., painel \"BIM Engineering Suite - fluxo das pranchas\") ainda está executando etapas neste Advance Steel.\nAguarde terminar (ou use Parar naquele painel) e repita a operação. Nada foi alterado.";
            return null;
        }
        public static void GuardIdle(){string why=BusyReason();if(why!=null)throw new InvalidOperationException(why);}
        /// <summary>Comandos digitados do fluxo antigo (RMV1P_*): recusa com aviso, sem exceção para fora do comando. true = recusado.</summary>
        public static bool Refuse(string command,bool includeLegacy=true)
        {
            string why=BusyReason(includeLegacy);if(why==null)return false;
            string message="AS RM: "+command+" não foi executado.\n"+why;
            try{AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\n"+message+"\n");}catch{}
            try{AcApp.ShowAlertDialog(message);}catch{}
            return true;
        }
        /// <summary>RMV1P_GERAR e o botão "2 · Gerar pranchas" da janela Verificar antiga: mesma rota protegida da faixa.
        /// Antes chamavam PlatformJob.Start() sem tratamento - qualquer recusa (execução ativa, modelo não salvo, opção
        /// desativada) virava exceção não tratada do AutoCAD em vez de mensagem acionável.</summary>
        public static void StartFromLegacy(string mode)
        {
            try{Start(mode);Ribbon.Requery();}
            catch(Exception error){
                try{AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nAS RM: "+error.Message+"\n");}catch{}
                try{AcApp.ShowAlertDialog("AS RM — Gerar pranchas\n"+error.Message);}catch{}
            }
        }
        /// <summary>11/11/2026 (plataforma 1010): o fluxo antigo (painel RMV1P_ETAPA) rodava as etapas com o "python" do PATH do Windows
        /// - o do usuário, sem openpyxl - e parava em "A planilha de materiais não foi concluída"; o job usa o Python do pacote
        /// (Executar_Job_RMV1.ps1). Põe no processo do painel o MESMO ambiente: RMV1_TABLE_PYTHON, a pasta dele na frente do PATH
        /// e PYTHONUTF8. Sem o Python do pacote (dependencias.json), o ambiente fica como estava.</summary>
        public static void PythonDoPacote(ProcessStartInfo start)
        {
            try
            {
                string python=Runtime.Dependency("pythonExecutable");
                if(string.IsNullOrWhiteSpace(python)||!File.Exists(python))return;
                start.Environment["RMV1_TABLE_PYTHON"]=python;
                start.Environment["PATH"]=Path.GetDirectoryName(python)+";"+Environment.GetEnvironmentVariable("PATH");
                start.Environment["PYTHONUTF8"]="1";
            }
            catch{}
        }
        static void LockHost()
        {
            GuardIdle();string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"R.M.V1");Directory.CreateDirectory(dir);
            try{lease=new FileStream(Path.Combine(dir,"platform-"+Environment.ProcessId+".lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException){throw new InvalidOperationException("Outra execução está usando esta instância do Advance Steel.");}
        }
        static void Unlock(){worker?.Dispose();worker=null;lease?.Dispose();lease=null;awaitingModel=false;Ribbon.Requery();}
    }
}
