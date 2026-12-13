// 28/10/2026 (ensaio de interface, itens 5 e 7): janela de resumo do resultado dos comandos de modelagem e diálogo de abrir plano
// do Revit na pasta do DWG. Usados pela faixa (src/Host) e pelos comandos preservados do guarda-corpo (base/GuardaCorpo).
using System;
using System.IO;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using Forms=System.Windows.Forms;

namespace RMV1
{
    public static class ResultadoJanela
    {
        /// <summary>Resumo (ResumoResultado.Montar) numa janela; o texto completo continua na linha de comando.</summary>
        public static void Mostrar(string titulo,string resultado)
        {
            var (texto,erros,_)=ResumoResultado.Montar(titulo,resultado);MostrarTexto(titulo,texto,erros>0);
        }
        /// <summary>Texto já montado (ex.: resumo das chapas por ITEM); fundo rosado quando houve erro.</summary>
        public static void MostrarTexto(string titulo,string texto,bool comErro)
        {
            try
            {
                int erros=comErro?1:0;
                using var f=new Forms.Form{Text="AS RM 1.1 — "+titulo,Width=720,Height=460,StartPosition=Forms.FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false};
                var box=new Forms.TextBox{Multiline=true,ReadOnly=true,ScrollBars=Forms.ScrollBars.Vertical,Dock=Forms.DockStyle.Fill,Text=texto.Replace("\n","\r\n"),Font=new System.Drawing.Font("Segoe UI",10),
                    BackColor=erros>0?System.Drawing.Color.MistyRose:System.Drawing.SystemColors.Window};
                var close=new Forms.Button{Text="Fechar",Dock=Forms.DockStyle.Bottom,Height=38,DialogResult=Forms.DialogResult.OK};
                f.Controls.Add(box);f.Controls.Add(close);f.AcceptButton=close;f.CancelButton=close;AcApp.ShowModalDialog(f);
            }
            catch(Exception e){try{AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nAS RM 1.1: a janela de resumo falhou ("+e.Message+"); o resultado está acima.\n");}catch{}}
        }
    }
    public static class PlanoDialogo
    {
        /// <summary>Pasta inicial: a do DWG ativo (salvo); senão Documentos. A janela do AutoCAD reabria na última pasta usada.</summary>
        public static string PastaInicial(string modelo)=>!string.IsNullOrEmpty(modelo)&&File.Exists(modelo)?Path.GetDirectoryName(Path.GetFullPath(modelo)):Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        /// <summary>Plano JSON exportado do Revit; null = cancelado.</summary>
        public static string Escolher(string titulo)
        {
            using var d=new Forms.OpenFileDialog{Title=titulo,Filter="Plano do Revit (*.json)|*.json",CheckFileExists=true,RestoreDirectory=true,
                InitialDirectory=PastaInicial(AcApp.DocumentManager.MdiActiveDocument?.Name)};
            return d.ShowDialog()==Forms.DialogResult.OK?d.FileName:null;
        }
    }
}
