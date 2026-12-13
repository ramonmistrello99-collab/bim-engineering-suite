<#
  Atualiza a PASTA DO PROJETO no OneDrive depois de cada emissão, na estrutura pedida pelo usuário (05/11/2026:
  "LEMBRA SEMPRE DE ATUALIZAR NA PASTA PRINCIPAL O PROJETO, RESPEITANDO ESSA ESTRUTURA"):

    <PastaProjeto>\
      01 - MODELO - PLANT 3D - <Numero> - MODELO PLANT 3D FINAL - REV <rev>\   <Numero> - MODELO PLANT 3D FINAL - REV <rev>.zip
      02 - MODELO - REVIT\                                                     modelo Revit final (.rvt) - só troca com -Revit
      03 - <Sistema> - EMISSÃO REV <rev 2 dígitos>\                            01_DESENHOS_PDF, 02_DOCUMENTOS_PDF, 03_DWG, 04_CSV
      <Numero> - <Sistema> - DESENHOS / DOCUMENTOS / ESCOPO DO SERVIÇO / LISTA DE DOCUMENTOS - REV<rev>.pdf

  - Tudo o que é trocado vai antes para <Backup> (padrão: <PlantProjeto>\_backup\publicacao_<data>, fora do OneDrive).
  - As pastas 01 e 03 são achadas pelo prefixo ("01 - ", "03 - ") e renomeadas para a revisão nova.
  - Cópia EXTRAÍDA do projeto dentro da 01 não é mexida (só aviso): projeto Plant não se abre dentro do OneDrive.

  Uso: publicar_projeto.ps1 -Emissao <projeto Plant>\Entrega\REV_0 -PastaProjeto "<OneDrive>\...\Projeto N° PRJ0001 - ..." -Rev 0
         [-PlantProjeto <pasta do projeto Plant>] [-Revit <modelo.rvt>] [-Numero PRJ0001] [-Sistema "TUBULAÇÃO ÁGUA DE SERVIÇO"]
#>
param(
  [Parameter(Mandatory)][string]$Emissao,
  [Parameter(Mandatory)][string]$PastaProjeto,
  [Parameter(Mandatory)][string]$Rev,
  [string]$PlantProjeto = '',
  [string]$Revit = '',
  [string]$Numero = 'PRJ0001',
  [string]$Sistema = 'TUBULAÇÃO ÁGUA DE SERVIÇO',
  [string]$Backup = '',
  [string]$Python = 'python'
)
$ErrorActionPreference = 'Stop'
$aqui = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not (Test-Path -LiteralPath $Emissao)) { throw "emissão não encontrada: $Emissao" }
if (-not (Test-Path -LiteralPath $PastaProjeto)) { New-Item -ItemType Directory -Force $PastaProjeto | Out-Null }
$ts = Get-Date -Format 'yyyyMMdd_HHmmss'
if (-not $Backup) {
  $Backup = if ($PlantProjeto) { Join-Path $PlantProjeto "_backup\publicacao_$ts" } else { Join-Path $env:TEMP "publicacao_$ts" }
}
$revDois = if ($Rev -match '^\d+$') { '{0:00}' -f [int]$Rev } else { $Rev }

function Guardar([string]$caminho) {
  # cópia do que vai ser trocado, com o caminho relativo à pasta do projeto
  $rel = $caminho.Substring($PastaProjeto.TrimEnd('\').Length).TrimStart('\')
  $dest = Join-Path $Backup $rel
  New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
  Copy-Item -LiteralPath $caminho -Destination $dest -Recurse -Force
}
function Assinatura([string]$pasta) {
  Get-ChildItem -LiteralPath $pasta -Recurse -File | ForEach-Object { $_.FullName.Substring($pasta.Length) + '|' + $_.Length } | Sort-Object
}
function Pasta([string]$prefixo, [string]$nome, [string]$marca) {
  # acha a pasta pelo prefixo ("03 - ") e renomeia para o nome da revisão atual
  $p = @(Get-ChildItem -LiteralPath $PastaProjeto -Directory | Where-Object { $_.Name.StartsWith($prefixo) })
  if ($p.Count -gt 1) { throw "mais de uma pasta '$prefixo*' em $PastaProjeto - arrume à mão" }
  $alvo = Join-Path $PastaProjeto $nome
  if ($p.Count -eq 0) { New-Item -ItemType Directory -Force $alvo | Out-Null; "   criada: $nome"; return }
  # pasta de outro padrão (ex.: "01 - MODELO" do Revit, "02 - EMISSÃO REV03") não se renomeia (PRJ0001, 02/12/2026)
  if ($p[0].Name -ne $nome -and $p[0].Name -notlike "*$marca*") { throw "'$($p[0].Name)' não é do padrão da publicação ($marca) - decidir com o dono onde vai" }
  if ($p[0].Name -ne $nome) { Rename-Item -LiteralPath $p[0].FullName $nome; "   renomeada: $($p[0].Name) -> $nome" }
}

"== pasta principal: 4 PDFs de nome simples"
foreach ($f in Get-ChildItem -LiteralPath $PastaProjeto -File -Filter '*.pdf' | Where-Object { $_.Name -like "$Numero - * - REV*.pdf" }) {
  Guardar $f.FullName; Remove-Item -LiteralPath $f.FullName -Force
}
$pdfs = @(Get-ChildItem -LiteralPath $Emissao -File -Filter '*.pdf')
if ($pdfs.Count -ne 4) { "   ATENÇÃO: a emissão tem $($pdfs.Count) PDF(s) na raiz (esperado 4)" }
foreach ($f in $pdfs) { Copy-Item -LiteralPath $f.FullName -Destination $PastaProjeto -Force; "   $($f.Name)" }

"== 03 - emissão (só as subpastas)"
$n03 = "03 - $Sistema - EMISSÃO REV $revDois"
$v = @(Get-ChildItem -LiteralPath $PastaProjeto -Directory | Where-Object { $_.Name.StartsWith('03 - ') })
if ($v.Count -eq 1) { Guardar $v[0].FullName }
Pasta '03 - ' $n03 'EMISSÃO REV'
$p03 = Join-Path $PastaProjeto $n03
Get-ChildItem -LiteralPath $p03 -Force | Remove-Item -Recurse -Force
foreach ($d in Get-ChildItem -LiteralPath $Emissao -Directory) { Copy-Item -LiteralPath $d.FullName -Destination $p03 -Recurse -Force }
$a = @(); foreach ($d in Get-ChildItem -LiteralPath $Emissao -Directory) { $a += Assinatura $d.FullName | ForEach-Object { "$($d.Name)$_" } }
$b = @(); foreach ($d in Get-ChildItem -LiteralPath $p03 -Directory) { $b += Assinatura $d.FullName | ForEach-Object { "$($d.Name)$_" } }
if (Compare-Object ($a | Sort-Object) ($b | Sort-Object)) { throw "cópia da emissão para $n03 diferente da original (backup em $Backup)" }
"   $n03 ($($b.Count) arquivos, conferidos)"

if ($PlantProjeto) {
  "== 01 - modelo Plant 3D (zip)"
  $n01 = "01 - MODELO - PLANT 3D - $Numero - MODELO PLANT 3D FINAL - REV $Rev"
  Pasta '01 - ' $n01 'PLANT 3D'
  $p01 = Join-Path $PastaProjeto $n01
  foreach ($z in Get-ChildItem -LiteralPath $p01 -File -Filter '*.zip') { Guardar $z.FullName; Remove-Item -LiteralPath $z.FullName -Force }
  $zip = Join-Path $env:TEMP "$Numero - MODELO PLANT 3D FINAL - REV $Rev.zip"
  & $Python -I (Join-Path $aqui 'zipar_projeto_plant.py') $PlantProjeto $zip --titulo "$Numero - $Sistema" --rev $Rev
  if ($LASTEXITCODE) { throw 'zip do projeto Plant falhou' }
  Copy-Item -LiteralPath $zip -Destination $p01 -Force
  if ((Get-FileHash -LiteralPath $zip).Hash -ne (Get-FileHash -LiteralPath (Join-Path $p01 (Split-Path $zip -Leaf))).Hash) { throw 'cópia do zip diferente' }
  "   $(Split-Path $zip -Leaf)"
  foreach ($d in Get-ChildItem -LiteralPath $p01 -Directory) {
    "   ATENÇÃO: cópia extraída '$($d.Name)' na pasta 01 NÃO foi atualizada (não abrir projeto Plant dentro do OneDrive; caminhos > 260 caracteres)"
  }
}

"== 02 - modelo Revit"
Pasta '02 - ' '02 - MODELO - REVIT' 'REVIT'
$p02 = Join-Path $PastaProjeto '02 - MODELO - REVIT'
if ($Revit) {
  $d = Join-Path $p02 (Split-Path $Revit -Leaf)
  if (Test-Path -LiteralPath $d) { Guardar $d }
  Copy-Item -LiteralPath $Revit -Destination $p02 -Force
  "   $(Split-Path $Revit -Leaf)"
} else { "   mantido: $((Get-ChildItem -LiteralPath $p02 -File | ForEach-Object Name) -join ', ')" }

"== pasta do projeto: $PastaProjeto"
Get-ChildItem -LiteralPath $PastaProjeto | ForEach-Object { "   $($_.Name)" }
if (Test-Path -LiteralPath $Backup) { "   o que foi trocado está em $Backup" }
