param(
  [string]$Ano = '2025',
  [ValidatePattern('^[A-Za-z0-9_.-]+\.dll$')]
  [string]$DllName = 'PAG_Detalhamento_2025_v5_0.dll'
)
$ErrorActionPreference = 'Stop'
if (Get-Process -Name Revit -ErrorAction SilentlyContinue) { throw 'Salve e feche todas as sessões do Revit antes de alterar o manifesto do complemento.' }
$source = Join-Path $PSScriptRoot ('bin\' + $dllName)
if (!(Test-Path -LiteralPath $source)) { throw 'Compile primeiro com build-detalhamento.ps1 no PowerShell 7.' }
$addinRoot = Join-Path $env:APPDATA ('Autodesk\Revit\Addins\' + $Ano)
$assemblyFolder = Join-Path $addinRoot 'PAG_Gold'
[IO.Directory]::CreateDirectory($assemblyFolder) | Out-Null
$destination = Join-Path $assemblyFolder $dllName
$manifestPath = Join-Path $addinRoot 'PAG_Detalhamento.addin'
if (Test-Path -LiteralPath $manifestPath) {
  $backupFolder = Join-Path $assemblyFolder ('backup-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
  [IO.Directory]::CreateDirectory($backupFolder) | Out-Null
  Copy-Item -LiteralPath $manifestPath -Destination (Join-Path $backupFolder 'PAG_Detalhamento.addin')
}
# Módulo complementar: não substitui PAG_RevitTools.dll nem seu manifesto.
Copy-Item -LiteralPath $source -Destination $destination -Force
$assemblyXml = [Security.SecurityElement]::Escape($destination)
$manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>BIM Engineering Suite - Detalhamento</Name>
    <Assembly>$assemblyXml</Assembly>
    <AddInId>CB44C61F-2F04-4E42-83D7-F84F10A9942B</AddInId>
    <FullClassName>PAGold.RevitTools.Detalhamento.App</FullClassName>
    <VendorId>PAGOLD</VendorId>
    <VendorDescription>BIM Engineering Suite - rotinas de detalhamento</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
[IO.File]::WriteAllText($manifestPath, $manifest, [Text.UTF8Encoding]::new($false))
"Instalado: $destination"
'O painel Detalhamento estará na aba RVT RM 1.1 na próxima abertura do Revit. A instalação inicial também permite carregamento pelo MCP.'
