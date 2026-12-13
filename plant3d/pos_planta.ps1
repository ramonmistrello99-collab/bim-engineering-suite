<#
  Planta de tubulação (ortho do Plant 3D) para entrega BIM Engineering Suite. O DWG da ortho do Plant NÃO é alterado:
  trabalha numa cópia (SAVEAS) e gera o PDF.
    - carimbo do Plant trocado pelo carimbo BIM Engineering Suite A1 (bloco "Title Block" do Iso_entrega.dwt do estilo Final_A1),
      com PROJETO, TÍTULO, Nº DO DESENHO, SERVIÇO, ESPEC., Nº DA LINHA, ÁREA, ESCALA, DATA, FOLHA, REV e logo;
    - anotações geradas dos PCFs das linhas (planta_anotacoes.py): nome da linha e elevação nos trechos, pontos de
      uso, início das derivações, norte, título da vista, escala gráfica, lista de linhas e notas;
    - camada interna do Plant ("For Plant internal use", a caixa da vista no layout) congelada na cópia;
    - PDF A1 monocromático (janela 0,0 – 841,594 do layout: a caixa interna estragaria a plotagem por extensão).

  Uso:
    pos_planta.ps1 -Ortho "<proj>\Orthos\DWGs\700-AUG-PT-01.dwg" -Pcf <pcf>... -Entrega <pasta dwg> -SaidaPdf <pasta pdf>
      -Vista "45784.9,948.765" -Giro 90 -Escala 200 -Vp "420,345" -Projeto ... -Titulo ... -Area 700 -NumeroProjeto PRJ0001
      [-Linhas "700-AUG-001 A 008"] [-Servico "ÁGUA DE SERVIÇO"] [-Spec PAG-AU150] [-Carimbo <Iso_entrega.dwt A1>]
#>
param(
  [Parameter(Mandatory)][string]$Ortho,
  [Parameter(Mandatory)][string[]]$Pcf,
  [Parameter(Mandatory)][string]$Entrega,
  [Parameter(Mandatory)][string]$SaidaPdf,
  [Parameter(Mandatory)][string]$Vista,
  [double]$Giro = 0,
  [double]$Escala = 200,
  [string]$Vp = '420,345',
  [string]$Layout = 'Title Block',
  [string]$Projeto = '',
  [string]$Titulo = '',
  [string]$Area = '',
  [string]$NumeroProjeto = '',
  [string]$Linhas = '',
  [string]$Servico = '',
  [string]$Spec = 'PAG-AU150',
  # <base>.cortes.json do cortes_elevacoes.py (marcas de corte na planta); vazio = sem cortes
  [string]$Cortes = '',
  [string]$Numero = '',
  [string]$Rev = '0',
  [string]$RevDescricao = 'EMISSÃO INICIAL',
  # revisões anteriores no quadro de revisões (linhas de baixo): 'A|EMITIDO PARA APROVAÇÃO|05/11/2026;...'
  [string]$RevAnteriores = '',
  [string]$Unidade = 'UTILIDADES',
  [string]$Pressao = 'A DEFINIR',
  [string]$Temperatura = 'A DEFINIR',
  [string]$Fluxograma = '—',
  [string]$EspIsolamento = 'SEM ISOLAMENTO',
  [string]$EspessuraIsolamento = '—',
  [string]$Carimbo = '',
  [string]$Logo = '',
  [string]$Png = '',
  [double]$AlturaLogo = 13.4,
  [double]$Folga = 0.8,
  [string]$Acc = 'C:\Program Files\Autodesk\AutoCAD 2027\accoreconsole.exe',
  [string]$Python = 'python'
)
$ErrorActionPreference = 'Stop'
$aqui = Split-Path -Parent $MyInvocation.MyCommand.Path
$inv = [Globalization.CultureInfo]::InvariantCulture
$proj = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $Ortho))
if (-not $Carimbo) { $Carimbo = Join-Path $proj 'Isometric\Final_A1\Iso_entrega.dwt' }
if (-not $Logo) { $Logo = Join-Path $proj 'Isometric\PAGOLD_LOGO.png' }
$nome = if ($Numero) { $Numero } else { [IO.Path]::GetFileNameWithoutExtension($Ortho) }
New-Item -ItemType Directory -Force $Entrega, $SaidaPdf | Out-Null
$tmp = Join-Path $env:TEMP ("pag_pos_planta_" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $tmp | Out-Null
$k = [math]::Sqrt(2)   # carimbo A1 = A2 ampliado √2 (estilo_iso_a1.ps1)

# 1) bloco do carimbo A1
$tb = Join-Path $tmp 'TB_A1.dwg'
[IO.File]::WriteAllText((Join-Path $tmp 'tb.scr'), "(setvar `"FILEDIA`" 0)`r`n(command `"_.-WBLOCK`" `"$($tb -replace '\\','/')`" `"Title Block`")`r`n_.QUIT _Y`r`n", [Text.Encoding]::GetEncoding(1252))
$p = Start-Process $Acc -ArgumentList "/i `"$Carimbo`" /s `"$(Join-Path $tmp 'tb.scr')`" /l en-US" -NoNewWindow -PassThru -RedirectStandardOutput (Join-Path $tmp 'tb.log')
if (-not $p.WaitForExit(120000)) { Stop-Process -Id $p.Id -Force }
if (-not (Test-Path $tb)) { throw "não exportei o carimbo de $Carimbo" }

# 2) anotações (LISP gerado dos PCFs)
$anot = Join-Path $tmp 'anot.lsp'
$env:PYTHONIOENCODING = 'utf-8'
$extra = @(); if ($Cortes) { $extra = @('--cortes', $Cortes) }
& $Python -I (Join-Path $aqui 'planta_anotacoes.py') $anot --pcf @Pcf --vp $Vp --vista $Vista --giro $Giro --escala $Escala --layout $Layout --spec $Spec @extra
if ($LASTEXITCODE) { throw 'planta_anotacoes.py falhou' }

# 3) cópia com carimbo e anotações
$lspComum = [IO.File]::ReadAllText((Join-Path $aqui 'pag_carimbo.lsp'), [Text.Encoding]::UTF8)
$lspPlanta = @"
(defun pag-planta-carimbo (/ ss i e d antes)
 (setvar "ATTREQ" 0) (setvar "OSMODE" 0) (setvar "CTAB" "$Layout")
 (setq ss (ssget "X" '((410 . "$Layout") (0 . "INSERT,MTEXT"))) i 0)
 (if ss (repeat (sslength ss) (setq e (ssname ss i) i (1+ i)) (entdel e)))
 (setq antes (entlast))
 (command "_.-INSERT" "Title Block=$($tb -replace '\\','/')" "0,0" "1" "1" "0")
 (if (not (eq (entlast) antes)) (entdel (entlast)))
 (command "_.-INSERT" "Title Block" "0,0" "1" "1" "0")
 (princ "\nPAGPLANTA carimbo inserido") (princ))
(defun pag-planta-escala (txt / e d n) (setq e (entnext (tblobjname "BLOCK" "Title Block")) n 0) (while (and e (/= (cdr (assoc 0 (setq d (entget e)))) "ENDBLK")) (if (and (= (cdr (assoc 0 d)) "TEXT") (= (cdr (assoc 1 d)) "S/ ESCALA")) (progn (entmod (subst (cons 1 txt) (assoc 1 d) d)) (setq n (1+ n)))) (setq e (entnext e))) (command "_.REGENALL") (princ (strcat "\nPAGPLANTA escala " (itoa n))) (princ))
"@
$hoje = Get-Date -Format 'dd/MM/yyyy'
$copia = Join-Path $Entrega "$nome.dwg"
foreach ($x in $copia, [IO.Path]::ChangeExtension($copia, '.bak')) { if (Test-Path $x) { Remove-Item $x -Force } }
$passos = @(
  ('(setq pag-k {0})' -f $k.ToString('0.########', $inv))
  '(pag-planta-carimbo)'
  ('(pag-planta-escala "1:{0}")' -f $Escala.ToString('0', $inv))
  ('(pag-attr "Project_Name" "{0}")' -f $Projeto)
  ('(pag-attr "Project_Description" "{0}")' -f $Titulo)
  ('(pag-attr "Project_Number" "{0}")' -f $NumeroProjeto)
  ('(pag-attr "DWGNAME" "{0}")' -f $nome)
  ('(pag-attr "LineNumber" "{0}")' -f $Linhas)
  ('(pag-attr "Service" "{0}")' -f $Servico)
  ('(pag-attr "NominalSpec" "{0}")' -f $Spec)
  ('(pag-attr "Date" "{0}")' -f $hoje)
  ('(pag-attr "REV" "{0}")' -f $Rev)
  '(pag-attr "SH" "1")'
  '(pag-attr "TL" "1")'
  # o carimbo A1 não tem atributo de ÁREA: texto na célula
  ('(pag-celula "ÁREA:" "{0}")' -f $Area)
  ('(pag-campo "InsulationSpec" "{0}")' -f $EspIsolamento)
  ('(pag-campo "InsulationThickness" "{0}")' -f $EspessuraIsolamento)
  ('(pag-tabela-meio "PRESSÃO MÁX." "{0}")' -f $Pressao)
  ('(pag-tabela-meio "TEMPERATURA MÁX." "{0}")' -f $Temperatura)
  ('(pag-tabela-meio "FLUXOGRAMA (P&ID)" "{0}")' -f $Fluxograma)
  # UNIDADE e TIPO: células estreitas, valor a 80% da altura (o atributo Unit é ajustado em seguida)
  '(setq pag-fator-h 0.8)'
  ('(pag-campo "Unit" "{0}")' -f $Unidade)
  '(pag-como "UNIDADE:" "Unit" "TIPO:" "PLANTA")'
  '(setq pag-fator-h nil)'
  '(foreach pagi (pag-tb-ins) (setq paga (entnext pagi)) (while (and paga (= (cdr (assoc 0 (setq pagd (entget paga)))) "ATTRIB")) (if (= (strcase (cdr (assoc 2 pagd))) "UNIT") (progn (entmod (subst (cons 40 (* 0.8 (cdr (assoc 40 pagd)))) (assoc 40 pagd) pagd)) (entupd paga))) (setq paga (entnext paga))))'
  $(if ($RevAnteriores) { '(pag-revisoes (list ' + (((@($RevAnteriores -split ';' | Where-Object { $_ }) + "$Rev|$RevDescricao|$(Get-Date -Format 'dd/MM/yyyy')") | ForEach-Object { $c = $_ -split '\|'; '(list "{0}" "{1}" "{2}")' -f $c[0], $c[1], $c[2] }) -join ' ') + '))' } else { '(pag-revisao "{0}" "{1}")' -f $Rev, $RevDescricao })
  ('(pag-arquivo "ARQUIVO: {0}.dwg")' -f $nome)
  # a coluna das tabelas do carimbo de iso atravessaria a planta: só até o topo da faixa do carimbo
  '(pag-encurta-coluna)'
  # valores do carimbo em Arial (no DWG da ortho o estilo Standard é txt.shx, sem acento)
  '(setq pagst (entget (tblobjname "STYLE" "Standard")))'
  '(entmod (subst (cons 4 "") (assoc 4 pagst) (subst (cons 3 "arial.ttf") (assoc 3 pagst) pagst)))'
  # moldura da viewport numa camada que não plota (o conteúdo da vista plota normalmente)
  '(command "_.-LAYER" "_M" "PAG-VIEWPORT" "_P" "_N" "PAG-VIEWPORT" "")'
  ('(setvar "CTAB" "{0}")' -f $Layout)
  '(command "_.CHPROP" (ssget "X" (list (cons 0 "VIEWPORT") (cons 410 (getvar "CTAB")) (cons -4 "/=") (cons 69 1))) "" "_LA" "PAG-VIEWPORT" "")'
  '(command "_.-LAYER" "_S" "0" "")'
  ('(pag-logo "{0}" {1} {2})' -f ($Logo -replace '\\', '/'), [string]::Format($inv, '{0:0.###}', $AlturaLogo * $k), [string]::Format($inv, '{0:0.###}', $Folga * $k))
  '(command "_.-LAYER" "_F" "For Plant internal use" "")'
  '(setvar "FRAME" 0)'
  '(setvar "IMAGEFRAME" 0)'
)
$scr = Join-Path $tmp 'planta.scr'
[IO.File]::WriteAllText($scr, $lspComum + "`r`n" + ($lspPlanta -split "`r?`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ } | Out-String) +
  ($passos -join "`r`n") + "`r`n" + [IO.File]::ReadAllText($anot, [Text.Encoding]::UTF8) +
  "(princ `"\nPAGPLANTA anotações`")`r`n" + ('(command "_.SAVEAS" "2018" "{0}")' -f ($copia -replace '\\', '/')) + "`r`n_.QUIT _Y`r`n", [Text.Encoding]::GetEncoding(1252))
$log = Join-Path $tmp 'planta.log'
$p = Start-Process $Acc -ArgumentList "/i `"$Ortho`" /s `"$scr`" /l en-US" -NoNewWindow -PassThru -RedirectStandardOutput $log
if (-not $p.WaitForExit(300000)) { Stop-Process -Id $p.Id -Force; throw "Core Console travou ($log)" }
$t = (Get-Content $log -Raw) -replace "`0", ''
([regex]::Matches($t, '(?m)^PAG[A-Z_]+ [^\r\n]*') | ForEach-Object { $_.Value }) -join "`n"
if (-not (Test-Path $copia)) { throw "cópia não gravada (log $log)" }

# 4) PDF (2ª passada na cópia: FRAME 0 vale ao reabrir), janela do papel A1
$pdf = Join-Path $SaidaPdf "$nome.pdf"
if (Test-Path $pdf) { Remove-Item $pdf -Force }
$scr2 = Join-Path $tmp 'plot.scr'
$plot = '(command "_.-PLOT" "_Y" "{0}" "DWG To PDF.pc3" "ISO full bleed A1 (841.00 x 594.00 MM)" "_M" "_L" "_N" "_W" "0,0" "841,594" "1:1" "0,0" "_Y" "monochrome.ctb" "_Y" "_N" "_N" "_N" "{1}" "_N" "_Y")' -f $Layout, ($pdf -replace '\\', '/')
[IO.File]::WriteAllText($scr2, "(setvar `"FRAME`" 0)`r`n(setvar `"IMAGEFRAME`" 0)`r`n(command `"_.REGENALL`")`r`n$plot`r`n_.QUIT _Y`r`n", [Text.Encoding]::GetEncoding(1252))
$p = Start-Process $Acc -ArgumentList "/i `"$copia`" /s `"$scr2`" /l en-US" -NoNewWindow -PassThru -RedirectStandardOutput (Join-Path $tmp 'plot.log')
if (-not $p.WaitForExit(300000)) { Stop-Process -Id $p.Id -Force; throw 'plotagem travou' }
if (Test-Path $pdf) { "PDF: $pdf" } else { "PDF NÃO gerado (log $(Join-Path $tmp 'plot.log'))" }
if ($Png -and (Test-Path $pdf)) {
  New-Item -ItemType Directory -Force $Png | Out-Null
  & $Python -I -c "import sys, pypdfium2 as p; d = p.PdfDocument(sys.argv[1]); d[0].render(scale=5).to_pil().save(sys.argv[2])" $pdf (Join-Path $Png "$nome.png")
}
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
