<#
  Cria o estilo de isométrico A1 (isométrico de linha complexa) a partir de um estilo A2 do projeto
  (padrão: Final_A2 → Final_A1):
    - Iso.dwt e Iso_entrega.dwt ampliados √2 (A2 594x420 → A1 840x594): definição do bloco "Title Block"
      (linhas, polilinhas, textos, atributos, MTEXT), tabelas-modelo, seta de norte, viewport e papel do layout;
    - IsoConfig.xml: áreas de desenho e de tabela ampliadas √2; peças por folha -MaxPecas (padrão 150, o A2 usa 75),
      ou -FolhaUnica (ForceOntoOneSheet, sem lista de corte/soldas; não serve para linha muito grande, ver abaixo);
    - as anotações do isométrico (textos, cotas, símbolos) ficam do mesmo tamanho: o A1 dá o dobro de área.
  Não mexe no estilo de origem. Roda no AutoCAD Core Console (sem tela, sem COM). Refaz a pasta de destino se -Refazer.

  Uso:  estilo_iso_a1.ps1 -PastaIso "<projeto>\Isometric" [-Origem Final_A2] [-Destino Final_A1] [-Refazer]
#>
param(
  [Parameter(Mandatory)][string]$PastaIso,
  [string]$Origem = 'Final_A2',
  [string]$Destino = 'Final_A1',
  [switch]$Refazer,
  [switch]$FolhaUnica,
  [int]$MaxPecas = 150,
  [string]$Acc = 'C:\Program Files\Autodesk\AutoCAD 2027\accoreconsole.exe'
)
$ErrorActionPreference = 'Stop'
$k = [math]::Sqrt(2)
$inv = [Globalization.CultureInfo]::InvariantCulture
$ks = $k.ToString('0.########', $inv)
$o = Join-Path $PastaIso $Origem
$d = Join-Path $PastaIso $Destino
if (Test-Path $d) {
  if (-not $Refazer) { throw "$d já existe (use -Refazer)" }
  $bk = Join-Path (Split-Path -Parent $PastaIso) ("_backup\estilo_iso\{0}_{1}" -f $Destino, (Get-Date -Format 'yyyyMMdd_HHmmss'))
  New-Item -ItemType Directory -Force $bk | Out-Null
  Get-ChildItem $d -File | Copy-Item -Destination $bk
  Get-ChildItem $d -File | Remove-Item -Force
} else { New-Item -ItemType Directory -Force $d | Out-Null }
foreach ($f in 'IsoConfig.xml', 'Iso.atr', 'Iso.dwt', 'Iso_entrega.dwt', 'PipelinesSettings.xml', 'PipelineReferenceMap.xml') {
  if (Test-Path (Join-Path $o $f)) { Copy-Item (Join-Path $o $f) $d }
}

# ---------- IsoConfig.xml
$cfg = Join-Path $d 'IsoConfig.xml'
$bruto = [IO.File]::ReadAllBytes($cfg)
$bom = $bruto.Length -ge 3 -and $bruto[0] -eq 0xEF -and $bruto[1] -eq 0xBB -and $bruto[2] -eq 0xBF
$x = [Text.Encoding]::UTF8.GetString($bruto, $(if ($bom) { 3 } else { 0 }), $bruto.Length - $(if ($bom) { 3 } else { 0 }))
$n = 0
$x = [regex]::Replace($x, '<(DrawingArea|TableArea) AreaType="(\w+)" Origin="([-\d.]+) ([-\d.]+)" Width="([-\d.]+)" Height="([-\d.]+)" />', {
  param($m)
  $script:n++
  $v = 3..6 | ForEach-Object { ([double]::Parse($m.Groups[$_].Value, $inv) * $k).ToString('0.###', $inv) }
  '<{0} AreaType="{1}" Origin="{2} {3}" Width="{4}" Height="{5}" />' -f $m.Groups[1].Value, $m.Groups[2].Value, $v[0], $v[1], $v[2], $v[3]
})
# com limite de tempo o IsoGen usa a melhor posição de anotações achada até ali (sem limite = -1)
$x = $x -replace '(<AnnotationOptimization [^>]*TimeLimit=")-1(")', '${1}600${2}'
if ($FolhaUnica) {
  # ensaiado 04/11/2026 com a 700-AUG-001 (136 m, 605 peças): NÃO coube no A1 ("Model doesn't fit into canvas")
  # e o Plant abortou em 30 min ("Maximum Iso Creation Time Cutoff 30"). Só para linhas menores.
  $x = $x -replace 'ForceOntoOneSheet="false"', 'ForceOntoOneSheet="true"'
  $x = $x -replace '(<TableType Name="(?:CutPieceList|WeldList)"[^>]*Enabled=")true(")', '${1}false${2}'
} else {
  # A1 = dobro da área do A2: o dobro de peças por folha (A2 usa 75), linha complexa em menos folhas
  $x = [regex]::Replace($x, '(<SplitOptimization [^>]*MaxComponents=")\d+("[^>]*MinComponents=")\d+(")', ('${1}' + $MaxPecas + '${2}' + [int]($MaxPecas / 3) + '${3}'))
}
[IO.File]::WriteAllBytes($cfg, [byte[]]($(if ($bom) { 0xEF, 0xBB, 0xBF } else { @() })) + [Text.Encoding]::UTF8.GetBytes($x))
"IsoConfig: $n áreas ampliadas; ForceOntoOneSheet=" + ([regex]::Match($x, 'ForceOntoOneSheet="(\w+)"').Groups[1].Value) +
  "; peças por folha " + $(($mm = [regex]::Match($x, '<SplitOptimization [^>]*MaxComponents="(\d+)"[^>]*MinComponents="(\d+)"')).Groups[1].Value + '/' + $mm.Groups[2].Value) +
  "; tabelas ligadas: " + (([regex]::Matches($x, '<TableType Name="(\w+)"[^>]*Enabled="true"') | ForEach-Object { $_.Groups[1].Value }) -join ', ')

# ---------- Iso.dwt / Iso_entrega.dwt (uma expressão LISP por linha: a linha de comando corta > ~2048 caracteres)
$lsp = @"
(setq pag-k $ks)
(defun pag-esc-pt (p) (mapcar '(lambda (c) (* c pag-k)) p))
(defun pag-esc-ent (d / tipo) (setq tipo (cdr (assoc 0 d))) (mapcar '(lambda (p) (cond ((and (member (car p) '(10 11 12 13)) (not (and (= tipo "MTEXT") (= (car p) 11)))) (cons (car p) (pag-esc-pt (cdr p)))) ((member (car p) '(40 46)) (cons (car p) (* (cdr p) pag-k))) ((and (= (car p) 41) (member tipo '("MTEXT" "LWPOLYLINE"))) (cons 41 (* (cdr p) pag-k))) ((and (= (car p) 43) (= tipo "LWPOLYLINE")) (cons 43 (* (cdr p) pag-k))) (T p))) d))
(defun pag-esc-bloco (nome / e d n) (setq e (entnext (tblobjname "BLOCK" nome)) n 0) (while (and e (/= (cdr (assoc 0 (setq d (entget e)))) "ENDBLK")) (entmod (pag-esc-ent d)) (setq n (1+ n) e (entnext e))) (princ (strcat "\nPAGA1 bloco " nome " " (itoa n))))
(defun pag-esc-modelo (/ ss ss2 i e) (setq ss (ssget "X" '((410 . "Model"))) ss2 (ssadd) i 0) (repeat (sslength ss) (setq e (ssname ss i) i (1+ i)) (if (not (and (= (cdr (assoc 0 (entget e))) "INSERT") (= (cdr (assoc 2 (entget e))) "Title Block"))) (ssadd e ss2))) (setvar "OSMODE" 0) (command "_.SCALE" ss2 "" "0,0" pag-k) (princ (strcat "\nPAGA1 modelo " (itoa (sslength ss2)))))
(defun pag-esc-tb-insert (/ ss i e) (setq ss (ssget "X" '((0 . "INSERT") (2 . "Title Block"))) i 0) (if ss (repeat (sslength ss) (setq e (ssname ss i) i (1+ i)) (entupd e))))
(defun pag-esc-vp (/ ss i e v n vc vh) (setq ss (ssget "X" '((0 . "VIEWPORT"))) i 0 n 0) (if ss (repeat (sslength ss) (setq e (ssname ss i) v (entget e) i (1+ i)) (if (/= (cdr (assoc 69 v)) 1) (progn (setvar "CTAB" (cdr (assoc 410 v))) (setq vc (pag-esc-pt (cdr (assoc 12 v))) vh (* (cdr (assoc 45 v)) pag-k)) (command "_.PSPACE") (command "_.SCALE" e "" "0,0" pag-k) (command "_.MSPACE") (setvar "CVPORT" (cdr (assoc 69 v))) (command "_.ZOOM" "_C" (list (car vc) (cadr vc)) vh) (command "_.PSPACE") (setq n (1+ n)))))) (setvar "CTAB" "Model") (princ (strcat "\nPAGA1 viewports " (itoa n))))
(defun pag-esc-layout (/ l d) (foreach p (dictsearch (namedobjdict) "ACAD_LAYOUT") (if (= (car p) 350) (progn (setq d (entget (cdr p))) (if (/= (strcase (cdr (assoc 1 d))) "MODEL") (progn (setq d (subst '(4 . "ISO_A1_(841.00_x_594.00_MM)") (assoc 4 d) d)) (setq d (subst '(44 . 841.0) (assoc 44 d) d)) (setq d (subst '(45 . 594.0) (assoc 45 d) d)) (foreach c '(10 11 14 15) (if (assoc c d) (setq d (subst (cons c (pag-esc-pt (cdr (assoc c d)))) (assoc c d) d)))) (entmod d) (princ (strcat "\nPAGA1 layout " (cdr (assoc 1 d)))))))))) (princ))
"@ -split "`r?`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ }
$scr = Join-Path $env:TEMP ("pag_a1_" + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.scr')
[IO.File]::WriteAllText($scr, ($lsp -join "`r`n") + "`r`n(pag-esc-bloco `"Title Block`")`r`n(pag-esc-tb-insert)`r`n(pag-esc-modelo)`r`n(pag-esc-vp)`r`n(pag-esc-layout)`r`n_.ZOOM _E`r`n_.QSAVE`r`n_.QUIT _Y`r`n", [Text.Encoding]::GetEncoding(1252))
foreach ($f in 'Iso.dwt', 'Iso_entrega.dwt') {
  $dwt = Join-Path $d $f
  if (-not (Test-Path $dwt)) { continue }
  $log = "$scr.$f.log"
  $p = Start-Process $Acc -ArgumentList "/i `"$dwt`" /s `"$scr`" /l en-US" -NoNewWindow -PassThru -RedirectStandardOutput $log
  if (-not $p.WaitForExit(180000)) { Stop-Process -Id $p.Id -Force; "${f}: Core Console travou ($log)"; continue }
  $t = (Get-Content $log -Raw) -replace "`0", ''
  "${f}: " + (([regex]::Matches($t, '(?m)^PAGA1 [^\r\n]*') | ForEach-Object { $_.Value.Substring(6) }) -join ' | ')
  $bak = [IO.Path]::ChangeExtension($dwt, '.bak')
  if (Test-Path $bak) { Remove-Item $bak -Force }
}
Remove-Item $scr -Force -ErrorAction SilentlyContinue
