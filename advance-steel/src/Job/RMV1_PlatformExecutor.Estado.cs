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
        static Process worker;static FileStream lease;static string journal,boundModel,boundGuid;
        static volatile bool ended;static int exitCode;static readonly object gate=new();
        public static bool IsBusy=>worker!=null||lease!=null;
        public static string BoundModel=>boundModel;
        public static string BoundGuid=>boundGuid;
        public static string Journal=>journal;
        public static event Action<JsonObject> Finished;
        static string Engine=>Path.Combine(Runtime.Home,"Legacy","AdvanceSteel","Tabelas_PAGold");
        static string Digest(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        // 28/10/2026 (ensaio, item 13): diário na pasta do OneDrive -> repete "Acesso negado"/arquivo em uso passageiros (ArquivoRepetido)
        static JsonObject Read(string path)=>ArquivoRepetido.Repetir(()=>JsonNode.Parse(File.ReadAllText(path)).AsObject());
        static void Write(string path,JsonObject obj)=>ArquivoRepetido.Repetir(()=>{
            string tmp=path+".tmp-"+Guid.NewGuid().ToString("N");
            try{File.WriteAllText(tmp,obj.ToJsonString(new JsonSerializerOptions{WriteIndented=true}),new UTF8Encoding(false));File.Move(tmp,path,true);}
            catch{try{File.Delete(tmp);}catch{}throw;}
        });
        static string Text(JsonObject o,string k)=>o[k]?.GetValue<string>();
        static JsonObject Node(JsonObject parent,string key){if(parent[key] is JsonObject o)return o;var created=new JsonObject();parent[key]=created;return created;}
        // 26/10/2026: quando o executor já terminou e só falta a conferência no modelo da execução, a mensagem genérica
        // ("Aguarde...") deixava o usuário esperando algo que só acontece ao voltar para aquele DWG.
        static volatile bool awaitingModel;
    }
}
