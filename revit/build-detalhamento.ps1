param(
  [string]$Revit = 'C:\Program Files\Autodesk\Revit 2025',
  [string]$AssemblyName = 'PAG_Detalhamento_2025_v5_0',
  # 29/10/2026: -Saida <arquivo.dll> compila fora do bin\ (testes); sem ela, bin\<AssemblyName>.dll como antes
  [string]$Saida = ''
)
$ErrorActionPreference = 'Stop'
# Usa o Roslyn do PowerShell 7, sem registrar resolvedores de assemblies.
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
# WindowsDesktop contém a WindowsBase WPF real; a do Core é apenas compatibilidade.
foreach ($runtime in @($desktopRuntime, $coreRuntime)) {
  foreach ($file in Get-ChildItem -LiteralPath $runtime.FullName -Filter '*.dll') {
    if ($file.Name -notmatch '^(System|Microsoft|netstandard|mscorlib|PresentationCore|PresentationFramework|WindowsBase)' -or
        $file.Name -match 'Native|DiaSymReader|VisualBasic' -or !$referenceNames.Add($file.Name)) { continue }
    try { $references.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($file.FullName)) }
    catch [BadImageFormatException] { }
  }
}
foreach ($name in @('RevitAPI.dll','RevitAPIUI.dll','AdWindows.dll')) {
  $references.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile((Join-Path $Revit $name)))
}
$parseOptions = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithLanguageVersion([Microsoft.CodeAnalysis.CSharp.LanguageVersion]::CSharp12)
$syntax = foreach ($sourceName in @('PAG_Detalhamento.cs', 'PAG_DetalhamentoAuto.cs', 'PAG_FluxoCore.cs', 'PAG_FluxoProjeto.cs', 'RM_Icones.cs')) {
  $sourcePath = Join-Path $PSScriptRoot $sourceName
  [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText(
    [IO.File]::ReadAllText($sourcePath), $parseOptions, $sourcePath, [Text.Encoding]::UTF8, [Threading.CancellationToken]::None)
}
$options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
$options = $options.WithPlatform([Microsoft.CodeAnalysis.Platform]::X64).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release)
$compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create($AssemblyName, [Microsoft.CodeAnalysis.SyntaxTree[]]$syntax, $references, $options)
$outputFolder = $(if ($Saida) { [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Saida)) } else { Join-Path $PSScriptRoot 'bin' })
[IO.Directory]::CreateDirectory($outputFolder) | Out-Null
$output = $(if ($Saida) { [IO.Path]::GetFullPath($Saida) } else { Join-Path $outputFolder ($AssemblyName + '.dll') })
$temporary = $output + '.tmp'
$stream = [IO.File]::Create($temporary)
try { $result = $compilation.Emit($stream) } finally { $stream.Dispose() }
if (!$result.Success) {
  $result.Diagnostics | Where-Object Severity -eq Error | Select-Object -First 20 | ForEach-Object { $_.ToString() }
  Remove-Item -LiteralPath $temporary
  throw 'Falha ao compilar PAG_Detalhamento.'
}
Move-Item -LiteralPath $temporary -Destination $output -Force
"OK: $output ($((Get-Item -LiteralPath $output).Length) bytes)"
