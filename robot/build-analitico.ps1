param(
  [string]$Revit = 'C:\Program Files\Autodesk\Revit 2025',
  [string]$Robot = 'C:\Program Files\Autodesk\Robot Structural Analysis Professional 2025\Exe',
  [string]$AssemblyName = 'PAG_Analitico_2025_v1_11'
)
$ErrorActionPreference = 'Stop'
# Usa o Roslyn do PowerShell 7, sem registrar resolvedores de assemblies (mesmo padrão do build-detalhamento.ps1).
[void][Reflection.Assembly]::LoadFrom((Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll'))
function LatestRuntime([string]$root) {
  Get-ChildItem -LiteralPath $root -Directory |
    Where-Object Name -match '^\d+\.\d+\.\d+$' |
    Sort-Object { [version]$_.Name } | Select-Object -Last 1
}
$coreRuntime = LatestRuntime 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App'
$desktopRuntime = LatestRuntime 'C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App'
$references = [Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
$referenceNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($runtime in @($desktopRuntime, $coreRuntime)) {
  foreach ($file in Get-ChildItem -LiteralPath $runtime.FullName -Filter '*.dll') {
    if ($file.Name -notmatch '^(System|Microsoft|netstandard|mscorlib|PresentationCore|PresentationFramework|WindowsBase)' -or
        $file.Name -match 'Native|DiaSymReader|VisualBasic' -or !$referenceNames.Add($file.Name)) { continue }
    try { $references.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($file.FullName)) }
    catch [BadImageFormatException] { }
  }
}
foreach ($name in @('RevitAPI.dll','RevitAPIUI.dll')) {
  $references.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile((Join-Path $Revit $name)))
}
# Tipos COM do Robot embutidos no DLL (NoPIA): o add-in não depende do Interop.RobotOM.dll em tempo de execução.
$robotRef = [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile((Join-Path $Robot 'Interop.RobotOM.dll'))
$references.Add($robotRef.WithEmbedInteropTypes($true))
$parseOptions = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithLanguageVersion([Microsoft.CodeAnalysis.CSharp.LanguageVersion]::CSharp12)
$syntax = foreach ($sourcePath in @((Join-Path $PSScriptRoot 'src\PAG_Analitico.cs'), (Join-Path $PSScriptRoot '..\RM_Icones.cs'))) {
  [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText(
    [IO.File]::ReadAllText($sourcePath), $parseOptions, $sourcePath, [Text.Encoding]::UTF8, [Threading.CancellationToken]::None) }
$options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
$options = $options.WithPlatform([Microsoft.CodeAnalysis.Platform]::X64).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release)
$compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create($AssemblyName, [Microsoft.CodeAnalysis.SyntaxTree[]]@($syntax), $references, $options)
$outputFolder = Join-Path $PSScriptRoot 'bin'
[IO.Directory]::CreateDirectory($outputFolder) | Out-Null
$output = Join-Path $outputFolder ($AssemblyName + '.dll')
$temporary = $output + '.tmp'
$stream = [IO.File]::Create($temporary)
try { $result = $compilation.Emit($stream) } finally { $stream.Dispose() }
if (!$result.Success) {
  $result.Diagnostics | Where-Object Severity -eq Error | Select-Object -First 25 | ForEach-Object { $_.ToString() }
  Remove-Item -LiteralPath $temporary
  throw 'Falha ao compilar PAG_Analitico.'
}
Move-Item -LiteralPath $temporary -Destination $output -Force
"OK: $output ($((Get-Item -LiteralPath $output).Length) bytes)"
