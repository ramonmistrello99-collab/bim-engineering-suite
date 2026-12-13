using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace RMV1
{
    public static class PlatformProgress
    {
        static ProgressWindow current;
        static readonly ProgressWatch watched=new();
        static bool listening;
        static JsonObject initial,finalState;
        static string journal,viewedJob;
        static ProgressLogTail tail=new();
        static JsonObject Latest()=>JsonSerializer.SerializeToNode(PlatformExecutor.Status()).AsObject();
        static void Bind(JsonObject state,bool watch)
        {
            initial=state.DeepClone().AsObject();finalState=null;viewedJob=ProgressState.Text(state,"jobId");journal=ProgressState.Journal(state);tail=new();
            var snapshot=ProgressState.Read(state,DateTimeOffset.UtcNow);
            if(watch)watched.Watch(snapshot,PlatformExecutor.IsBusy);
        }
        public static void Show()
        {
            if(!listening){PlatformExecutor.Finished+=Finished;listening=true;}
            ShowState(Latest(),true);
        }
        static void ShowState(JsonObject state,bool watch)
        {
            Bind(state,watch);
            if(current!=null&&!current.IsDisposed){current.WindowState=FormWindowState.Normal;Refresh();current.Activate();return;}
            var form=new ProgressWindow(
                ()=>Try(()=>{PlatformExecutor.Resume();Bind(Latest(),true);Refresh();}),
                ()=>Try(()=>{PlatformExecutor.Cancel(viewedJob);Refresh();}),
                Refresh);
            current=form;
            var timer=new Timer{Interval=1000};timer.Tick+=(s,e)=>Refresh();
            form.FormClosed+=(s,e)=>{timer.Dispose();if(current==form)current=null;};
            Refresh();timer.Start();AcApp.ShowModelessDialog(form);
        }
        static void Try(Action action){try{action();}catch(Exception error){current?.ReadError(error.Message);MessageBox.Show(error.Message,"AS RM 1.1");}}
        static void Refresh()
        {
            if(current==null||current.IsDisposed)return;
            try{
                // Stay bound to this execution when the active DWG changes.
                JsonObject state=finalState??initial;
                if(finalState==null&&journal!=null&&System.IO.File.Exists(journal)){
                    if(new System.IO.FileInfo(journal).Length>1048576)throw new InvalidOperationException("O registro da execução ultrapassou o tamanho permitido.");
                    state=JsonNode.Parse(System.IO.File.ReadAllText(journal)).AsObject();
                    if(ProgressState.Text(state,"jobId")!=viewedJob)throw new InvalidOperationException("O registro pertence a outra execução.");
                    // 26/10/2026: o pedido de cancelamento (arquivo cancel.json) passa a aparecer no painel.
                    string cancelFile=ProgressState.Text(state,"cancelFile");
                    if(cancelFile.Length>0&&System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(cancelFile))==System.IO.Path.GetDirectoryName(journal))state["cancelRequested"]=System.IO.File.Exists(cancelFile);
                }
                string log=tail.Read(journal==null?null:System.IO.Path.Combine(System.IO.Path.GetDirectoryName(journal),"job.log"));
                log=ProgressState.CleanLog(log);   // 28/10/2026 (ensaio, item 4): sem RMV1_PROGRESS nem registro cru do PowerShell (o job.log fica completo)
                current.Present(ProgressState.Read(state,DateTimeOffset.UtcNow),string.IsNullOrEmpty(log)?"As mensagens aparecerão aqui quando a etapa começar.":log.Replace("\n",Environment.NewLine),PlatformExecutor.IsBusy);
            }catch(Exception error){current.ReadError("Não foi possível ler o andamento: "+error.Message);}
        }
        static void Finished(JsonObject state)
        {
            if(!watched.Finish(ProgressState.Text(state,"jobId")))return;
            ShowState(state,false);finalState=state.DeepClone().AsObject();Refresh();
            var snapshot=ProgressState.Read(state,DateTimeOffset.UtcNow);
            if(snapshot.Failed){
                string error=snapshot.Error.Length>1400?snapshot.Error.Substring(0,1400)+"…":snapshot.Error;
                AcApp.ShowAlertDialog("AS RM 1.1 — execução interrompida\nEtapa: "+snapshot.Current+"\n\n"+error+"\n\nO resultado e as mensagens permanecem na janela Andamento.");
            }
        }
    }
}
