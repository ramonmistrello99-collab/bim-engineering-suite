<#
  Iso.dwt dos estilos de isométrico do Plant 3D em português (BIM Engineering Suite):
    - carimbo (bloco "Title Block"): rótulos traduzidos (fonte Arial, aceita acento);
    - campo TÍTULO (Project_Description): centrado entre as bordas da faixa do título, altura 3,0 (A3) / 3,5 (A2);
    - campo PROJETO (Project_Name): 3,5 mm, centrado no espaço à esquerda do logo (o logo entra no pos_iso.ps1,
      faixa do PROJETO, à direita: NÃO pôr imagem no bloco, o Plant 2027 falha nas isos de várias folhas);
    - tabelas-modelo (ACAD_TABLE do espaço modelo): título e cabeçalhos traduzidos; a 3ª linha (<ID>, <QTY>...) é a
      chave que liga a coluna ao dado e NÃO muda.

  Roda no AutoCAD Core Console (sem tela, processo separado, sem COM). Backup de cada Iso.dwt antes, em
  <projeto>\_backup\estilo_iso\<estilo>\Iso.dwt.<data_hora>. Idempotente.

  Uso:  estilo_iso_pt_carimbo.ps1 -PastaIso "<projeto>\Isometric" [-Estilos Final_A3,Final_A2] [-LarguraLogo 33.44]
#>
param(
  [Parameter(Mandatory)][string]$PastaIso,
  [string[]]$Estilos = @('Final_A3', 'Final_A2'),
  # área do logo (pos_iso.ps1): logo 13,4 mm de altura x 37,34 mm + 0,8 mm de folga de cada lado = 38,94 mm à direita
  [double]$LarguraLogo = 38.94,
  [string]$Acc = 'C:\Program Files\Autodesk\AutoCAD 2027\accoreconsole.exe'
)
$ErrorActionPreference = 'Stop'
$tmp = Join-Path $env:TEMP ("pag_carimbo_" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $tmp | Out-Null
$inv = [Globalization.CultureInfo]::InvariantCulture
$bkRaiz = Join-Path (Split-Path -Parent $PastaIso) '_backup\estilo_iso'

# texto original exato -> português
$carimbo = [ordered]@{
  'DRAWING NUMBER:' = 'Nº DO DESENHO:'; 'JOB NUMBER:' = 'Nº DO PROJETO:'; 'SCALE:' = 'ESCALA:'; 'SHEET:' = 'FOLHA:'
  'UNIT:' = 'UNIDADE:'; 'SERVICE' = 'SERVIÇO'; 'PIPE SPEC' = 'ESPEC. TUBULAÇÃO'; 'MAX PRESSURE' = 'PRESSÃO MÁX.'
  'MAX TEMPERATURE' = 'TEMPERATURA MÁX.'; 'P&ID DWG ' = 'FLUXOGRAMA (P&ID)'; 'INSULATION SPEC' = 'ESPEC. ISOLAMENTO'
  'INSULATION THK' = 'ESP. ISOLAMENTO'; 'PROJECT NAME:' = 'PROJETO:'; 'DATE' = 'DATA'; 'DESCRIPTION' = 'DESCRIÇÃO'
  'TITLE:' = 'TÍTULO:'; 'LINE NO:' = 'Nº DA LINHA:'; 'APPD' = 'APROV.'; 'CHKD' = 'VERIF.'; 'DRAWN' = 'DESEN.'
  'OF' = 'DE'; 'AREA:' = 'ÁREA:'; 'TYPE:' = 'TIPO:'; 'N.T.S.' = 'S/ ESCALA'
}
$tabelas = [ordered]@{
  'BILL OF MATERIALS' = 'LISTA DE MATERIAIS'; 'CUT PIECE LIST' = 'LISTA DE CORTE'; 'ID' = 'ITEM'; 'QTY' = 'QTD.'
  'ND' = 'DN'; 'SCH/CLASS' = 'SCH/CL.'; 'SCH/CLASSE' = 'SCH/CL.'; 'WELD LIST' = 'LISTA DE SOLDAS'; 'TYPE' = 'TIPO'; 'CATEGORY' = 'CATEGORIA'; 'DESCRIPTION' = 'DESCRIÇÃO'; 'LENGTH' = 'COMPRIMENTO'
  'END1' = 'EXTREM. 1'; 'END2' = 'EXTREM. 2'
}
function MapaLisp($h) { ($h.GetEnumerator() | ForEach-Object { '("{0}" . "{1}")' -f $_.Key, $_.Value }) -join ' ' }
$mc = MapaLisp $carimbo
$mt = MapaLisp $tabelas
$wl = [string]::Format($inv, '{0:0.###}', $LarguraLogo)

# uma expressão por linha: a linha de comando corta linhas com mais de ~2048 caracteres
$lsp = @"
(defun pag-altura (d h / dy p10 p11)
 (setq dy (/ (- (cdr (assoc 40 d)) h) 2.0) p10 (cdr (assoc 10 d)) p11 (cdr (assoc 11 d)))
 (setq d (subst (cons 40 h) (assoc 40 d) d))
 (setq d (subst (list 10 (car p10) (+ (cadr p10) dy) 0.0) (assoc 10 d) d))
 (if p11 (setq d (subst (list 11 (car p11) (+ (cadr p11) dy) 0.0) (assoc 11 d) d)))
 d)
(defun pag-esquerda (d h x / y)
 (setq d (pag-altura d h) y (cadr (cdr (if (and (assoc 72 d) (/= (cdr (assoc 72 d)) 0)) (assoc 11 d) (assoc 10 d)))))
 (setq d (subst (cons 72 0) (assoc 72 d) d))
 (if (assoc 74 d) (setq d (subst (cons 74 0) (assoc 74 d) d)))
 (setq d (subst (list 10 x y 0.0) (assoc 10 d) d))
 (subst (list 11 x y 0.0) (assoc 11 d) d))
(defun pag-subst-attdef (d h c / )
 (setq d (pag-altura d h))
 (setq d (subst (list 10 c (caddr (assoc 10 d)) 0.0) (assoc 10 d) d))
 (subst (list 11 c (caddr (assoc 11 d)) 0.0) (assoc 11 d) d))
(defun pag-carimbo (/ b e d xr xtit xl n tl c ok)
 (setq b (tblobjname "BLOCK" "Title Block") xr -1e9 xtit nil n 0 ok 0)
 (if (null b) (princ "\nPAGCARIMBO_SEM_BLOCO")
  (progn
   (setq e (entnext b))
   (while (and e (/= (cdr (assoc 0 (setq d (entget e)))) "ENDBLK"))
    (cond ((and (= (cdr (assoc 0 d)) "LINE") (equal (cadr (cdr (assoc 10 d))) 62.0 0.01) (equal (cadr (cdr (assoc 11 d))) 62.0 0.01))
           (setq xr (max xr (car (cdr (assoc 10 d))) (car (cdr (assoc 11 d))))))
          ((and (= (cdr (assoc 0 d)) "TEXT") (member (cdr (assoc 1 d)) '("TITLE:" "TÍTULO:"))) (setq xtit (car (cdr (assoc 10 d))))))
    (setq e (entnext e)))
   (if xtit (setq xl (- xtit 1.69)))
   (setq e (entnext b))
   (while (and e (/= (cdr (assoc 0 (setq d (entget e)))) "ENDBLK"))
    (if (and (= (cdr (assoc 0 d)) "TEXT") (setq tl (assoc (cdr (assoc 1 d)) '($mc))))
     (progn (setq d (subst (cons 1 (cdr tl)) (assoc 1 d) d)) (entmod d) (setq n (1+ n))))
    ;; tamanhos (pedido do usuário 04/11/2026: fonte do carimbo menor): rótulos 2,0 / S/ ESCALA e valores 2,5 / projeto 3,0
    (if (and (= (cdr (assoc 0 d)) "TEXT") (>= (cdr (assoc 40 d)) 1.9))
     (entmod (pag-altura d (if (= (cdr (assoc 1 d)) "S/ ESCALA") 2.5 2.0))))
    (if (and (= (cdr (assoc 0 d)) "ATTDEF") xl (> xr 0))
     ;; TÍTULO alinhado à esquerda, sob o rótulo "TÍTULO:" (pedido do usuário 04/11/2026)
     (cond ((= (cdr (assoc 2 d)) "Project_Description")
            (entmod (pag-esquerda d 2.5 (+ xtit 0.5))) (setq ok (1+ ok)))
           ((= (cdr (assoc 2 d)) "Project_Name")
            (entmod (pag-subst-attdef d 3.0 (/ (+ xl (- xr $wl)) 2.0))) (setq ok (1+ ok)))
           (T (entmod (pag-altura d 2.5)))))
    (setq e (entnext e)))
   (princ (strcat "\nPAGCARIMBO textos=" (itoa n) " campos=" (itoa ok) " xl=" (vl-princ-to-string xl) " xr=" (rtos xr 2 2)))))
 (princ))
(defun pag-tabelas (/ ss i e d n tr)
 (setq ss (ssget "X" '((0 . "ACAD_TABLE"))) i 0 n 0)
 (if ss (repeat (sslength ss) (setq e (ssname ss i) d (entget e) i (1+ i))
  (entmod (mapcar '(lambda (p) (if (and (member (car p) '(1 302)) (= (type (cdr p)) 'STR) (setq tr (assoc (cdr p) '($mt)))) (progn (setq n (1+ n)) (cons (car p) (cdr tr))) p)) d))
  (entupd e)))
 (princ (strcat "\nPAGTABELAS trocas=" (itoa n))) (princ))
"@ -split "`r?`n" | ForEach-Object { $_.Trim() }
$scr = Join-Path $tmp 'carimbo.scr'
# script em ANSI (cp1252), como o Core Console lê o .scr; termina com quebra de linha (senão o QUIT não é enviado)
[IO.File]::WriteAllText($scr, ($lsp -join "`r`n") + "`r`n(pag-carimbo)`r`n(pag-tabelas)`r`n_.QSAVE`r`n_.QUIT _Y`r`n", [Text.Encoding]::GetEncoding(1252))

foreach ($e in $Estilos) {
  $dwt = Join-Path $PastaIso "$e\Iso.dwt"
  if (-not (Test-Path $dwt)) { "${e}: Iso.dwt não encontrado"; continue }
  $bk = Join-Path $bkRaiz $e
  New-Item -ItemType Directory -Force $bk | Out-Null
  Copy-Item $dwt (Join-Path $bk ("Iso.dwt." + (Get-Date -Format 'yyyyMMdd_HHmmss')))
  $log = Join-Path $tmp "$e.log"
  $p = Start-Process $Acc -ArgumentList "/i `"$dwt`" /s `"$scr`" /l en-US" -NoNewWindow -PassThru -RedirectStandardOutput $log
  if (-not $p.WaitForExit(180000)) { Stop-Process -Id $p.Id -Force; "${e}: Core Console TRAVOU (log $log)"; continue }
  $t = (Get-Content $log -Raw) -replace "`0", ''
  $r1 = ([regex]::Match($t, '(?m)^PAGCARIMBO [^"\r\n]*')).Value
  $r2 = ([regex]::Match($t, '(?m)^PAGTABELAS [^"\r\n]*')).Value
  # o QSAVE do Core Console deixa Iso.bak na pasta do estilo: vai para o backup
  $bak = Join-Path $PastaIso "$e\Iso.bak"
  if (Test-Path $bak) { Move-Item $bak (Join-Path $bk ("Iso.bak." + (Get-Date -Format 'yyyyMMdd_HHmmss'))) -Force }
  "${e}: $r1 | $r2 (exit $($p.ExitCode))"
}
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
