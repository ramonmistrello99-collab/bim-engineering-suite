<#
  Isométrico geral do sistema (todas as linhas, esquemático) em A1 com o carimbo BIM Engineering Suite:
    - geometria e anotações geradas dos PCFs (iso_geral.py);
    - desenho novo a partir do acadiso.dwt (o modelo não é alterado: SAVEAS para a entrega), carimbo A1 do estilo
      Final_A1 (Iso_entrega.dwt), campos, revisão, logo, nome do arquivo;
    - PDF A1 monocromático (janela 0,0 – 841,594 do espaço do modelo).
  Roda no AutoCAD Core Console (sem tela).

  Uso: gerar_iso_geral.ps1 -Pcf <pcf>... -Entrega <pasta dwg> -SaidaPdf <pasta pdf> -Numero PRJ0001-700-TUB-IG-001
         -Projeto ... -Titulo ... -Area 700 -NumeroProjeto PRJ0001 -Linhas "700-AUG-001 A 008" -Servico "ÁGUA DE SERVIÇO"
         [-Rev A] [-RevDescricao "EMITIDO PARA APROVAÇÃO"] [-Carimbo <Iso_entrega.dwt A1>] [-Png <pasta>]
#>
param(
  [Parameter(Mandatory)][string[]]$Pcf,
  [Parameter(Mandatory)][string]$Entrega,
  [Parameter(Mandatory)][string]$SaidaPdf,
  [Parameter(Mandatory)][string]$Numero,
  [Parameter(Mandatory)][string]$Carimbo,
  [string]$Projeto = '', [string]$Titulo = '', [string]$Area = '', [string]$NumeroProjeto = '',
  [string]$Linhas = '', [string]$Servico = '', [string]$Spec = 'PAG-AU150',
  [string]$Rev = '0', [string]$RevDescricao = 'EMISSÃO INICIAL', [string]$RevAnteriores = '', [string]$Unidade = 'UTILIDADES',
  [string]$Pressao = 'A DEFINIR', [string]$Temperatura = 'A DEFINIR', [string]$Fluxograma = '—',
  [string]$EspIsolamento = 'SEM ISOLAMENTO', [string]$EspessuraIsolamento = '—',
  [string]$Logo = '', [string]$Png = '',
  # gerador do desenho (padrão: isométrico geral). O gerador grava <saida> (uma folha) ou <saida>.F1.lsp, .F2.lsp...
  [string]$Gerador = 'iso_geral.py', [string[]]$ArgsGerador = @(),
  [string]$Tipo = 'ISOMÉTRICO', [string]$Escala = '',
  [double]$AlturaLogo = 13.4, [double]$Folga = 0.8,
  [string]$Modelo = "$env:LOCALAPPDATA\Autodesk\AutoCAD 2027\R26.0\enu\Template\acadiso.dwt",
  [string]$Acc = 'C:\Program Files\Autodesk\AutoCAD 2027\accoreconsole.exe',
  [string]$Python = 'python'
)
$ErrorActionPreference = 'Stop'
$aqui = Split-Path -Parent $MyInvocation.MyCommand.Path
$inv = [Globalization.CultureInfo]::InvariantCulture
if (-not $Logo) { $Logo = Join-Path (Split-Path -Parent (Split-Path -Parent $Carimbo)) 'PAGOLD_LOGO.png' }
New-Item -ItemType Directory -Force $Entrega, $SaidaPdf | Out-Null
$tmp = Join-Path $env:TEMP ("pag_iso_geral_" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $tmp | Out-Null
$k = [math]::Sqrt(2)

# 1) carimbo A1
$tb = Join-Path $tmp 'TB_A1.dwg'
[IO.File]::WriteAllText((Join-Path $tmp 'tb.scr'), "(setvar `"FILEDIA`" 0)`r`n(command `"_.-WBLOCK`" `"$($tb -replace '\\','/')`" `"Title Block`")`r`n_.QUIT _Y`r`n", [Text.Encoding]::GetEncoding(1252))
$p = Start-Process $Acc -ArgumentList "/i `"$Carimbo`" /s `"$(Join-Path $tmp 'tb.scr')`" /l en-US" -NoNewWindow -PassThru -RedirectStandardOutput (Join-Path $tmp 'tb.log')
if (-not $p.WaitForExit(120000)) { Stop-Process -Id $p.Id -Force }
if (-not (Test-Path $tb)) { throw "não exportei o carimbo de $Carimbo" }

# 2) desenho (LISP gerado dos PCFs): uma folha (<saida>) ou várias (<saida>.F<n>.lsp)
$anot = Join-Path $tmp 'desenho.lsp'
$env:PYTHONIOENCODING = 'utf-8'
& $Python -I (Join-Path $aqui $Gerador) $anot --pcf @Pcf --spec $Spec @ArgsGerador
if ($LASTEXITCODE) { throw "$Gerador falhou" }
# @(...) em volta: com uma folha só o if devolveria a string (e $lsps[0] seria o 1º caractere)
$lsps = @(if (Test-Path $anot) { $anot } else { Get-ChildItem $tmp -Filter 'desenho.lsp.F*.lsp' | Sort-Object { [int]($_.Name -replace '^desenho\.lsp\.F(\d+)\.lsp$', '$1') } | ForEach-Object { $_.FullName } })
if (-not $lsps) { throw "$Gerador não gravou o desenho" }
# dados extras do gerador (cortes_elevacoes.py: posição dos cortes para a planta)
if (Test-Path "$anot.cortes.json") { Copy-Item "$anot.cortes.json" (Join-Path $SaidaPdf "$Numero.cortes.json") -Force }
$total = $lsps.Count

# 3) DWG de cada folha (o carimbo A1 do estilo de iso; ESCALA e TIPO do documento)
$lspComum = [IO.File]::ReadAllText((Join-Path $aqui 'pag_carimbo.lsp'), [Text.Encoding]::UTF8)
$hoje = Get-Date -Format 'dd/MM/yyyy'
$pdfs = @()
for ($f = 1; $f -le $total; $f++) {
  $nome = if ($total -eq 1) { $Numero } else { "$Numero-F$f" }
  $copia = Join-Path $Entrega "$nome.dwg"
  foreach ($x in $copia, [IO.Path]::ChangeExtension($copia, '.bak')) { if (Test-Path $x) { Remove-Item $x -Force } }
  $passos = @(
    ('(setq pag-k {0})' -f $k.ToString('0.########', $inv))
    '(setvar "ATTREQ" 0)'
    '(setvar "OSMODE" 0)'
    '(setvar "CTAB" "Model")'
    '(setq pagst (entget (tblobjname "STYLE" "Standard")))'
    '(entmod (subst (cons 4 "") (assoc 4 pagst) (subst (cons 3 "arial.ttf") (assoc 3 pagst) pagst)))'
    ('(command "_.-INSERT" "Title Block={0}" "0,0" "1" "1" "0")' -f ($tb -replace '\\', '/'))
    ('(pag-attr "Project_Name" "{0}")' -f $Projeto)
    ('(pag-attr "Project_Description" "{0}")' -f $Titulo)
    ('(pag-attr "Project_Number" "{0}")' -f $NumeroProjeto)
    ('(pag-attr "DWGNAME" "{0}")' -f $Numero)
    ('(pag-attr "LineNumber" "{0}")' -f $Linhas)
    ('(pag-attr "Service" "{0}")' -f $Servico)
    ('(pag-attr "NominalSpec" "{0}")' -f $Spec)
    ('(pag-attr "Date" "{0}")' -f $hoje)
    ('(pag-attr "REV" "{0}")' -f $Rev)
    ('(pag-attr "SH" "{0}")' -f $f)
    ('(pag-attr "TL" "{0}")' -f $total)
    ('(pag-celula "ÁREA:" "{0}")' -f $Area)
    ('(pag-campo "InsulationSpec" "{0}")' -f $EspIsolamento)
    ('(pag-campo "InsulationThickness" "{0}")' -f $EspessuraIsolamento)
    ('(pag-tabela-meio "PRESSÃO MÁX." "{0}")' -f $Pressao)
    ('(pag-tabela-meio "TEMPERATURA MÁX." "{0}")' -f $Temperatura)
    ('(pag-tabela-meio "FLUXOGRAMA (P&ID)" "{0}")' -f $Fluxograma)
    '(setq pag-fator-h 0.8)'
    ('(pag-campo "Unit" "{0}")' -f $Unidade)
    ('(pag-como "UNIDADE:" "Unit" "TIPO:" "{0}")' -f $Tipo)
    '(setq pag-fator-h nil)'
    '(foreach pagi (pag-tb-ins) (setq paga (entnext pagi)) (while (and paga (= (cdr (assoc 0 (setq pagd (entget paga)))) "ATTRIB")) (if (= (strcase (cdr (assoc 2 pagd))) "UNIT") (progn (entmod (subst (cons 40 (* 0.8 (cdr (assoc 40 pagd)))) (assoc 40 pagd) pagd)) (entupd paga))) (setq paga (entnext paga))))'
    $(if ($RevAnteriores) { '(pag-revisoes (list ' + (((@($RevAnteriores -split ';' | Where-Object { $_ }) + "$Rev|$RevDescricao|$(Get-Date -Format 'dd/MM/yyyy')") | ForEach-Object { $c = $_ -split '\|'; '(list "{0}" "{1}" "{2}")' -f $c[0], $c[1], $c[2] }) -join ' ') + '))' } else { '(pag-revisao "{0}" "{1}")' -f $Rev, $RevDescricao })
    ('(pag-arquivo "ARQUIVO: {0}.dwg")' -f $nome)
    '(pag-encurta-coluna)'
    ('(pag-logo "{0}" {1} {2})' -f ($Logo -replace '\\', '/'), [string]::Format($inv, '{0:0.###}', $AlturaLogo * $k), [string]::Format($inv, '{0:0.###}', $Folga * $k))
    '(setvar "FRAME" 0)'
    '(setvar "IMAGEFRAME" 0)'
  )
  if ($Escala) {
    # ESCALA do carimbo: texto "S/ ESCALA" do bloco do carimbo
    $passos += ('(progn (setq pagee (entnext (tblobjname "BLOCK" "Title Block"))) (while (and pagee (/= (cdr (assoc 0 (setq pagdd (entget pagee)))) "ENDBLK")) (if (and (= (cdr (assoc 0 pagdd)) "TEXT") (= (cdr (assoc 1 pagdd)) "S/ ESCALA")) (entmod (subst (cons 1 "{0}") (assoc 1 pagdd) pagdd))) (setq pagee (entnext pagee))) (command "_.REGENALL") (princ))' -f $Escala)
  }
  $scr = Join-Path $tmp "f$f.scr"
  [IO.File]::WriteAllText($scr, $lspComum + "`r`n" + ($passos -join "`r`n") + "`r`n" + [IO.File]::ReadAllText($lsps[$f - 1], [Text.Encoding]::UTF8) +
    "(command `"_.ZOOM`" `"_W`" `"0,0`" `"841,594`")`r`n" + ('(command "_.SAVEAS" "2018" "{0}")' -f ($copia -replace '\\', '/')) + "`r`n_.QUIT _Y`r`n", [Text.Encoding]::GetEncoding(1252))
  $log = Join-Path $tmp "f$f.log"
  $p = Start-Process $Acc -ArgumentList "/i `"$Modelo`" /s `"$scr`" /l en-US" -NoNewWindow -PassThru -RedirectStandardOutput $log
  if (-not $p.WaitForExit(300000)) { Stop-Process -Id $p.Id -Force; throw "Core Console travou ($log)" }
  $t = (Get-Content $log -Raw) -replace "`0", ''
  if ($f -eq 1) { ([regex]::Matches($t, '(?m)^PAG[A-Z_]+ [^\r\n]*') | ForEach-Object { $_.Value }) -join "`n" }
  if (-not (Test-Path $copia)) { throw "cópia não gravada (log $log)" }

  # 4) PDF da folha (2ª passada: FRAME 0 vale ao reabrir)
  $pdfF = Join-Path $tmp "$nome.pdf"
  $plot = '(command "_.-PLOT" "_Y" "Model" "DWG To PDF.pc3" "ISO full bleed A1 (841.00 x 594.00 MM)" "_M" "_L" "_N" "_W" "0,0" "841,594" "1:1" "0,0" "_Y" "monochrome.ctb" "_Y" "_A" "{0}" "_N" "_Y")' -f ($pdfF -replace '\\', '/')
  $scr2 = Join-Path $tmp "plot$f.scr"
  [IO.File]::WriteAllText($scr2, "(setvar `"FRAME`" 0)`r`n(setvar `"IMAGEFRAME`" 0)`r`n(command `"_.REGENALL`")`r`n$plot`r`n_.QUIT _Y`r`n", [Text.Encoding]::GetEncoding(1252))
  $p = Start-Process $Acc -ArgumentList "/i `"$copia`" /s `"$scr2`" /l en-US" -NoNewWindow -PassThru -RedirectStandardOutput (Join-Path $tmp "plot$f.log")
  if (-not $p.WaitForExit(300000)) { Stop-Process -Id $p.Id -Force; throw 'plotagem travou' }
  if (-not (Test-Path $pdfF)) { "PDF NÃO gerado (log $(Join-Path $tmp "plot$f.log"))"; return }
  $pdfs += $pdfF
}
$pdf = Join-Path $SaidaPdf "$Numero.pdf"
if (Test-Path $pdf) { Remove-Item $pdf -Force }
& $Python -I -c "import sys, pypdfium2 as p; d = p.PdfDocument.new(); [d.import_pages(p.PdfDocument(f)) for f in sys.argv[2:]]; d.save(sys.argv[1])" $pdf @pdfs
if (Test-Path $pdf) { "PDF: $pdf ($total folha(s))" } else { "PDF NÃO gerado"; return }
if ($Png) {
  New-Item -ItemType Directory -Force $Png | Out-Null
  & $Python -I -c "import sys, pypdfium2 as p; d = p.PdfDocument(sys.argv[1]); [d[i].render(scale=5).to_pil().save(sys.argv[2] + ('' if len(d) == 1 else '-F%d' % (i + 1)) + '.png') for i in range(len(d))]" $pdf (Join-Path $Png $Numero)
}
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
