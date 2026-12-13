param(
  # padrão (fase 2, 28/10/2026): todas as .cs de RevitTools\ (módulos em subpastas; caminho relativo em ordem ordinal)
  # + RM_Icones.cs (na raiz, compartilhado com o Detalhamento, o Analítico e o AS)
  [string[]]$Fonte,
  [string]$Saida = (Join-Path $PSScriptRoot 'bin\PAG_RevitTools.dll')
)
if (!$Fonte) {
  $raizRT = Join-Path $PSScriptRoot 'RevitTools'
  $achados = [IO.FileInfo[]]@(Get-ChildItem -LiteralPath $raizRT -Recurse -File -Filter '*.cs')
  $chaves = [string[]]@($achados | ForEach-Object { [IO.Path]::GetRelativePath($raizRT, $_.FullName) })
  [Array]::Sort($chaves, $achados, [StringComparer]::Ordinal)
  $Fonte = @($achados | ForEach-Object FullName)
  # 28/10/2026 (fase 3): regras partilhadas AS x Revit (Plugins\Comum), compiladas dentro desta DLL
  $raizComum = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\Comum'))
  if (Test-Path -LiteralPath $raizComum) {
    $comum = [IO.FileInfo[]]@(Get-ChildItem -LiteralPath $raizComum -Recurse -File -Filter '*.cs')
    $chavesComum = [string[]]@($comum | ForEach-Object { [IO.Path]::GetRelativePath($raizComum, $_.FullName) })
    [Array]::Sort($chavesComum, $comum, [StringComparer]::Ordinal)
    $Fonte += @($comum | ForEach-Object FullName)
  }
  $Fonte += @(Join-Path $PSScriptRoot 'RM_Icones.cs')
}
# Compila o plugin PAG_RevitTools (API do Revit 2025.5 / .NET 10: a RevitAPIUI 25.5 referencia o WPF 10) com o Roslyn do PowerShell 7, sem Visual Studio.
# Só gera a DLL em bin\; para instalar: Instalar_Plugin_Revit.ps1 com o Revit fechado (o Revit trava a DLL carregada).
$ErrorActionPreference = 'Stop'
# Usa o Roslyn do PowerShell portátil, como os outros dois builds do Revit.
[void][Reflection.Assembly]::LoadFrom((Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll'))
function Ultima($raiz) { Get-ChildItem $raiz -Directory | Where-Object Name -match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } | Select-Object -Last 1 }
$netcore = Ultima 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App'
$desktop = Ultima 'C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App'      # WPF (System.Windows.Media.Color dos botões)
$revit = 'C:\Program Files\Autodesk\Revit 2025'
$refs = New-Object System.Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]
$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($d in $desktop, $netcore) {
  foreach ($f in Get-ChildItem $d.FullName -Filter '*.dll') {
    if ($f.Name -match '^(System|Microsoft|netstandard|mscorlib|PresentationCore|PresentationFramework|WindowsBase)' -and $f.Name -notmatch 'Native|DiaSymReader|VisualBasic' -and $seen.Add($f.Name)) {
      try { $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($f.FullName)) } catch {}
    }
  }
}
foreach ($f in 'RevitAPI.dll', 'RevitAPIUI.dll', 'AdWindows.dll') { $p = Join-Path $revit $f; if (Test-Path $p) { $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($p)) } }

$po = New-Object Microsoft.CodeAnalysis.CSharp.CSharpParseOptions([Microsoft.CodeAnalysis.CSharp.LanguageVersion]::CSharp12)
$arv = foreach ($fo in $Fonte) { [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($fo, [Text.Encoding]::UTF8), $po, $fo, [Text.Encoding]::UTF8, [System.Threading.CancellationToken]::None) }
$op = New-Object Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
# determinística (28/10/2026): as mesmas fontes geram a mesma DLL (hash igual = nada mudou)
$op = $op.WithPlatform([Microsoft.CodeAnalysis.Platform]::X64).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release).WithNullableContextOptions([Microsoft.CodeAnalysis.NullableContextOptions]::Disable).WithDeterministic($true)
$nome = [IO.Path]::GetFileNameWithoutExtension($Saida)
$comp = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create($nome, [Microsoft.CodeAnalysis.SyntaxTree[]]@($arv), $refs, $op)
New-Item -ItemType Directory -Force (Split-Path $Saida) | Out-Null
$tmp = "$Saida.tmp"
$fs = [IO.File]::Create($tmp)
try { $res = $comp.Emit($fs) } finally { $fs.Dispose() }
$res.Diagnostics | Where-Object { $_.Severity -eq 'Error' } | Select-Object -First 40 | ForEach-Object { $_.ToString() }
if ($res.Success) { Move-Item $tmp $Saida -Force; "OK: $Saida ($((Get-Item $Saida).Length) bytes) - .NET $($netcore.Name)" } else { Remove-Item -LiteralPath $tmp -ErrorAction SilentlyContinue; throw 'Falha ao compilar PAG_RevitTools.' }

