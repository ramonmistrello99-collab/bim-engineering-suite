param(
  [string]$Ano = '2025',
  [ValidatePattern('^[A-Za-z0-9_.-]+\.dll$')]
  [string]$DllName = 'PAG_Analitico_2025_v1_11.dll',
  # Permite instalar com o Revit aberto quando a DLL de destino ainda não existe (logo, não está em uso);
  # o Revit só lê o manifesto na próxima abertura.
  [switch]$PermitirRevitAberto
)
$ErrorActionPreference = 'Stop'
$destinoPrevio = Join-Path $env:APPDATA ('Autodesk\Revit\Addins\' + $Ano + '\PAG_Gold\' + $DllName)
if (Get-Process -Name Revit -ErrorAction SilentlyContinue) {
  if (!$PermitirRevitAberto -or (Test-Path -LiteralPath $destinoPrevio)) { throw 'Salve e feche todas as sessões do Revit antes de alterar o manifesto do complemento.' }
}
$source = Join-Path $PSScriptRoot ('bin\' + $DllName)
if (!(Test-Path -LiteralPath $source)) { throw 'Compile primeiro com build-analitico.ps1 no PowerShell 7.' }
$addinRoot = Join-Path $env:APPDATA ('Autodesk\Revit\Addins\' + $Ano)
$assemblyFolder = Join-Path $addinRoot 'PAG_Gold'
[IO.Directory]::CreateDirectory($assemblyFolder) | Out-Null
$destination = Join-Path $assemblyFolder $DllName
$manifestPath = Join-Path $addinRoot 'PAG_Analitico.addin'
if (Test-Path -LiteralPath $manifestPath) {
  $backupFolder = Join-Path $assemblyFolder ('backup-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
  [IO.Directory]::CreateDirectory($backupFolder) | Out-Null
  Copy-Item -LiteralPath $manifestPath -Destination (Join-Path $backupFolder 'PAG_Analitico.addin')
}
# Módulo complementar: não substitui PAG_RevitTools.dll, PAG_Detalhamento nem seus manifestos.
Copy-Item -LiteralPath $source -Destination $destination -Force
$assemblyXml = [Security.SecurityElement]::Escape($destination)
$manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>BIM Engineering Suite - Analitico</Name>
    <Assembly>$assemblyXml</Assembly>
    <AddInId>EA5B05A5-6A51-4D45-8DAA-D9CFFC0DF1A1</AddInId>
    <FullClassName>PAGold.RevitTools.Analitico.App</FullClassName>
    <VendorId>PAGOLD</VendorId>
    <VendorDescription>BIM Engineering Suite - modelo analitico e envio ao Robot</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
[IO.File]::WriteAllText($manifestPath, $manifest, [Text.UTF8Encoding]::new($false))
"Instalado: $destination"
'O painel Analítico estará na aba RVT RM 1.1 na próxima abertura do Revit.'
