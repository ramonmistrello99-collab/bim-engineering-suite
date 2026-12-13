// RMV1_RegistroCom - a instância do Advance Steel no ROT pelo PID (06/11/2026, usuário: "separar por tipo de CAD e também por
// projeto/abas de cada CAD aberto"). Os scripts do fluxo (PowerShell) pegavam o AutoCAD por GetActiveObject("AutoCAD.Application"):
// com o AutoCAD Plant 3D ou outro AutoCAD aberto antes, o Windows devolvia o PRIMEIRO registrado e o fluxo parava ("A API respondeu
// por outra instância do Advance Steel"). Aqui o plugin registra o AcadApplication DESTE processo no Running Object Table com um nome
// próprio, "!RMV1.AcadApplication.<pid>" (item moniker), ao carregar, e revoga ao sair. O lado dos scripts é
// base/runtime/AdvanceSteel/Tabelas_PAGold/ferramentas/as_instancia.ps1 (Get-ASInstancia), que acha a entrada pelo PID do job
// (hostPid -> RMV1_AS_PID). Falha aqui não derruba nada: os scripts ainda acham o AS pelas entradas do próprio AutoCAD no ROT, pelo PID.
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace RMV1
{
    static class RegistroCom
    {
        [DllImport("ole32.dll")] static extern int GetRunningObjectTable(int reservado,out IRunningObjectTable rot);
        [DllImport("ole32.dll",CharSet=CharSet.Unicode)] static extern int CreateItemMoniker(string delimitador,string item,out IMoniker moniker);
        /// <summary>Prefixo do item no ROT; o nome completo (display name) é "!" + Prefixo + PID. O mesmo do as_instancia.ps1.</summary>
        public const string Prefixo="RMV1.AcadApplication.";
        public static string Nome(int pid)=>"!"+Prefixo+pid;
        static int cookie,tentativas;static bool registrado;
        /// <summary>Registra o AcadApplication deste processo. Chamado no Initialize e, enquanto não der certo (AutoCAD ainda montando
        /// a aplicação COM), no Idle - no máximo 20 tentativas.</summary>
        public static void Registrar()
        {
            if(registrado||tentativas>=20)return;tentativas++;
            try
            {
                object app=AcApp.AcadApplication;if(app==null)return;
                if(GetRunningObjectTable(0,out var rot)!=0||rot==null)return;
                if(CreateItemMoniker("!",Prefixo+Environment.ProcessId,out var moniker)!=0||moniker==null)return;
                cookie=rot.Register(0,app,moniker);registrado=true;   // 0 = registro fraco: não segura o AutoCAD aberto
            }
            catch{}
        }
        /// <summary>Tira o registro (Terminate e BeginQuit). O Windows também limpa sozinho quando o processo termina.</summary>
        public static void Revogar()
        {
            if(!registrado)return;
            try{if(GetRunningObjectTable(0,out var rot)==0&&rot!=null)rot.Revoke(cookie);}catch{}
            registrado=false;
        }
    }
}
