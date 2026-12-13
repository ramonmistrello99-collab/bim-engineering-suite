param([string]$Output=(Join-Path $PSScriptRoot 'test-output\api-metadata\native-connections.json'))
$ErrorActionPreference='Stop'
# PE metadata only. No Autodesk assembly is loaded, no native API/host is invoked.
if(!('RMV1OfflineMetadata' -as [type])){
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
public sealed class RMV1MetadataProvider:ISignatureTypeProvider<string,object> {
 public string GetArrayType(string t,ArrayShape s)=>t+"["+new string(',',s.Rank-1)+"]";
 public string GetByReferenceType(string t)=>t+"&";
 public string GetFunctionPointerType(MethodSignature<string> s)=>"fnptr";
 public string GetGenericInstantiation(string t,ImmutableArray<string> a)=>t+"<"+string.Join(",",a)+">";
 public string GetGenericMethodParameter(object c,int i)=>"!!"+i;
 public string GetGenericTypeParameter(object c,int i)=>"!"+i;
 public string GetModifiedType(string m,string t,bool required)=>t;
 public string GetPinnedType(string t)=>t+" pinned";
 public string GetPointerType(string t)=>t+"*";
 public string GetPrimitiveType(PrimitiveTypeCode c)=>c.ToString();
 public string GetSZArrayType(string t)=>t+"[]";
 public string GetTypeFromDefinition(MetadataReader r,TypeDefinitionHandle h,byte b){var t=r.GetTypeDefinition(h);string n=r.GetString(t.Name),ns=r.GetString(t.Namespace);return t.GetDeclaringType().IsNil?(ns.Length==0?n:ns+"."+n):GetTypeFromDefinition(r,t.GetDeclaringType(),b)+"+"+n;}
 public string GetTypeFromReference(MetadataReader r,TypeReferenceHandle h,byte b){var t=r.GetTypeReference(h);string n=r.GetString(t.Name),ns=r.GetString(t.Namespace);return ns.Length==0?n:ns+"."+n;}
 public string GetTypeFromSpecification(MetadataReader r,object c,TypeSpecificationHandle h,byte b)=>r.GetTypeSpecification(h).DecodeSignature(this,c);
 public string Entity(MetadataReader r,EntityHandle h)=>h.IsNil?null:h.Kind==HandleKind.TypeDefinition?GetTypeFromDefinition(r,(TypeDefinitionHandle)h,0):h.Kind==HandleKind.TypeReference?GetTypeFromReference(r,(TypeReferenceHandle)h,0):h.Kind==HandleKind.TypeSpecification?GetTypeFromSpecification(r,null,(TypeSpecificationHandle)h,0):h.Kind.ToString();
}
public sealed class RMV1MetadataType {public string Name{get;set;}public string BaseType{get;set;}public List<string> Members{get;set;}=new();}
public static class RMV1OfflineMetadata {
 public static List<RMV1MetadataType> Read(string file){
  using var stream=File.OpenRead(file);using var pe=new PEReader(stream);var r=pe.GetMetadataReader();var p=new RMV1MetadataProvider();var result=new List<RMV1MetadataType>();
  foreach(var h in r.TypeDefinitions){var t=r.GetTypeDefinition(h);string name=p.GetTypeFromDefinition(r,h,0);
   if(!name.StartsWith("Autodesk.AdvanceSteel.")||!Regex.IsMatch(name,@"Bolt|Weld|Anchor|FilerObject$|AtomicElement$|ConstructionElement$|DatabaseManager$|DocumentAccess$"))continue;
   var info=new RMV1MetadataType{Name=name,BaseType=p.Entity(r,t.BaseType)};
   foreach(var mh in t.GetMethods()) {var m=r.GetMethodDefinition(mh);if((m.Attributes&MethodAttributes.MemberAccessMask)!=MethodAttributes.Public)continue;var sig=m.DecodeSignature(p,null);var parameters=new List<string>();foreach(var ph in m.GetParameters()){var v=r.GetParameter(ph);if(v.SequenceNumber>0)parameters.Add(r.GetString(v.Name));}var args=new List<string>();for(int i=0;i<sig.ParameterTypes.Length;i++)args.Add(sig.ParameterTypes[i]+" "+(i<parameters.Count?parameters[i]:"arg"+i));info.Members.Add(((m.Attributes&MethodAttributes.Static)!=0?"static ":"")+sig.ReturnType+" "+r.GetString(m.Name)+"("+string.Join(", ",args)+")");}
   result.Add(info);
  }return result;
 }
}
'@
}
$advs='C:\Program Files\Autodesk\AutoCAD 2027\ADVS'
$files=@(foreach($name in 'ASObjectsMgd.dll','ASMgd.dll','ASCADLinkMgd.dll'){
 $path=Join-Path $advs $name
 [pscustomobject]@{path=$path;sha256=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash;types=[RMV1OfflineMetadata]::Read($path)}
})
[void][IO.Directory]::CreateDirectory((Split-Path $Output))
[pscustomobject]@{contract='rmv1.offline.autodesk.metadata';version=1;hostCalled=$false;autodeskAssembliesLoaded=$false;source='Installed Autodesk 2027 PE metadata only';files=$files}|ConvertTo-Json -Depth 12|Set-Content -LiteralPath $Output -Encoding utf8
Write-Output $Output
