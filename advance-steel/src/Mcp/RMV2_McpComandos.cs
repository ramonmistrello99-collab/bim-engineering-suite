// AS RM 2.0 - MCP: comandos da aba "AS RM MCP" (estado, ligar/desligar, conectar ao Claude Code, auditoria).
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.Runtime;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using Forms=System.Windows.Forms;

[assembly:CommandClass(typeof(RMV1.Mcp.McpComandos))]
namespace RMV1.Mcp
{
    public sealed class McpComandos
    {
        /// <summary>Pasta mcp do pacote instalado (RMV1.bundle\Contents\mcp) ou, no desenvolvimento, a de AS_RM2\mcp.</summary>
        internal static string PastaServidor()
        {
            string dll=Path.GetDirectoryName(typeof(McpHost).Assembly.Location)??"";
            foreach(var c in new[]{Path.Combine(dll,"..","mcp"),Path.Combine(dll,"mcp"),Path.Combine(dll,"..","..","mcp")})
            {var f=Path.GetFullPath(c);if(File.Exists(Path.Combine(f,"asrm_mcp.py")))return f;}
            return Path.GetFullPath(Path.Combine(dll,"..","mcp"));
        }
        internal static string Python()
        {
            string dll=Path.GetDirectoryName(typeof(McpHost).Assembly.Location)??"";
            var f=Path.GetFullPath(Path.Combine(dll,"..","runtime","python","python.exe"));
            return File.Exists(f)?f:"python";
        }
        internal static string ComandoRegistro()=>"claude mcp add --scope user as-rm -- \""+Python()+"\" -I -X utf8 \""+Path.Combine(PastaServidor(),"asrm_mcp.py")+"\"";

        [CommandMethod("RMV1","RMV1_MCP_ESTADO",CommandFlags.Modal)]
        public void Estado()
        {
            var t=new StringBuilder();
            t.AppendLine("MCP do AS RM "+Release.Version+": "+(McpHost.Ligado?"LIGADO":"DESLIGADO"));
            t.AppendLine("Canal local: \\\\.\\pipe\\"+McpHost.PipeNome+" (só este usuário do Windows)");
            t.AppendLine("Pedidos atendidos: "+McpHost.Atendidos+"   com erro: "+McpHost.Falhas+"   na fila: "+McpHost.NaFila+"   conexões abertas: "+McpHost.Clientes);
            t.AppendLine("Último: "+(McpHost.Ultimo.HasValue?McpHost.Ultimo.Value.ToString("dd/MM HH:mm:ss")+" - "+McpHost.UltimaFerramenta:"nenhum"));
            t.AppendLine();
            t.AppendLine("Servidor MCP: "+Path.Combine(PastaServidor(),"asrm_mcp.py"));
            t.AppendLine("Registro (auditoria): "+McpHost.Auditoria);
            t.AppendLine("Código C# executado pela IA: "+Path.Combine(McpHost.Pasta,"codigo"));
            t.AppendLine();
            t.AppendLine("Para conectar ao Claude Code use o botão \"Conectar ao Claude Code\" ou rode:");
            t.AppendLine(ComandoRegistro());
            Forms.MessageBox.Show(t.ToString(),"AS RM - MCP",Forms.MessageBoxButtons.OK,Forms.MessageBoxIcon.Information);
        }
        [CommandMethod("RMV1","RMV1_MCP_LIGAR",CommandFlags.Modal)]
        public void Ligar(){McpHost.Iniciar();Msg("MCP ligado: a IA pode consultar este AS pelo Claude Code.");}
        [CommandMethod("RMV1","RMV1_MCP_DESLIGAR",CommandFlags.Modal)]
        public void Desligar(){McpHost.Parar();Msg("MCP desligado neste AS (volta a ligar ao reabrir o AS ou pelo botão Ligar).");}
        [CommandMethod("RMV1","RMV1_MCP_AUDITORIA",CommandFlags.Modal)]
        public void Auditoria(){Directory.CreateDirectory(McpHost.Pasta);Process.Start(new ProcessStartInfo("explorer.exe","\""+McpHost.Pasta+"\""){UseShellExecute=true});}
        [CommandMethod("RMV1","RMV1_MCP_CONECTAR",CommandFlags.Modal)]
        public void Conectar()
        {
            string cmd=ComandoRegistro();
            string claude=Achar("claude.exe")??Achar("claude.cmd");
            if(claude==null)
            {
                try{Forms.Clipboard.SetText(cmd);}catch{}
                Forms.MessageBox.Show("Não achei o Claude Code (claude) no PATH deste Windows.\n\nO comando abaixo foi copiado; cole num terminal onde o claude funciona:\n\n"+cmd,"AS RM - MCP",Forms.MessageBoxButtons.OK,Forms.MessageBoxIcon.Warning);
                return;
            }
            if(Forms.MessageBox.Show("Registrar o MCP do AS RM no Claude Code deste usuário (escopo user)?\n\n"+cmd+"\n\nAs sessões novas do Claude Code passam a ver as ferramentas do AS.","AS RM - MCP",
                Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Question)!=Forms.DialogResult.Yes)return;
            string args=cmd.Substring("claude ".Length);
            var psi=new ProcessStartInfo(claude,args){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
            using var p=Process.Start(psi);string so=p.StandardOutput.ReadToEnd(),se=p.StandardError.ReadToEnd();p.WaitForExit(30000);
            Forms.MessageBox.Show((p.ExitCode==0?"Registrado.":"O Claude Code respondeu com erro (código "+p.ExitCode+").")+"\n\n"+(so+"\n"+se).Trim(),"AS RM - MCP",
                Forms.MessageBoxButtons.OK,p.ExitCode==0?Forms.MessageBoxIcon.Information:Forms.MessageBoxIcon.Warning);
        }
        static string Achar(string exe)=>(Environment.GetEnvironmentVariable("PATH")??"").Split(';').Where(d=>d.Length>0)
            .Select(d=>{try{return Path.Combine(d.Trim(),exe);}catch{return null;}}).FirstOrDefault(f=>f!=null&&File.Exists(f));
        static void Msg(string s)=>AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\n"+s+"\n");
    }
}
