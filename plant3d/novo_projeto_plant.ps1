<#
  Aplica o MODELO BIM Engineering Suite (modelo_projeto\) num projeto Plant 3D 2027 NOVO, para começar o fluxo Revit -> Plant -> emissão:
    1. estilos de isométrico Final_A3 e Final_A1 em português com carimbo e logo BIM Engineering Suite (+ tradução das anotações);
    2. spec(s) da pasta specs\ copiada(s) para "Spec Sheets" e registrada(s) no Piping.dcf (registrar_spec_projeto.py);
    3. nome, descrição e número do projeto (o que o carimbo mostra) - projeto_dados.py;
    4. PAG_Projeto.json (dados que as ferramentas usam: emissão, listas, planta, publicação no OneDrive).
  Antes: crie o projeto no Plant 3D (Project Manager > New Project; métrico; pasta FORA do OneDrive, ex.:
  C:\Users\<user>\Plant3D\PRJ0001 AR COMPRIMIDO) e FECHE o Plant (o banco do projeto não pode estar aberto).
  Backup do que for trocado em <projeto>\_backup\novo_projeto_<data>.

  Uso:
    novo_projeto_plant.ps1 -Projeto "C:\Users\<user>\Plant3D\PRJ0001 AR COMPRIMIDO" -Numero PRJ0001 -PrefixoLinha 700-ARS `
      -Sistema "TUBULAÇÃO AR COMPRIMIDO DE SERVIÇO" -Servico "AR COMPRIMIDO DE SERVIÇO" -Fluido "AR COMPRIMIDO" -Spec PAG-GALV-BSP `
      -PastaProjeto "Projetos\700 - UTILIDADES +\AR COMPRIMIDO DE SERVIÇO"
  Depois: abra o projeto no Plant, crie o desenho do modelo e importe os PCF (faixa PAG Tubulação > Importar PCF). Ver FLUXO_REVIT_PLANT3D.md.
#>
param(
  [Parameter(Mandatory)][string]$Projeto,
  [Parameter(Mandatory)][string]$Numero,
  [Parameter(Mandatory)][string]$PrefixoLinha,
  [Parameter(Mandatory)][string]$Sistema,
  [Parameter(Mandatory)][string[]]$Spec,
  [string]$Area = '',
  [string]$PrefixoDocumentos = '',
  [string]$Servico = '',
  [string]$Fluido = '',
  [string]$NomeProjeto = '',
  [string]$Titulo = '',
  [string]$Unidade = 'UTILIDADES',
  [string]$PastaProjeto = '',
  [string[]]$LinhasA1 = @(),
  [string]$Python = 'python'
)
$ErrorActionPreference = 'Stop'
$aqui = Split-Path -Parent $MyInvocation.MyCommand.Path
$modelo = Join-Path $aqui 'modelo_projeto'
if (-not (Test-Path (Join-Path $Projeto 'Project.xml')) -or -not (Test-Path (Join-Path $Projeto 'Piping.dcf'))) {
  throw "não é um projeto Plant 3D (falta Project.xml/Piping.dcf): $Projeto. Crie antes no Plant: Project Manager > New Project."
}
if ($Projeto -match 'OneDrive') { throw 'projeto Plant dentro do OneDrive: o banco (.dcf) corrompe com a sincronização. Crie fora (ex.: C:\Users\<usuário>\Plant3D\).' }
if (Get-ChildItem $Projeto -Filter '*.plck' -ErrorAction SilentlyContinue) { throw 'o projeto está aberto no Plant 3D (há arquivos .plck): feche o Plant e rode de novo.' }
foreach ($s in $Spec) { foreach ($x in 'pspx', 'pspc') { if (-not (Test-Path (Join-Path $aqui "specs\$s.$x"))) { throw "spec não encontrada: specs\$s.$x (gere com o gerador da spec)" } } }
if (-not $Area) { $Area = $PrefixoLinha.Split('-')[0] }
if (-not $PrefixoDocumentos) { $PrefixoDocumentos = "$Numero-$Area-TUB" }
if (-not $Servico) { $Servico = ($Sistema -replace '^TUBULAÇÃO\s+', '') }
if (-not $NomeProjeto) { $NomeProjeto = "TUBULAÇÕES - ÁREA $Area" }
if (-not $Titulo) { $Titulo = "TUBULAÇÕES PARA $Servico" }

$bk = Join-Path $Projeto ('_backup\novo_projeto_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
New-Item -ItemType Directory -Force $bk | Out-Null
Copy-Item (Join-Path $Projeto '*.dcf'), (Join-Path $Projeto 'Project.xml') $bk
if (Test-Path (Join-Path $Projeto 'Isometric')) {
  foreach ($e in Get-ChildItem (Join-Path $modelo 'Isometric') -Directory) {
    $d = Join-Path $Projeto "Isometric\$($e.Name)"
    if (Test-Path $d) { Copy-Item $d (Join-Path $bk "Isometric\$($e.Name)") -Recurse -Force -ErrorAction SilentlyContinue }
  }
}

"== 1/4 estilos de isométrico (Final_A3, Final_A1) e logo"
$I = Join-Path $Projeto 'Isometric'
New-Item -ItemType Directory -Force $I | Out-Null
foreach ($f in Get-ChildItem (Join-Path $modelo 'Isometric') -File) { Copy-Item $f.FullName $I -Force; "   $($f.Name)" }
foreach ($e in Get-ChildItem (Join-Path $modelo 'Isometric') -Directory) {
  $d = Join-Path $I $e.Name
  New-Item -ItemType Directory -Force $d | Out-Null
  foreach ($f in Get-ChildItem $e.FullName -File) { Copy-Item $f.FullName $d -Force }
  "   estilo $($e.Name)"
}

"== 2/4 spec(s)"
$env:PYTHONIOENCODING = 'utf-8'
foreach ($s in $Spec) {
  foreach ($x in 'pspx', 'pspc') { Copy-Item (Join-Path $aqui "specs\$s.$x") (Join-Path $Projeto 'Spec Sheets') -Force }
  & $Python -I (Join-Path $aqui 'registrar_spec_projeto.py') $Projeto $s
  if ($LASTEXITCODE) { throw "registro da spec $s falhou" }
}

"== 3/4 nome, descrição e número do projeto"
& $Python -I (Join-Path $aqui 'projeto_dados.py') $Projeto --nome $NomeProjeto --descricao $Titulo --numero $Numero
if ($LASTEXITCODE) { throw 'projeto_dados.py falhou' }

"== 4/4 PAG_Projeto.json"
$cfgPy = @'
import json, sys
modelo, saida = sys.argv[1], sys.argv[2]
vals = json.load(open(sys.argv[3], encoding='utf-8-sig'))
d = json.load(open(modelo, encoding='utf-8-sig'))
d.update(vals)
d['_sobre'] = 'Dados do projeto para as ferramentas Plant3D_PAG (emissao.ps1, listas, planta, cortes, isométrico geral, publicação). Fluxo: Plugins/Ferramentas/Plant3D_PAG/FLUXO_REVIT_PLANT3D.md'
json.dump(d, open(saida, 'w', encoding='utf-8'), ensure_ascii=False, indent=2)
print('gravado', saida)
'@
$pyf = Join-Path $env:TEMP 'pag_novo_projeto_cfg.py'
[IO.File]::WriteAllText($pyf, $cfgPy, (New-Object Text.UTF8Encoding($false)))
$vals = [ordered]@{ numero = $Numero; prefixoDocumentos = $PrefixoDocumentos; prefixoLinha = $PrefixoLinha; sistema = $Sistema
  nomeProjeto = $NomeProjeto; titulo = $Titulo; area = $Area; unidade = $Unidade; servico = $Servico; fluido = $(if ($Fluido) { $Fluido } else { $Servico })
  spec = $Spec[0]; linhasA1 = @($LinhasA1); pastaProjeto = $PastaProjeto; nomeRaiz = "$Numero - $Sistema"; revisoes = @() }
$destCfg = Join-Path $Projeto 'PAG_Projeto.json'
if (Test-Path $destCfg) { Copy-Item $destCfg $bk }
$jsonVals = ($vals | ConvertTo-Json -Compress -Depth 4)
# PS 5.1 tira aspas de argumento de programa externo: passa o JSON por arquivo
$valsF = Join-Path $env:TEMP 'pag_novo_projeto_vals.json'
[IO.File]::WriteAllText($valsF, $jsonVals, (New-Object Text.UTF8Encoding($false)))
& $Python -I $pyf (Join-Path $modelo 'PAG_Projeto.json') $destCfg $valsF
if ($LASTEXITCODE) { throw 'PAG_Projeto.json não gravado' }
""
"PRONTO: $Projeto"
"   backup do que foi trocado: $bk"
"   confira/complete o PAG_Projeto.json (origemSistema, pendências, linhasA1, ortho/vista da planta depois de criar a ortho)."
"   próximo: abrir o projeto no Plant 3D, criar o desenho do modelo e importar os PCF (faixa PAG Tubulação > Importar PCF)."
