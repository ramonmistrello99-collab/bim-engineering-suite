param([string]$Saida=(Join-Path $PSScriptRoot 'bin\RMV1.dll'),[switch]$SomenteValidarFontes,[ValidatePattern('^[A-Z0-9_]+$')][string]$PrefixoTeste)
$ErrorActionPreference='Stop'
if($PSVersionTable.PSEdition-ne'Core'){throw 'Use PowerShell7 (pwsh), com Roslyn e runtime .NET10.'}
# 28/10/2026: fontes diretas. base/, Flow/ e base/runtime/ são o código-fonte (editar direto); a cadeia antiga
# (snapshot dos originais + adaptadores platform/aplicar-*.py + manifesto-fontes.json) está em _historico/snapshot-ate-20261028.
if(!$SomenteValidarFontes-and!@(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Recurse -File -Filter 'RMV1_App.cs').Count){throw 'Aguardando src\Host\RMV1_App.cs da integração. Nenhuma DLL de entrega foi gerada.'}   # fase 2: módulos em subpastas
[void][Reflection.Assembly]::LoadFrom((Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll'))
function Latest([string]$path){Get-ChildItem -LiteralPath $path -Directory|Where-Object Name -like '10.*'|Sort-Object {[version]$_.Name}|Select-Object -Last 1}
$core=Latest 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App'
$desktop=Latest 'C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App'
if(!$core-or!$desktop){throw 'Runtime .NET10/WindowsDesktop10 não localizado.'}
$acad='C:\Program Files\Autodesk\AutoCAD2027'
if(!(Test-Path -LiteralPath $acad)){$acad='C:\Program Files\Autodesk\AutoCAD 2027'}
$refs=[Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
$seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach($runtime in @($desktop,$core)){
 foreach($file in Get-ChildItem -LiteralPath $runtime.FullName -Filter '*.dll'){
  if($file.Name-notmatch'^(System|Microsoft|netstandard|mscorlib|WindowsBase|PresentationCore|PresentationFramework|UIAutomation)'-or$file.Name-match'Native|DiaSymReader|VisualBasic|\.Design'-or!$seen.Add($file.Name)){continue}
  try{$refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($file.FullName))}catch [BadImageFormatException]{}
 }
}
foreach($name in @('AcMgd.dll','AcDbMgd.dll','AcCoreMgd.dll','AdWindows.dll')){$refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile((Join-Path $acad $name)))}
# 2.0 (07/11/2026): o MCP compila trechos C# da IA dentro do AS com o Roslyn que vem no AutoCAD 2027 (src/Mcp/RMV2_McpCodigo.cs).
foreach($name in @('Microsoft.CodeAnalysis.dll','Microsoft.CodeAnalysis.CSharp.dll')){$refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile((Join-Path $acad $name)))}
foreach($file in @(Get-ChildItem -LiteralPath (Join-Path $acad 'ADVS') -Filter 'AS*Mgd*.dll')+@(Get-Item -LiteralPath (Join-Path $acad 'ADVS\ASNetRuntime.dll'),(Join-Path $acad 'ADVS\DotNetRootsMgd.dll'))){
 try{$refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($file.FullName))}catch [BadImageFormatException]{}
}
# fase 2 (28/10/2026): fontes por módulo em subpastas (recursivo; base\runtime são scripts e fica fora). Ordem fixa:
# base, Flow, src e, dentro de cada um, o caminho relativo em ordem ORDINAL (antes dependia da cultura do Windows).
$sources=@(foreach($folder in @('base','Flow','src')){
 $raiz=Join-Path $PSScriptRoot $folder
 $achados=[IO.FileInfo[]]@(Get-ChildItem -LiteralPath $raiz -File -Filter '*.cs' -Recurse|Where-Object{$_.FullName-notmatch'\\base\\runtime\\'})
 $chaves=[string[]]@($achados|ForEach-Object{[IO.Path]::GetRelativePath($raiz,$_.FullName)});[Array]::Sort($chaves,$achados,[StringComparer]::Ordinal);$achados
})
# 28/10/2026 (fase 3): regras partilhadas AS x Revit (Plugins\Comum), compiladas dentro desta DLL, depois de src.
$raizComum=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\Comum'))
if(Test-Path -LiteralPath $raizComum){
 $achados=[IO.FileInfo[]]@(Get-ChildItem -LiteralPath $raizComum -File -Filter '*.cs' -Recurse)
 $chaves=[string[]]@($achados|ForEach-Object{[IO.Path]::GetRelativePath($raizComum,$_.FullName)});[Array]::Sort($chaves,$achados,[StringComparer]::Ordinal);$sources+=$achados
}
$sources += Get-Item -LiteralPath (Join-Path $PSScriptRoot '..\RVT_RM\RM_Icones.cs')
$commandNames=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
if($PrefixoTeste){
 foreach($source in $sources){
  foreach($attribute in [regex]::Matches([IO.File]::ReadAllText($source.FullName),'\[CommandMethod\(([^\]]+)\)\]')){
   foreach($quoted in [regex]::Matches($attribute.Groups[1].Value,'"([^"]+)"')){[void]$commandNames.Add($quoted.Groups[1].Value)}
  }
 }
}
$parse=[Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithLanguageVersion([Microsoft.CodeAnalysis.CSharp.LanguageVersion]::CSharp12)
$trees=[Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new();$sourceManifest=[Collections.Generic.List[object]]::new()
foreach($file in $sources){
 $beforeHash=(Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash;$text=[IO.File]::ReadAllText($file.FullName)
 if($PrefixoTeste){
  if([IO.Path]::GetFileNameWithoutExtension($Saida)-eq'RMV1'){throw 'Compilação de teste exige nome de DLL próprio.'}
  $text=[regex]::Replace($text,'\[CommandMethod\(([^\]]+)\)\]',[Text.RegularExpressions.MatchEvaluator]{param($match)
   $args=[regex]::Replace($match.Groups[1].Value,'"([^"]+)"',[Text.RegularExpressions.MatchEvaluator]{param($quoted)'"'+$PrefixoTeste+'_'+$quoted.Groups[1].Value+'"'})
   '[CommandMethod('+$args+')]'
  })
 }
 if($PrefixoTeste){
  $text=[regex]::Replace($text,'"(?<body>RMV1[A-Z0-9_]+(?: [^"\r\n]*)?)"',[Text.RegularExpressions.MatchEvaluator]{param($m)
   $body=$m.Groups['body'].Value;$name=($body-split' ',2)[0]
   if($commandNames.Contains($name)){return '"'+$PrefixoTeste+'_'+$body+'"'}
   return $m.Value
  })
 }
 $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($text,$parse,$file.FullName,[Text.Encoding]::UTF8,[Threading.CancellationToken]::None))
 if((Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash-ne$beforeHash){throw "Fonte mudou durante leitura: $($file.FullName)"}
 $sourceManifest.Add([pscustomobject]@{file=$file.FullName;sha256=$beforeHash})   # relativo ao RMV1 no manifesto final
}
# determinística: as mesmas fontes geram a mesma DLL (hash igual = nada mudou)
$options=[Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary).WithPlatform([Microsoft.CodeAnalysis.Platform]::X64).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release).WithDeterministic($true)
$compilation=[Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create([IO.Path]::GetFileNameWithoutExtension($Saida),$trees,$refs,$options)
if($SomenteValidarFontes){
 $diagnostics=@($compilation.GetDiagnostics([Threading.CancellationToken]::None)|Where-Object Severity -eq Error)
 if($diagnostics.Count){$diagnostics|Select-Object -First 40|ForEach-Object{$_.ToString()};throw 'Validação de fontes R.M.V1 falhou.'}
 "OK: $($sources.Count)fontes validadas contra AS2027/.NET10; nenhuma DLL emitida.";return
}
$outputDir=Split-Path ([IO.Path]::GetFullPath($Saida));[void][IO.Directory]::CreateDirectory($outputDir)
$stage=$Saida+'.tmp-'+[Guid]::NewGuid().ToString('N');$stream=[IO.File]::Create($stage)
try{$result=$compilation.Emit($stream)}finally{$stream.Dispose()}
if(!$result.Success){$result.Diagnostics|Where-Object Severity -eq Error|Select-Object -First 40|ForEach-Object{$_.ToString()};Remove-Item -LiteralPath $stage;throw 'Compilação R.M.V1 falhou.'}
foreach($record in $sourceManifest){if((Get-FileHash -Algorithm SHA256 -LiteralPath $record.file).Hash-ne$record.sha256){Remove-Item -LiteralPath $stage;throw "Fonte mudou durante compilação: $($record.file)"}}
Move-Item -LiteralPath $stage -Destination $Saida -Force
# runtime: tudo o que está em base/runtime (menos caches Python) vai para Legacy/, com o mesmo caminho relativo
$runtimeRoot=Join-Path $PSScriptRoot 'base\runtime'
$runtimeFiles=[Collections.Generic.List[object]]::new()
foreach($script in @(Get-ChildItem -LiteralPath $runtimeRoot -Recurse -File|Where-Object{$_.FullName-notmatch'\\__pycache__\\'-and$_.Extension-ne'.pyc'}|Sort-Object FullName)){
 $sourceHash=(Get-FileHash -Algorithm SHA256 -LiteralPath $script.FullName).Hash
 $destination=[IO.Path]::GetFullPath((Join-Path (Join-Path $outputDir 'Legacy') ([IO.Path]::GetRelativePath($runtimeRoot,$script.FullName))))
 if(!$destination.StartsWith($outputDir+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw "Runtime fora do diretório de saída: $destination"}
 [void][IO.Directory]::CreateDirectory((Split-Path $destination))
 if($PrefixoTeste){
  $runtimeText=[IO.File]::ReadAllText($script.FullName)
  foreach($prefix in @('RMV1T_','RMV1P_')){$runtimeText=$runtimeText.Replace($prefix,$PrefixoTeste+'_'+$prefix)}
  [IO.File]::WriteAllText($destination,$runtimeText,[Text.UTF8Encoding]::new(([IO.Path]::GetExtension($destination)-eq'.ps1')))
 }else{[IO.File]::Copy($script.FullName,$destination,$true)}
 $copiedHash=(Get-FileHash -Algorithm SHA256 -LiteralPath $destination).Hash
 if(!$PrefixoTeste-and$copiedHash-ne$sourceHash){throw "Hash divergente ao copiar runtime: $destination"}
 $runtimeFiles.Add([pscustomobject]@{file=$destination;sha256=$copiedHash})
}
$processDestination=Join-Path $outputDir 'Flow\Ler_Processos.ps1';[void][IO.Directory]::CreateDirectory((Split-Path $processDestination));[IO.File]::Copy((Join-Path $PSScriptRoot 'Flow\Ler_Processos.ps1'),$processDestination,$true)
$runtimeFiles.Add([pscustomobject]@{file=$processDestination;sha256=(Get-FileHash -Algorithm SHA256 -LiteralPath $processDestination).Hash})
$runtimeRel=@($runtimeFiles|ForEach-Object{[pscustomobject]@{file=[IO.Path]::GetRelativePath($outputDir,$_.file);sha256=$_.sha256}})
$sourceRel=@($sourceManifest|ForEach-Object{[pscustomobject]@{file=[IO.Path]::GetRelativePath($PSScriptRoot,$_.file);sha256=$_.sha256}})
$buildManifest=[ordered]@{contract='rmv1.compilation';version=1;utc=[DateTime]::UtcNow;target='AdvanceSteel2027/.NET10/x64';assembly=[IO.Path]::GetRelativePath($PSScriptRoot,[IO.Path]::GetFullPath($Saida));assemblySha256=(Get-FileHash -Algorithm SHA256 -LiteralPath $Saida).Hash;bytes=(Get-Item -LiteralPath $Saida).Length;sourceCount=$sources.Count;sourceMode='diretas';deterministic=$true;files=$sourceRel;runtime=$runtimeRel;loadedIntoCad=$false;installed=$false}
[IO.File]::WriteAllText(($Saida+'.build.json'),($buildManifest|ConvertTo-Json -Depth 8),[Text.UTF8Encoding]::new($false))
if($PrefixoTeste){[IO.File]::WriteAllText(($Saida+'.TEST-ONLY'),$PrefixoTeste,[Text.UTF8Encoding]::new($false))}
"OK: $Saida ($($buildManifest.bytes)bytes),$($sources.Count)fontes; SHA256$($buildManifest.assemblySha256). Não carregado/instalado."
