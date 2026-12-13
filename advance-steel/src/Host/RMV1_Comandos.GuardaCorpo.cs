using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Windows;
using RMV1.Fluxos;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using Forms=System.Windows.Forms;

namespace RMV1
{
    public sealed partial class Commands
    {
        static void Railing(string command)
        {
            PlatformExecutor.GuardIdle();
            // Allow the existing modelling routine before project registration and between unsaved modelling edits.
            var project=File.Exists(Runtime.Model)?FlowStore.Read(Runtime.Model):null;
            if(project!=null&&!OptionsPolicy.IsPlatform(project.ActiveProfile))
                throw new InvalidOperationException("Este modelo está no perfil "+FlowPolicy.Name(project.ActiveProfile)+". Para usar os geradores de guarda-corpo, selecione Plataforma e guarda-corpo em Perfil e opções.");
            Legacy(command);
        }
        [CommandMethod("RMV1","RMV1_GUARDA_VIGA",CommandFlags.Modal)] public void RailingBeam()=>Run(()=>Railing("RMV1GC"));
        [CommandMethod("RMV1","RMV1_GUARDA_ESCADA",CommandFlags.Modal)] public void RailingStair()=>Run(()=>Railing("RMV1CE"));
        [CommandMethod("RMV1","RMV1_GUARDA_PLANO",CommandFlags.Modal)] public void RailingRevit()=>Run(()=>Railing("RMV1PLANO"));
    }
}
