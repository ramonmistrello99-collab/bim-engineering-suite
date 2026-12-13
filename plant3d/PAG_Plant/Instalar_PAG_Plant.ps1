<#
  Instala o PAG_Plant (comandos BIM Engineering Suite do Plant 3D 2027: PAGCONECTAR, PAGPONTAS, PAGDADOS) como pacote de carga
  automatica (%APPDATA%\Autodesk\ApplicationPlugins\PAG_Plant.bundle). Carrega SO no Plant 3D (Platform Plant3D):
  o Advance Steel e o AutoCAD puro ignoram o pacote.

  Uso:  powershell -File Instalar_PAG_Plant.ps1            -> so monta o pacote em bin\pacotes (nada instalado)
        powershell -File Instalar_PAG_Plant.ps1 -Instalar  -> monta e instala (exige TODOS os acad.exe fechados)

  - Nunca apaga: a instalacao anterior vai para bin\instalacoes_anteriores\<data>.
  - A DLL instalada leva o hash no nome (PAG_Plant_<hash12>.dll): versao nova nao briga com DLL travada.
  - Na primeira abertura do Plant pode aparecer "Security - Unsigned Executable File" para PAG_Plant_*.dll:
    "Always Load" (Sempre carregar) confia na pasta do pacote de vez; "Load Once" pergunta de novo na proxima vez.
#>
param(
  [switch]$Instalar,
  [string]$Dll = (Join-Path $PSScriptRoot 'bin\v10\PAG_Plant.dll'),
  [string]$Destino = (Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'Autodesk\ApplicationPlugins\PAG_Plant.bundle')
)
$ErrorActionPreference = 'Stop'
if ($Instalar) {
  $cad = @(Get-Process -Name acad -ErrorAction SilentlyContinue)
  if ($cad.Count) { throw "Feche o Plant 3D / Advance Steel / AutoCAD antes de instalar (acad.exe aberto: PID $(($cad | ForEach-Object Id) -join ', ')). Nada foi alterado." }
}
if (-not (Test-Path -LiteralPath $Dll)) { throw "DLL nao encontrada: $Dll (compile com build.ps1)" }
$hash = (Get-FileHash -LiteralPath $Dll -Algorithm SHA256).Hash
$versao = '1.0.10'   # v10 (06/11/2026): PAGNOVODESENHO corrigido (pasta-mãe raiz, ProjectDwgDirectory); v9 (06/11/2026): ícones (gerar_icones.ps1) e separadores na faixa; v8: + PAGNOVODESENHO (cria o desenho do modelo no projeto sem o Project Manager); v7 (05/11/2026): + faixa PAG Tubulação (PAG_Fluxo.cs); v6: PAGCONECTAR, PAGPONTAS, PAGDADOS (APAGARLINHA + AcceptChanges)
$modulo = 'PAG_Plant_' + $hash.Substring(0, 12) + '.dll'

$pacote = Join-Path $PSScriptRoot ('bin\pacotes\' + $versao + '_' + (Get-Date -Format 'yyyyMMdd_HHmmss') + '\PAG_Plant.bundle')
$conteudo = Join-Path $pacote 'Contents'
New-Item -ItemType Directory -Force $conteudo | Out-Null
Copy-Item -LiteralPath $Dll -Destination (Join-Path $conteudo $modulo)
# ícones da faixa (gerar_icones.ps1)
if (Test-Path (Join-Path $PSScriptRoot 'icones')) { Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'icones') -Destination (Join-Path $conteudo 'icones') -Recurse -Force }
# pasta dos scripts (emissão, publicação, fluxo) para os botões da faixa: Plugins\Ferramentas\Plant3D_PAG
[IO.File]::WriteAllText((Join-Path $conteudo 'PAG_Plant.raiz.txt'), (Split-Path -Parent $PSScriptRoot), (New-Object Text.UTF8Encoding($false)))
$xml = @"
<?xml version="1.0" encoding="utf-8"?>
<ApplicationPackage SchemaVersion="1.0" AutodeskProduct="AutoCAD" ProductType="Application" Name="PAG_Plant" Description="BIM Engineering Suite - PLANT RM 1.1 (faixa de tubulação e comandos do Plant 3D (PAGCONECTAR, PAGPONTAS, PAGDADOS, PAGEMITIR...)" Author="BIM Engineering Suite" AppVersion="$versao" ProductCode="{6B0E3B1C-2F4A-4C8E-9C61-5A1D0B7E3F21}" UpgradeCode="{0E7C4D52-8B3A-4F1E-A6D9-27C5B8E14A90}">
 <CompanyDetails Name="BIM Engineering Suite" />
 <Components>
  <RuntimeRequirements OS="Win64" Platform="Plant3D|PLNT3D" SeriesMin="R26.0" SeriesMax="R26.9" />
  <ComponentEntry AppName="PAG_Plant" ModuleName="./Contents/$modulo" LoadOnAutoCADStartup="True" AppDescription="BIM Engineering Suite - Plant 3D: ligar pontas (PAGCONECTAR), relatar pontas (PAGPONTAS), dados de linha/pecas (PAGDADOS)" />
 </Components>
</ApplicationPackage>
"@
[IO.File]::WriteAllText((Join-Path $pacote 'PackageContents.xml'), $xml, (New-Object Text.UTF8Encoding($false)))
"pacote: $pacote"
"modulo: $modulo (sha256 $($hash.Substring(0,12)))"
if (-not $Instalar) { 'nada instalado (use -Instalar)'; return }

if (Test-Path -LiteralPath $Destino) {
  $ant = Join-Path $PSScriptRoot ('bin\instalacoes_anteriores\' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
  New-Item -ItemType Directory -Force $ant | Out-Null
  Move-Item -LiteralPath $Destino -Destination $ant
  "instalacao anterior guardada em $ant"
}
New-Item -ItemType Directory -Force (Split-Path $Destino) | Out-Null
Copy-Item -LiteralPath $pacote -Destination $Destino -Recurse
$ok = Test-Path -LiteralPath (Join-Path $Destino "Contents\$modulo")
# o app Claude/MSIX pode virtualizar pastas novas do %APPDATA%: confere se nao caiu no LocalCache
$virt = Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -ErrorAction SilentlyContinue |
  ForEach-Object { Join-Path $_.FullName 'LocalCache\Roaming\Autodesk\ApplicationPlugins\PAG_Plant.bundle' } |
  Where-Object { Test-Path -LiteralPath $_ }
"instalado: $Destino ($ok)"
if ($virt) { "ATENCAO: copia virtualizada encontrada em $($virt -join '; ') - o Plant pode nao enxergar o pacote" }
