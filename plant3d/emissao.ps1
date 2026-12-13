<#
  Emissão completa da tubulação (padrão BIM Engineering Suite) a partir do projeto Plant 3D, sem abrir o Plant:
    DESENHOS: planta geral (pos_planta.ps1, com as marcas de corte) + cortes e elevações (cortes_elevacoes.py)
              + isométrico geral (iso_geral.py) + isométricos (pos_iso.ps1) + desenhos de spool (pos_iso.ps1, Spool_A3)
    DOCUMENTOS: notas gerais, escopo de fornecimento e serviços, listas de linhas, materiais e soldas/END
              (listas_tubulacao.py) + lista de corte consolidada da oficina (lista_corte_consolidada.py, das listas de
              corte dos isométricos) + lista de documentos (lista_documentos.py).
  Os isométricos, os spools e a ortho da planta têm de estar gerados no Plant antes (Create Production Iso com os
  estilos Final_A1/Final_A3/Spool_A3; ortho da planta).

  Pasta da emissão: <projeto>\Entrega\REV_<rev>\
     (pasta principal: só 4 PDFs, nome simples <NomeRaiz> - ... - REV<rev>.pdf; nas subpastas, nome padrão)
     <NomeRaiz> - DESENHOS - REV<rev>.pdf           jogo de DESENHOS do projeto (só desenhos, na ordem da lista)
     <NomeRaiz> - DOCUMENTOS - REV<rev>.pdf         DOCUMENTOS num PDF: lista de documentos, listas (A4 deitado) e por
                                                    sem as NOTAS GERAIS (pedido do usuário 06/11/2026; ficam só em 02_DOCUMENTOS_PDF) e sem o ESCOPO (enviado separado)
     <NomeRaiz> - LISTA DE DOCUMENTOS - REV<rev>.pdf  lista de documentos (também em 02_DOCUMENTOS_PDF como <LD>_REV<rev>.pdf)
     <NomeRaiz> - ESCOPO DO SERVIÇO - REV<rev>.pdf  escopo (também em 02_DOCUMENTOS_PDF como <ES>_REV<rev>.pdf)
     01_DESENHOS_PDF\    um PDF por desenho (planta, cortes, isométrico geral, isométricos, spools por linha)
     02_DOCUMENTOS_PDF\  um PDF por documento (notas gerais, escopo, listas) - separados do jogo de desenhos
     03_DWG\             nativos (DWG 2018): planta, cortes, isométrico geral; ISOMETRICOS\ e SPOOLS\; PAGOLD_LOGO.png
                         em cada pasta (logo é imagem externa: manter junto)
     04_CSV\             listas editáveis (abrem no Excel)

  Uso: emissao.ps1 -Projeto "<pasta do projeto Plant>" -Rev A -RevDescricao "EMITIDO PARA APROVAÇÃO" -Finalidade "APROVAÇÃO"
#>
param(
  [Parameter(Mandatory)][string]$Projeto,
  [string]$Rev = 'A',
  [string]$RevDescricao = 'EMITIDO PARA APROVAÇÃO',
  [string]$Finalidade = 'APROVAÇÃO',
  # dados do projeto: <Projeto>\PAG_Projeto.json (modelo em modelo_projeto\PAG_Projeto.json). Os parâmetros abaixo só
  # precisam ser passados para trocar um valor do arquivo nesta emissão.
  [string]$Config = '',
  # revisões anteriores no quadro de revisões dos desenhos: 'A|EMITIDO PARA APROVAÇÃO|05/11/2026;...' (mais antiga primeiro).
  # Vazio = as do "revisoes" do PAG_Projeto.json (a emissão grava lá cada revisão emitida)
  [string]$RevAnteriores = '',
  [string]$Prefixo = '',
  [string]$PrefixoLinha = '',
  [string]$NomeJogo = '',
  # nome simples dos 4 PDFs da pasta principal: "<NomeRaiz> - DESENHOS - REV0.pdf" etc. (pedido do usuário 05/11/2026,
  # como no tanque "PRJ0001 - TANQUE - DESENHOS - REV0"); nas subpastas fica o nome padrão (nº do documento). Vazio = "<nº> - <sistema>"
  [string]$NomeRaiz = '',
  # pasta do projeto no OneDrive: SEMPRE atualizada no fim da emissão (publicar_projeto.ps1, estrutura 01/02/03 + 4 PDFs)
  # - pedido do usuário 05/11/2026; -NaoPublicar pula (ensaios)
  [string]$PastaProjeto = '',
  [string]$Sistema = '',
  [string]$Revit = '',
  [switch]$NaoPublicar,
  [string]$NomeProjeto = '',
  [string]$Titulo = '',
  [string]$Area = '',
  [string]$NumeroProjeto = '',
  [string]$Linhas = '',
  [string]$Servico = '',
  [string]$Spec = '',
  [string]$Unidade = '',
  [string]$Pressao = '',
  [string]$Temperatura = '',
  [string]$Ortho = '',
  [string]$VistaPlanta = '',
  [double]$GiroPlanta = 0,
  [double]$EscalaPlanta = 200,
  [string]$VpPlanta = '420,345',
  # desenhos de spool separados (um A3 por spool). Padrão: NÃO - spools identificados nos isométricos (menos folhas;
  # pedido do usuário 05/11/2026: "usar menos folhas possível")
  [switch]$DesenhosSpool,
  # só o passo 0 (conferência das listas de corte dos isométricos) - botão "Conferir listas" do Plant (PAGCONFERIR)
  [switch]$SoConferir,
  # só a publicação na pasta do projeto no OneDrive de uma emissão já feita (Entrega\REV_<rev>) - botão PAGPUBLICAR
  [switch]$SoPublicar,
  [string]$Acc = 'C:\Program Files\Autodesk\AutoCAD 2027\accoreconsole.exe',
  [string]$Python = 'python'
)
$ErrorActionPreference = 'Stop'
$aqui = Split-Path -Parent $MyInvocation.MyCommand.Path
# ---- dados do projeto (PAG_Projeto.json): o que veio na linha de comando prevalece
if (-not $Config) { $Config = Join-Path $Projeto 'PAG_Projeto.json' }
if (-not (Test-Path -LiteralPath $Config)) {
  throw "Projeto sem $Config. Copie modelo_projeto\PAG_Projeto.json para a pasta do projeto Plant e preencha (ou use novo_projeto_plant.ps1)."
}
$cfg = [IO.File]::ReadAllText($Config, [Text.Encoding]::UTF8) | ConvertFrom-Json
$mapa = [ordered]@{ numero = 'NumeroProjeto'; prefixoDocumentos = 'Prefixo'; prefixoLinha = 'PrefixoLinha'; sistema = 'Sistema'
  nomeProjeto = 'NomeProjeto'; titulo = 'Titulo'; area = 'Area'; servico = 'Servico'; spec = 'Spec'; ortho = 'Ortho'
  vistaPlanta = 'VistaPlanta'; giroPlanta = 'GiroPlanta'; escalaPlanta = 'EscalaPlanta'; vpPlanta = 'VpPlanta'; pastaProjeto = 'PastaProjeto'
  revit = 'Revit'; nomeRaiz = 'NomeRaiz'; nomeJogo = 'NomeJogo'; unidade = 'Unidade'; pressao = 'Pressao'; temperatura = 'Temperatura' }
foreach ($k in $mapa.Keys) {
  $v = $cfg.$k
  if ($null -ne $v -and "$v" -ne '' -and -not $PSBoundParameters.ContainsKey($mapa[$k])) { Set-Variable -Name $mapa[$k] -Value $v }
}
foreach ($obrig in 'NumeroProjeto', 'Prefixo', 'PrefixoLinha', 'Sistema', 'Spec') {
  if (-not (Get-Variable $obrig -ValueOnly)) { throw "PAG_Projeto.json sem o campo de $obrig" }
}
if (-not $NomeRaiz) { $NomeRaiz = "$NumeroProjeto - $Sistema" }
if (-not $NomeJogo) { $NomeJogo = ($NomeRaiz -replace '[^\w]+', '_').Trim('_') }
if ($PastaProjeto -and -not [IO.Path]::IsPathRooted($PastaProjeto)) { $PastaProjeto = Join-Path ([Environment]::GetFolderPath('MyDocuments')) $PastaProjeto }
if ($Revit -and -not [IO.Path]::IsPathRooted($Revit)) { $Revit = Join-Path ([Environment]::GetFolderPath('MyDocuments')) $Revit }
if ($Ortho -and -not [IO.Path]::IsPathRooted($Ortho)) { $Ortho = Join-Path $Projeto $Ortho }
$revisoes = @($cfg.revisoes | Where-Object { $_ -and $_.rev -ne $Rev })
if (-not $PSBoundParameters.ContainsKey('RevAnteriores') -and $revisoes) {
  $RevAnteriores = ($revisoes | ForEach-Object { "$($_.rev)|$($_.descricao)|$($_.data)" }) -join ';'
}
$env:PAG_PROJETO_JSON = $Config
"projeto: $NumeroProjeto - $Sistema (linhas $PrefixoLinha-*, spec $Spec); revisões anteriores: $(if ($RevAnteriores) { $RevAnteriores } else { 'nenhuma' })"

$I = Join-Path $Projeto 'Isometric'
$logo = Join-Path $I 'PAGOLD_LOGO.png'
if (-not $Ortho) { $Ortho = (Get-ChildItem (Join-Path $Projeto 'Orthos\DWGs') -Filter '*.dwg' | Select-Object -First 1).FullName }
$E = Join-Path $Projeto "Entrega\REV_$Rev"
if ($SoPublicar) {
  if (-not (Test-Path -LiteralPath $E)) { throw "não há emissão em ${E} - emita primeiro" }
  if (-not $PastaProjeto) { throw 'PAG_Projeto.json sem "pastaProjeto" (pasta do projeto no OneDrive)' }
  & (Join-Path $aqui 'publicar_projeto.ps1') -Emissao $E -PastaProjeto $PastaProjeto -Rev $Rev -PlantProjeto $Projeto `
    -Numero $NumeroProjeto -Sistema $Sistema -Revit $Revit -Python $Python
  return
}
$trab = Join-Path $env:TEMP ("pag_emissao_" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $trab | Out-Null
$hoje = Get-Date -Format 'dd/MM/yyyy'
$env:PYTHONIOENCODING = 'utf-8'
$comuns = @{ Projeto = $NomeProjeto; Titulo = $Titulo; Area = $Area; NumeroProjeto = $NumeroProjeto; Rev = $Rev; RevDescricao = $RevDescricao; RevAnteriores = $RevAnteriores }
# carimbo: unidade, pressão e temperatura máximas (vazio = padrão de cada script: UTILIDADES / A DEFINIR)
foreach ($c in 'Unidade', 'Pressao', 'Temperatura') { $v = Get-Variable $c -ValueOnly; if ($v) { $comuns[$c] = $v } }
$numPL = "$Prefixo-PL-001"; $numCE = "$Prefixo-CE-001"; $numIG = "$Prefixo-IG-001"
$carimboA1 = "$I\Final_A1\Iso_entrega.dwt"

# PCFs: as linhas de "linhasA1" (linha complexa) saem em A1 (estilo Final_A1), as demais em A3 (Final_A3)
$linhasA1 = @($cfg.linhasA1 | Where-Object { $_ })
$isoPastas = @("$I\Final_A3\ProdIsos\Drawings") + $(if ($linhasA1) { @("$I\Final_A1\ProdIsos\Drawings") } else { @() })
$spPasta = "$I\Spool_A3\ProdIsos\Drawings"
$pcfsA3 = @(Get-ChildItem "$I\Final_A3\PCFs" -Filter "$PrefixoLinha-*.pcf" | Where-Object { $linhasA1 -notcontains $_.BaseName } | Sort-Object Name | ForEach-Object { $_.FullName })
$pcfsA1 = @($linhasA1 | ForEach-Object { "$I\Final_A1\PCFs\$_.pcf" })
foreach ($f in $pcfsA1) { if (-not (Test-Path $f)) { throw "falta o isométrico A1 de $([IO.Path]::GetFileNameWithoutExtension($f)) (Create Production Iso com o estilo Final_A1)" } }
foreach ($l in $linhasA1) { if (Test-Path "$I\Final_A3\ProdIsos\Drawings\$l.dwg") { throw "$l tem isométrico A1 e A3: tire o $l.dwg de Final_A3\ProdIsos\Drawings (a linha sai em A1)" } }
$pcfs = @($pcfsA1 + $pcfsA3 | Sort-Object { [IO.Path]::GetFileName($_) })
if (-not $pcfs) { throw "nenhum PCF $PrefixoLinha-*.pcf em $I\Final_A3\PCFs: gere os isométricos no Plant (Create Production Iso)" }
$nomesLinhas = @($pcfs | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) })
# toda linha do MODELO (Piping.dcf, linhas com peças) precisa de isométrico: os PCFs acima só existem para as linhas que
# o Create Production Iso gerou, então uma linha que falhou sumia da emissão sem aviso (06/11/2026, PRJ0001: 700-ARS-001)
$dcf = Join-Path $Projeto 'Piping.dcf'
if (Test-Path $dcf) {
  $dcfCopia = Join-Path $env:TEMP ("pag_dcf_" + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.dcf')
  Copy-Item $dcf $dcfCopia -Force     # cópia: o Plant pode estar com o banco aberto
  $doModelo = @(& $Python -I -c "import sqlite3,sys; c=sqlite3.connect(sys.argv[1]); print('\n'.join(sorted({r[0] for r in c.execute('select g.Tag from P3dLineGroup g join P3dLineGroupPartRelationship p on p.LineGroup=g.PnPID') if r[0] and r[0].startswith(sys.argv[2] + '-')})))" $dcfCopia $PrefixoLinha | Where-Object { $_ })
  Remove-Item $dcfCopia -Force -ErrorAction SilentlyContinue
  $semIso = @($doModelo | Where-Object { $nomesLinhas -notcontains $_ })
  if ($semIso) { throw "linha(s) do modelo sem isométrico: $($semIso -join ', ') (Create Production Iso; ver gerar_isos_teclado.ps1)" }
  "linhas do modelo: $($doModelo.Count), todas com isométrico"
}
if (-not $Linhas) {
  $a = $nomesLinhas[0]; $b = $nomesLinhas[-1]
  $Linhas = if ($nomesLinhas.Count -eq 1) { $a } elseif ($a.Substring(0, $a.LastIndexOf('-')) -eq $b.Substring(0, $b.LastIndexOf('-'))) { "$a A $($b.Substring($b.LastIndexOf('-') + 1))" } else { "$a A $b" }
}

"== 0/8 conferência das listas dos isométricos (corte completa, nenhuma tabela fora da folha)"
$conf = @()
$conf += & (Join-Path $aqui 'conferir_listas_iso.ps1') -Desenhos "$I\Final_A3\ProdIsos\Drawings" -Largura 420 -Pcf $pcfsA3 -Prefixo $PrefixoLinha
if ($pcfsA1) { $conf += & (Join-Path $aqui 'conferir_listas_iso.ps1') -Desenhos "$I\Final_A1\ProdIsos\Drawings" -Largura 841 -Pcf $pcfsA1 -Prefixo $PrefixoLinha }
$conf | Where-Object { $_ -notmatch '^RESULTADO' } | ForEach-Object { "   $_" }
if ($conf | Where-Object { $_ -match 'INCOMPLETA|TABELA FORA' }) { throw 'lista de corte incompleta em isométrico: regerar com menos peças por folha (ver LEIA-ME)' }
if ($SoConferir) { 'LISTAS DE CORTE COMPLETAS: pode emitir.'; Remove-Item $trab -Recurse -Force -ErrorAction SilentlyContinue; return }
"== 1/8 isométricos"
& (Join-Path $aqui 'pos_iso.ps1') -Desenhos $isoPastas -Entrega "$trab\iso\DWG" -SaidaPdf "$trab\iso\PDF" -Jogo 'ISOS' -Somente $nomesLinhas -Servico $Servico @comuns 2>&1 | Select-Object -Last 2
"== 2/8 desenhos de spool"
$temSpool = $DesenhosSpool -and (Test-Path $spPasta) -and (Get-ChildItem $spPasta -Filter '*.dwg')
if ($temSpool) {
  & (Join-Path $aqui 'pos_iso.ps1') -Desenhos $spPasta -Entrega "$trab\sp\DWG" -SaidaPdf "$trab\sp\PDF" -Jogo 'SPOOLS' -Tipo 'SPOOL' -Spool -SufixoArquivo '-SPOOLS' @comuns 2>&1 | Select-Object -Last 2
} else { '   desenhos de spool: não (só para conjunto soldado fora de padrão; neste sistema não há)' }
"== 3/8 cortes e elevações"
& (Join-Path $aqui 'gerar_iso_geral.ps1') -Gerador 'cortes_elevacoes.py' -ArgsGerador @('--planta', $numPL, '--numero', $numCE) -Tipo 'CORTES' -Escala 'INDICADA' `
  -Pcf $pcfs -Entrega "$trab\ce" -SaidaPdf "$trab\ce" -Numero $numCE -Carimbo $carimboA1 -Linhas $Linhas -Servico $Servico -Spec $Spec @comuns 2>&1 | Select-Object -Last 1
"== 4/8 planta geral (com as marcas de corte)"
& (Join-Path $aqui 'pos_planta.ps1') -Ortho $Ortho -Numero $numPL -Pcf $pcfs -Entrega "$trab\pl" -SaidaPdf "$trab\pl" -Vista $VistaPlanta -Giro $GiroPlanta -Escala $EscalaPlanta -Vp $VpPlanta `
  -Cortes "$trab\ce\$numCE.cortes.json" -Linhas $Linhas -Servico $Servico -Spec $Spec @comuns 2>&1 | Select-Object -Last 1
"== 5/8 isométrico geral"
& (Join-Path $aqui 'gerar_iso_geral.ps1') -Pcf $pcfs -Entrega "$trab\ig" -SaidaPdf "$trab\ig" -Numero $numIG -Carimbo $carimboA1 `
  -Linhas $Linhas -Servico $Servico -Spec $Spec @comuns 2>&1 | Select-Object -Last 1

"== 6/8 soldas de campo nos isométricos (marcas SC) e spools por linha"
$scr = Join-Path $trab 'sc.scr'
# na mesma passada: as tabelas dos isométricos emitidos (lista de corte consolidada da oficina, LC-001 - 06/11/2026)
$lspTab = '(defun pagcells (/ ss i d) (setq ss (ssget "X" ''((0 . "ACAD_TABLE"))) i 0) (if ss (repeat (sslength ss) (setq d (entget (ssname ss i)) i (1+ i)) (princ (strcat "
PAGTAB_INI|" (rtos (car (cdr (assoc 10 d))) 2 1))) (foreach p d (if (= (car p) 302) (princ (strcat "
PAGCEL|" (cdr p))))) (princ "
PAGTAB_FIM"))) (princ))'
[IO.File]::WriteAllText($scr, '(defun pagsc2 (/ ss i d n) (setq n 0 ss (ssget "X" ''((0 . "TEXT,MTEXT"))) i 0) (if ss (repeat (sslength ss) (setq d (entget (ssname ss i)) i (1+ i)) (if (wcmatch (strcase (cdr (assoc 1 d))) "*;SC},SC") (setq n (1+ n))))) (princ (strcat "\nPAGSC2 " (itoa n))) (princ))' + "`r`n(pagsc2)`r`n$lspTab`r`n(pagcells)`r`n_.QUIT _Y`r`n", [Text.Encoding]::GetEncoding(1252))
$celIso = [Collections.Generic.List[string]]::new()
$campo = @(); $folhas = @(); $spools = @(); $semSpool = @()
$nPag = { param($f) & $Python -I -c "import sys, pypdfium2 as p; print(len(p.PdfDocument(sys.argv[1])))" $f }
foreach ($dwg in Get-ChildItem "$trab\iso\DWG" -Filter "$PrefixoLinha-*.dwg" | Sort-Object Name) {
  Copy-Item $dwg.FullName "$trab\sc_tmp.dwg" -Force
  $p = Start-Process $Acc -ArgumentList "/i `"$trab\sc_tmp.dwg`" /s `"$scr`" /l en-US" -NoNewWindow -PassThru -RedirectStandardOutput "$trab\sc.log"
  if (-not $p.WaitForExit(180000)) { Stop-Process -Id $p.Id -Force }
  $v = (((Get-Content "$trab\sc.log" -Raw) -replace "`0", '') -split "`r?`n" | Where-Object { $_ -match '^PAGSC2 \d' } | ForEach-Object { ($_ -split ' ')[1] }) | Select-Object -First 1
  $campo += "$($dwg.BaseName)=$v"
  $celIso.Add("ARQ|$($dwg.BaseName)")
  foreach ($l in (((Get-Content "$trab\sc.log" -Raw -Encoding UTF8) -replace "`0", '') -split "`r?`n")) { if ($l -match '^PAG(CEL\||TAB_)') { $celIso.Add($l) } }
  $folhas += "$($dwg.BaseName)=$(& $nPag (Join-Path "$trab\iso\PDF" "$($dwg.BaseName).pdf"))"
  $spPdf = Join-Path "$trab\sp\PDF" "$($dwg.BaseName).pdf"
  if (Test-Path $spPdf) { $spools += "$($dwg.BaseName)=$(& $nPag $spPdf)" } elseif ($temSpool) { $semSpool += $dwg.BaseName }
}
if ($semSpool) { "   SEM desenhos de spool: $($semSpool -join ', ')" }
"   campo: $($campo -join ', ')"
"   spools: $($spools -join ', ')"

"== 7/8 documentos (listas, notas gerais, escopo)"
& $Python -I (Join-Path $aqui 'listas_tubulacao.py') "$trab\listas" --pcf @pcfs --prefixo $Prefixo --rev $Rev --revdesc $RevDescricao --data $hoje --logo $logo `
  --projeto $NomeProjeto --titulo $Titulo --spec $Spec --pressao $(if ($Pressao) { $Pressao } else { 'A DEFINIR' }) --temperatura $(if ($Temperatura) { $Temperatura } else { 'A DEFINIR' }) --servico $Servico --folhas ($folhas -join ',') --campo ($campo -join ',') `
  --desenhos "PL=$numPL;CE=$numCE;IG=$numIG" @(if ($spools) { '--spools', ($spools -join ',') }) `
  @(if (Test-Path -LiteralPath (Join-Path $Projeto "Spec Sheets\$Spec.pspc")) { '--spec-arquivo', (Join-Path $Projeto "Spec Sheets\$Spec.pspc") })
# lista de corte CONSOLIDADA para a oficina (pedido do usuário 06/11/2026): pedaços iguais agrupados + plano das barras,
# a partir das listas de corte dos isométricos emitidos; entra no PDF de DOCUMENTOS logo depois da LM
[IO.File]::WriteAllLines("$trab\cortes_iso.txt", $celIso, (New-Object Text.UTF8Encoding($false)))
& $Python -I (Join-Path $aqui 'lista_corte_consolidada.py') "$trab\cortes_iso.txt" "$trab\listas" --prefixo $Prefixo --rev $Rev --data $hoje `
  --logo $logo --projeto $NomeProjeto --titulo $Titulo
if (-not (Test-Path "$trab\listas\$Prefixo-LC-001_REV$Rev.pdf")) { throw 'lista de corte consolidada não gerada' }

# ESCOPO no padrão BIM Engineering Suite (Projetos\Automação\ESCOPO, gerador gerar_escopo.ps1) - regra do usuário 06/11/2026: o escopo
# da emissão TEM que seguir esse padrão. "escopoPadrao" do PAG_Projeto.json = JSON do gerador (na pasta do projeto Plant),
# com marcadores {{chave}} trocados pelos números desta emissão (escopo_valores.json do listas_tubulacao.py). O PDF gerado
# vira o <prefixo>-ES-001 (e o ESCOPO DO SERVIÇO da pasta principal); Word + PDF também em Automação\ESCOPO\EMITIDOS.
$escopoPadrao = $cfg.escopoPadrao
if ($escopoPadrao) {
  if (-not [IO.Path]::IsPathRooted($escopoPadrao)) { $escopoPadrao = Join-Path $Projeto $escopoPadrao }
  $gerEscopo = [IO.Path]::GetFullPath((Join-Path $aqui '..\..\..\Automação\ESCOPO\gerador\gerar_escopo.ps1'))
  if (-not (Test-Path -LiteralPath $escopoPadrao)) { throw "escopoPadrao não encontrado: $escopoPadrao" }
  if (-not (Test-Path -LiteralPath $gerEscopo)) { throw "gerador de escopo não encontrado: $gerEscopo" }
  $vals = [IO.File]::ReadAllText("$trab\listas\escopo_valores.json", [Text.Encoding]::UTF8) | ConvertFrom-Json
  $txt = [IO.File]::ReadAllText($escopoPadrao, [Text.Encoding]::UTF8)
  foreach ($p in $vals.PSObject.Properties) {
    $v = ("$($p.Value)" | ConvertTo-Json); $v = $v.Substring(1, $v.Length - 2)   # escapa aspas (3") para dentro do JSON
    $txt = $txt.Replace("{{$($p.Name)}}", $v)
  }
  $falta = [regex]::Matches($txt, '\{\{[^}]+\}\}') | ForEach-Object Value | Sort-Object -Unique
  if ($falta) { throw "marcadores sem valor no escopo: $($falta -join ', ')" }
  $dirEsc = Join-Path $trab 'escopo'; New-Item -ItemType Directory -Force $dirEsc | Out-Null
  $jsonEsc = Join-Path $dirEsc 'escopo_dados.json'
  [IO.File]::WriteAllText($jsonEsc, $txt, (New-Object System.Text.UTF8Encoding($false)))
  $null = $txt | ConvertFrom-Json   # JSON válido depois da troca
  # código/revisão do escopo vêm da planilha CONTROLE DE ESCOPOS.xlsx (Automação\ESCOPO); a revisão sobe se o conteúdo mudou
  & $gerEscopo -Dados $jsonEsc -Saida $dirEsc -Origem $escopoPadrao -Motivo "Emissão REV $Rev do projeto $NumeroProjeto ($RevDescricao)" 2>&1 | ForEach-Object { "   $_" }
  $pdfEsc = Get-ChildItem $dirEsc -Filter *.pdf | Sort-Object LastWriteTime -Descending | Select-Object -First 1
  if (-not $pdfEsc) { throw 'o gerador de escopo não gerou o PDF' }
  Copy-Item $pdfEsc.FullName "$trab\listas\$Prefixo-ES-001_REV$Rev.pdf" -Force
  $emitidos = [IO.Path]::GetFullPath((Join-Path $aqui '..\..\..\Automação\ESCOPO\EMITIDOS'))
  Get-ChildItem $dirEsc -Include *.pdf, *.docx -Recurse | ForEach-Object { Copy-Item $_.FullName (Join-Path $emitidos $_.Name) -Force }
  "   escopo no padrão BIM Engineering Suite: $($pdfEsc.Name) -> $Prefixo-ES-001_REV$Rev.pdf (Word em Automação\ESCOPO\EMITIDOS)"
} else {
  "   AVISO: PAG_Projeto.json sem ""escopoPadrao"" - escopo $Prefixo-ES-001 no formato antigo (fora do padrão BIM Engineering Suite de Automação\ESCOPO)"
}

"== 8/8 montagem da emissão"
if (Test-Path $E) {
  $bk = Join-Path $Projeto ("_backup\entrega_REV_{0}_{1}" -f $Rev, (Get-Date -Format 'yyyyMMdd_HHmmss'))
  Move-Item $E $bk
  "   emissão anterior da mesma revisão guardada em $bk"
}
$P1 = Join-Path $E '01_DESENHOS_PDF'; $P2 = Join-Path $E '02_DOCUMENTOS_PDF'; $P3 = Join-Path $E '03_DWG'; $P4 = Join-Path $E '04_CSV'
New-Item -ItemType Directory -Force $P1, $P2, $P3, "$P3\ISOMETRICOS", $P4 | Out-Null
$sufixo = "_REV$Rev"
$raizDes = "$NomeRaiz - DESENHOS - REV$Rev.pdf"
$raizDoc = "$NomeRaiz - DOCUMENTOS - REV$Rev.pdf"
$raizLD = "$NomeRaiz - LISTA DE DOCUMENTOS - REV$Rev.pdf"
$raizES = "$NomeRaiz - ESCOPO DO SERVIÇO - REV$Rev.pdf"
$manifesto = [Collections.Generic.List[string]]::new()
function Doc($num, $desc, $pdfOrigem, $grupo, $nomeArq = '') {
  $pasta = if ($grupo -eq 'DOC') { $P2 } else { $P1 }
  if (-not $nomeArq) { $nomeArq = $num }
  $dest = Join-Path $pasta "$nomeArq$sufixo.pdf"
  Copy-Item $pdfOrigem $dest -Force
  $manifesto.Add("$num`t$desc`t$dest`t$grupo")
}
# documentos: listas (A4 deitado) primeiro, notas gerais e escopo (A4 em pé) no fim - pedido do usuário 05/11/2026
# (o PDF único dos documentos também põe as folhas em pé no fim: lista_documentos.py)
Doc "$Prefixo-LL-001" 'LISTA DE LINHAS' "$trab\listas\$Prefixo-LL-001$sufixo.pdf" 'DOC'
Doc "$Prefixo-LM-001" 'LISTA DE MATERIAIS (MTO)' "$trab\listas\$Prefixo-LM-001$sufixo.pdf" 'DOC'
Doc "$Prefixo-LC-001" 'LISTA DE CORTE CONSOLIDADA - OFICINA (PLANO DAS BARRAS)' "$trab\listas\$Prefixo-LC-001$sufixo.pdf" 'DOC'
Doc "$Prefixo-LS-001" 'LISTA DE SOLDAS E JUNTAS - EXAMES (END)' "$trab\listas\$Prefixo-LS-001$sufixo.pdf" 'DOC'
Doc "$Prefixo-NG-001" 'NOTAS GERAIS - FABRICAÇÃO, MONTAGEM, INSPEÇÃO E TESTE' "$trab\listas\$Prefixo-NG-001$sufixo.pdf" 'DOC'
Doc "$Prefixo-ES-001" 'ESCOPO DE FORNECIMENTO E SERVIÇOS' "$trab\listas\$Prefixo-ES-001$sufixo.pdf" 'DOC'
# desenhos
Doc $numPL "PLANTA GERAL DE TUBULAÇÃO - ESC. 1:$EscalaPlanta" "$trab\pl\$numPL.pdf" 'DES'
Doc $numCE 'CORTES E ELEVAÇÕES DE TUBULAÇÃO - ESC. INDICADA' "$trab\ce\$numCE.pdf" 'DES'
Doc $numIG 'ISOMÉTRICO GERAL DO SISTEMA (ESQUEMÁTICO)' "$trab\ig\$numIG.pdf" 'DES'
foreach ($pdf in Get-ChildItem "$trab\iso\PDF" -Filter "$PrefixoLinha-*.pdf" | Sort-Object Name) {
  $n = $pdf.BaseName
  $tipo = if ($linhasA1 -contains $n) { 'ISOMÉTRICO DE LINHA COMPLEXA (A1)' } else { 'ISOMÉTRICO DE TUBULAÇÃO' }
  Doc $n "$tipo - LINHA $n" $pdf.FullName 'DES'
}
if ($temSpool) {
  New-Item -ItemType Directory -Force "$P3\SPOOLS" | Out-Null
  foreach ($pdf in Get-ChildItem "$trab\sp\PDF" -Filter "$PrefixoLinha-*.pdf" | Sort-Object Name) {
    $n = $pdf.BaseName
    $q = [int](& $nPag $pdf.FullName)
    $faixa = if ($q -gt 1) { "$n-SP01 A SP{0:00}" -f $q } else { "$n-SP01" }
    Doc $faixa "DESENHOS DE SPOOL - LINHA $n ($q SPOOL$(if ($q -gt 1) { 'S' }))" $pdf.FullName 'DES' "$n-SPOOLS"
  }
  Copy-Item "$trab\sp\DWG\*.dwg", $logo "$P3\SPOOLS" -Force
}
# DWG com o nome do documento (o carimbo diz "ARQUIVO: <nome>.dwg"); a revisão é a da pasta REV_<rev>
Copy-Item "$trab\iso\DWG\*.dwg", $logo "$P3\ISOMETRICOS" -Force
Copy-Item "$trab\pl\$numPL.dwg", "$trab\ce\$numCE*.dwg", "$trab\ig\$numIG.dwg", $logo $P3 -Force
Copy-Item "$trab\listas\*.csv" $P4 -Force
$man = Join-Path $trab 'manifesto.tsv'
[IO.File]::WriteAllLines($man, $manifesto, (New-Object Text.UTF8Encoding($false)))
$obs = @(
  $(if ($Rev -eq '0') { "REV. 0 = $RevDescricao." + $(if ($RevAnteriores) { ' REVISÕES ANTERIORES: ' + ((($RevAnteriores -split ';' | Where-Object { $_ }) | ForEach-Object { $c = $_ -split '\|'; "REV. $($c[0]) = $($c[1]) ($($c[2]))" }) -join '; ') + '.' }) } else { "REV. $Rev = $RevDescricao. REV. 0 = EMITIDO PARA CONSTRUÇÃO, APÓS APROVAÇÃO E DEFINIÇÃO DAS PENDÊNCIAS ABAIXO." }),
  # pendências do projeto: "pendencias" do PAG_Projeto.json (uma linha por item; a 1ª ganha o rótulo PENDÊNCIAS:)
  $(@($cfg.pendencias | Where-Object { $_ }) | ForEach-Object -Begin { $i = 0 } -Process { if ($i++ -eq 0) { "PENDÊNCIAS: $_" } else { "    $_" } }),
  "PASTA PRINCIPAL: $raizDes (TODOS OS DESENHOS);",
  "    $raizDoc (DOCUMENTOS, SEM O ESCOPO E SEM AS NOTAS GERAIS); $raizLD;",
  "    $raizES (ESCOPO $Prefixo-ES-001, ENVIADO SEPARADO).",
  'UM PDF POR DOCUMENTO E POR DESENHO NAS PASTAS 01_DESENHOS_PDF E 02_DOCUMENTOS_PDF.',
  'PASTAS: 01_DESENHOS_PDF (UM PDF POR DESENHO), 02_DOCUMENTOS_PDF, 03_DWG (NATIVOS; MANTER PAGOLD_LOGO.PNG NA MESMA PASTA), 04_CSV (LISTAS EDITÁVEIS).',
  $(if ($temSpool) { 'ISOMÉTRICOS: NÚMERO = NÚMERO DA LINHA (FOLHAS -1, -2...). SPOOLS: <LINHA>-SP01, -SP02... (UM DESENHO A3 POR SPOOL).' } else { 'ISOMÉTRICOS: NÚMERO = NÚMERO DA LINHA (FOLHAS -1, -2...). DESENHO DE SPOOL SÓ P/ CONJUNTO SOLDADO FORA DE PADRÃO (NESTE SISTEMA NÃO HÁ).' })
)
if ($semSpool) { $obs += "DESENHOS DE SPOOL AINDA NÃO EMITIDOS: $($semSpool -join ', ') (FABRICAR PELO ISOMÉTRICO ATÉ A EMISSÃO DOS SPOOLS)." }
$args2 = @((Join-Path $aqui 'lista_documentos.py'), $man, '--numero', "$Prefixo-LD-001", '--saida', $E, '--jogo', (Join-Path $E $raizDes), '--jogo-documentos', (Join-Path $E $raizDoc), '--fora-do-jogo', "$Prefixo-ES-001", '--fora-do-jogo', "$Prefixo-NG-001",
  '--logo', $logo, '--projeto', $NomeProjeto, '--titulo', $Titulo, '--data', $hoje, '--rev', $Rev, '--finalidade', $Finalidade)
# achata (as pendências do PAG_Projeto.json vêm como lista dentro da lista) e pula linha vazia: cada observação = 1 argumento
foreach ($o in @($obs | ForEach-Object { $_ })) { if ("$o".Trim()) { $args2 += @('--obs', "$o") } }
& $Python -I @args2
Copy-Item (Join-Path $E "$Prefixo-LD-001$sufixo.pdf") $P2 -Force
# pasta principal: só os 4 PDFs, com nome simples - DESENHOS, DOCUMENTOS, LISTA DE DOCUMENTOS e ESCOPO (enviado
# separado) - pedidos do usuário 05/11/2026; nas subpastas os nomes padrão
Move-Item (Join-Path $E "$Prefixo-LD-001$sufixo.pdf") (Join-Path $E $raizLD) -Force
Copy-Item (Join-Path $P2 "$Prefixo-ES-001$sufixo.pdf") (Join-Path $E $raizES) -Force
Get-ChildItem $E -File | ForEach-Object { "   pasta principal: $($_.Name)" }
"emissão: $E"
# a revisão emitida entra no histórico do PAG_Projeto.json (quadro de revisões das próximas emissões)
& $Python -I (Join-Path $aqui 'pag_projeto.py') revisao $Config $Rev $RevDescricao $hoje
if ($PastaProjeto -and -not $NaoPublicar) {
  "== pasta do projeto (OneDrive)"
  & (Join-Path $aqui 'publicar_projeto.ps1') -Emissao $E -PastaProjeto $PastaProjeto -Rev $Rev -PlantProjeto $Projeto `
    -Numero $NumeroProjeto -Sistema $Sistema -Revit $Revit -Python $Python
}
Remove-Item $trab -Recurse -Force -ErrorAction SilentlyContinue
