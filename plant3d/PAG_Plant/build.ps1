param([string]$Saida = (Join-Path $PSScriptRoot 'bin\PAG_Plant.dll'))
# Compila o PAG_Plant (comandos BIM Engineering Suite para o Plant 3D 2027) com o Roslyn do pwsh 7 portátil, .NET 10.
# Determinístico: mesmas fontes = mesmo hash.
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Core') { throw 'Use o pwsh 7 portatil (Plugins\_runtime\pwsh\pwsh.exe).' }
[void][Reflection.Assembly]::LoadFrom((Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll'))
function Latest([string]$path) { Get-ChildItem -LiteralPath $path -Directory | Where-Object Name -like '10.*' | Sort-Object { [version]$_.Name } | Select-Object -Last 1 }
$core = Latest 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App'
$desktop = Latest 'C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App'
$acad = 'C:\Program Files\Autodesk\AutoCAD 2027'
$refs = [Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($runtime in @($desktop, $core)) {
  foreach ($file in Get-ChildItem -LiteralPath $runtime.FullName -Filter '*.dll') {
    if ($file.Name -notmatch '^(System|Microsoft|netstandard|mscorlib|WindowsBase|PresentationCore|PresentationFramework)' -or $file.Name -match 'Native|DiaSymReader|VisualBasic|\.Design' -or !$seen.Add($file.Name)) { continue }
    try { $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($file.FullName)) } catch [BadImageFormatException] {}
  }
}
foreach ($name in @('AcMgd.dll', 'AcDbMgd.dll', 'AcCoreMgd.dll', 'AdWindows.dll')) { $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile((Join-Path $acad $name))) }
foreach ($file in @(Get-ChildItem -LiteralPath (Join-Path $acad 'PLNT3D') -Filter 'PnP*Mgd*.dll') + @(Get-Item -LiteralPath (Join-Path $acad 'PLNT3D\PnP3dPipeUI.dll')) + @(Get-ChildItem -LiteralPath $acad -Filter 'PnP*.dll')) {
  if (!$seen.Add($file.Name)) { continue }
  try { $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($file.FullName)) } catch [BadImageFormatException] {}
}
$parse = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithLanguageVersion([Microsoft.CodeAnalysis.CSharp.LanguageVersion]::CSharp12)
$trees = [Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
foreach ($f in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | Sort-Object Name) {
  $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($f.FullName), $parse, $f.FullName, [Text.Encoding]::UTF8, [Threading.CancellationToken]::None))
}
$options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary).WithPlatform([Microsoft.CodeAnalysis.Platform]::X64).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release).WithDeterministic($true).WithNullableContextOptions([Microsoft.CodeAnalysis.NullableContextOptions]::Disable)
$comp = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('PAG_Plant', $trees, $refs, $options)
New-Item -ItemType Directory -Force (Split-Path $Saida) | Out-Null
$ms = [IO.MemoryStream]::new()
$r = $comp.Emit($ms)
$erros = $r.Diagnostics | Where-Object { $_.Severity -eq 'Error' }
if (!$r.Success) { $erros | ForEach-Object { $_.ToString() }; throw 'compilacao falhou' }
[IO.File]::WriteAllBytes($Saida, $ms.ToArray())
$h = (Get-FileHash $Saida -Algorithm SHA256).Hash
"OK $Saida  sha256 $($h.Substring(0,12))"
