<#
  Copia o PADRÃO BIM Engineering Suite de um projeto Plant 3D que já está bom para a pasta modelo_projeto\ (o modelo dos próximos
  projetos, aplicado pelo novo_projeto_plant.ps1). Só configuração, nada de desenho gerado:
    Isometric\PAGOLD_LOGO.png, Isometric\PropertyTranslationMapping.xml (anotações em português)
    Isometric\Final_A3\ e Final_A1\: Iso.dwt, Iso_entrega.dwt (A1), Iso.atr, IsoConfig.xml, PipelinesSettings.xml
  (ficam fora: ProdIsos, PCFs, IsoCreationLog, PipelineReferenceMap, *.bak*). As specs vêm da pasta specs\ (geradores).
  O modelo anterior vai para modelo_projeto\_anteriores\<data> (não apaga).

  Uso: capturar_modelo_projeto.ps1 -De "C:\Users\<user>\Plant3D\PROJECT_700_UTILITIES"
#>
param(
  [Parameter(Mandatory)][string]$De,
  [string[]]$Estilos = @('Final_A3', 'Final_A1')
)
$ErrorActionPreference = 'Stop'
$aqui = Split-Path -Parent $MyInvocation.MyCommand.Path
$modelo = Join-Path $aqui 'modelo_projeto'
$I = Join-Path $De 'Isometric'
if (-not (Test-Path (Join-Path $De 'Project.xml'))) { throw "não é um projeto Plant 3D: $De" }
$destI = Join-Path $modelo 'Isometric'
if (Test-Path $destI) {
  $ant = Join-Path $modelo ('_anteriores\' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
  New-Item -ItemType Directory -Force $ant | Out-Null
  Move-Item $destI $ant
  "modelo anterior: $ant"
}
New-Item -ItemType Directory -Force $destI | Out-Null
foreach ($f in 'PAGOLD_LOGO.png', 'PropertyTranslationMapping.xml') { Copy-Item (Join-Path $I $f) $destI }
foreach ($e in $Estilos) {
  $d = Join-Path $destI $e
  New-Item -ItemType Directory -Force $d | Out-Null
  foreach ($f in 'Iso.dwt', 'Iso_entrega.dwt', 'Iso.atr', 'IsoConfig.xml', 'PipelinesSettings.xml') {
    $o = Join-Path $I "$e\$f"
    if (Test-Path $o) { Copy-Item $o $d }
  }
}
Get-ChildItem $destI -Recurse -File | ForEach-Object { "   " + $_.FullName.Substring($modelo.Length + 1) }
"modelo capturado de $De"
