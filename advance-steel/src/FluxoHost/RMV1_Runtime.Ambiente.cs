// R.M.V1: native host adapter. No SQL writes, numbering, NC dependency or geometric scaling.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Autodesk.AdvanceSteel.CADAccess;
using Autodesk.AdvanceSteel.ConstructionTypes;
using Autodesk.AdvanceSteel.DerivedDocuments;
using Autodesk.AdvanceSteel.DocumentManagement;
using Autodesk.AdvanceSteel.Modelling;
using Autodesk.AdvanceSteel.Services;
using Autodesk.AutoCAD.ApplicationServices;
using RMV1.Fluxos;
using RMV1.Materials;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using Db=Autodesk.AutoCAD.DatabaseServices;
using AsId=Autodesk.AdvanceSteel.CADLink.Database.ObjectId;

namespace RMV1
{
    public sealed class IssueSettings
    {
        public string ProjectCode {get;set;}="";
        public string ProjectName {get;set;}="";
        public string Revision {get;set;}="";
        public string IssueType {get;set;}="B";
        // 30/10/2026 (tanque): campos do carimbo que o fluxo não preenchia (CLIENTE, LOCAL, PROJ., DES.); vazios = o carimbo fica como o AS deixa
        public string Client {get;set;}="";
        public string Location {get;set;}="";
        public string Designer {get;set;}="";
        public string Detailer {get;set;}="";
        public bool IncludeBom {get;set;}=true;
        public bool ExportPdf {get;set;}=true;
        public bool ExportPlainDwg {get;set;}=true;
    }
    public static partial class Runtime
    {
        sealed class WorkingDatabaseScope:IDisposable
        {
            readonly Db.Database previous;
            public WorkingDatabaseScope(Db.Database database){previous=Db.HostApplicationServices.WorkingDatabase;Db.HostApplicationServices.WorkingDatabase=database;}
            public void Dispose()=>Db.HostApplicationServices.WorkingDatabase=previous;
        }
        public static readonly JsonSerializerOptions Json=new(){WriteIndented=true};
        public static string Home=>Path.GetDirectoryName(typeof(Runtime).Assembly.Location);
        public static string Model=>AcApp.DocumentManager.MdiActiveDocument?.Name??"";
        /// <summary>Caminho de dependências.json (pacote instalado: absoluto; pasta RMV1 portátil: relativo à pasta do arquivo).</summary>
        public static string Dependency(string key)
        {
            foreach(string dir in new[]{Home,Path.GetFullPath(Path.Combine(Home,".."))})
            {
                string f=Path.Combine(dir,"dependencias.json");if(!File.Exists(f))continue;
                using var cfg=JsonDocument.Parse(File.ReadAllText(f));string v=cfg.RootElement.GetProperty(key).GetString()??"";
                return Path.IsPathRooted(v)?v:Path.GetFullPath(Path.Combine(dir,v));
            }
            throw new InvalidOperationException("dependencias.json do AS RM 1.1 não encontrado ao lado do plugin.");
        }
        public static string Hash(string file){using var s=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);return Convert.ToHexString(SHA256.HashData(s));}
        static string Digest(object value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value))));
        public static void Save(string file,object value)=>FlowStore.Write(file,value);
        public static string Output(FlowProject p)=>FlowStore.Output(p.ModelPath,p.ActiveProfile);
        public static IssueSettings Issue()
        {
            if(File.Exists(Model+".rmv1.obra.json"))return JsonSerializer.Deserialize<IssueSettings>(File.ReadAllText(Model+".rmv1.obra.json"));
            string platform=Base.Painel.Obra.Achar(Model);if(platform==null)return new();
            using var json=JsonDocument.Parse(File.ReadAllText(platform));var cfg=json.RootElement;
            string S(JsonElement o,string k)=>o.TryGetProperty(k,out var v)?v.GetString()??"":"";
            var revision=cfg.GetProperty("revisao");var hasAttrs=cfg.TryGetProperty("atributos_comuns",out var attrs);
            return new IssueSettings{ProjectCode=hasAttrs?S(attrs,"PROJECT_NO"):"",ProjectName=S(cfg,"projeto"),Revision=S(revision,"rev"),IssueType=S(revision,"te"),
                Client=hasAttrs?S(attrs,"CLIENT"):"",Location=hasAttrs?S(attrs,"BUILDING_LOCATION"):"",Designer=hasAttrs?S(attrs,"DESIGNER"):"",Detailer=S(revision,"des")};
        }
        public static void GuardSaved()
        {
            if(!File.Exists(Model))throw new InvalidOperationException("Abra e salve o modelo do Advance Steel.");
            if(FlowPolicy.UnsavedObjectChanges(Convert.ToInt32(AcApp.GetSystemVariable("DBMOD"))))throw new InvalidOperationException("Salve o modelo antes de executar o AS RM 1.1.");
            SyncModelPath();
        }
    }
}
