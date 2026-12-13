<#
  Confere se a LISTA DE CORTE dos isométricos está completa: soma os comprimentos da lista de corte de todas as
  folhas de cada linha (tabelas ACAD_TABLE dos DWG, lidas no Core Console) e compara com o comprimento de tubo da
  linha no PCF (mesmo DN). O IsoGen CORTA as linhas da tabela que não cabem na área de tabelas da folha (sem aviso e
  sem folha de continuação) quando a folha tem peças demais - ensaiado 05/11/2026 com o A3 "menos folhas".

  Uso: conferir_listas_iso.ps1 -Desenhos <pasta com os isométricos> [-Prefixo 700-AUG] -Pcf <pcf>... [-Tolerancia 30]
  Saída: uma linha por linha de tubulação: OK ou FALTA <mm> por DN.
#>
param(
  [Parameter(Mandatory)][string]$Desenhos,
  [Parameter(Mandatory)][string[]]$Pcf,
  [double]$Tolerancia = 30,
  # largura do carimbo (mm): tabela inserida além disso está fora da folha (A3 = 420, A2 = 594, A1 = 841)
  [double]$Largura = 420,
  # prefixo das linhas (ex.: 700-AUG): só os isométricos <Prefixo>-*.dwg
  [string]$Prefixo = '*',
  [string]$Acc = 'C:\Program Files\Autodesk\AutoCAD 2027\accoreconsole.exe',
  [string]$Python = 'python'
)
$ErrorActionPreference = 'Stop'
$tmp = Join-Path $env:TEMP ("pag_conf_" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $tmp | Out-Null
# todas as células de texto das tabelas, em ordem (o título da tabela vem primeiro)
$lsp = '(defun pagcells (/ ss i d) (setq ss (ssget "X" ''((0 . "VIEWPORT"))) i 0) (if ss (repeat (sslength ss) (setq d (entget (ssname ss i)) i (1+ i)) (if (and (/= (cdr (assoc 69 d)) 1) (> (cdr (assoc 40 d)) 100.0)) (princ (strcat "
PAGVP|" (rtos (car (cdr (assoc 12 d))) 2 1) "|" (rtos (cdr (assoc 40 d)) 2 1)))))) (setq ss (ssget "X" ''((0 . "ACAD_TABLE"))) i 0) (if ss (repeat (sslength ss) (setq d (entget (ssname ss i)) i (1+ i)) (princ (strcat "
PAGTAB_INI|" (rtos (car (cdr (assoc 10 d))) 2 1))) (foreach p d (if (= (car p) 302) (princ (strcat "
PAGCEL|" (cdr p))))) (princ "
PAGTAB_FIM"))) (princ))'
$scr = Join-Path $tmp 'c.scr'
[IO.File]::WriteAllText($scr, "$lsp`r`n(pagcells)`r`n_.QUIT _Y`r`n", [Text.Encoding]::GetEncoding(1252))
$saida = Join-Path $tmp 'celulas.txt'
$linhasTxt = [Collections.Generic.List[string]]::new()
foreach ($dwg in Get-ChildItem $Desenhos -Filter "$Prefixo-*.dwg" | Sort-Object Name) {
  Copy-Item $dwg.FullName "$tmp\x.dwg" -Force
  $p = Start-Process $Acc -ArgumentList "/i `"$tmp\x.dwg`" /s `"$scr`" /l en-US" -NoNewWindow -PassThru -RedirectStandardOutput "$tmp\c.log"
  if (-not $p.WaitForExit(180000)) { Stop-Process -Id $p.Id -Force }
  $t = (Get-Content "$tmp\c.log" -Raw -Encoding UTF8) -replace "`0", ''
  $linhasTxt.Add("ARQ|$($dwg.BaseName)")
  foreach ($l in ($t -split "`r?`n")) { if ($l -match '^PAG(CEL\||TAB_|VP\|)') { $linhasTxt.Add($l) } }
}
[IO.File]::WriteAllLines($saida, $linhasTxt, (New-Object Text.UTF8Encoding($false)))
$py = @'
import sys, re, collections, os
sys.path.insert(0, os.path.dirname(sys.argv[1]))
from planta_anotacoes import ler_pcf
import math
cel, tol, larg = sys.argv[2], float(sys.argv[3]), float(sys.argv[4])
fora = collections.Counter()
fora_tit = collections.defaultdict(set)
soldas_fora = collections.Counter()
modelo = {}
for f in sys.argv[5:]:
    n, comps = ler_pcf(f)
    s = collections.Counter()
    for c in comps:
        if c['tipo'] == 'PIPE' and not c['cont'] and len(c['ep']) >= 2:
            s[c['ep'][0][3]] += math.dist(c['ep'][0][:3], c['ep'][1][:3])
    modelo[n] = s
lista = collections.defaultdict(collections.Counter)
pedacos = collections.defaultdict(collections.Counter)
arq, tab = None, None
for l in open(cel, encoding='utf-8'):
    l = l.rstrip('\n')
    if l.startswith('ARQ|'):
        arq = l[4:]; vps = []; continue   # um DWG por linha (as folhas são layouts do mesmo DWG)
    if l.startswith('PAGVP|'):
        _, cx, w = l.split('|'); vps.append((float(cx), float(w))); continue
    if l.startswith('PAGTAB_INI'):
        x = float(l.split('|')[1]) if '|' in l else 0.0
        tab = []
        # cada folha (layout) mostra uma faixa do modelo (centro da janela +- largura/2); tabela fora de todas = invisível
        if not any(cx - w / 2 - 1 <= x <= cx + w / 2 for cx, w in vps):
            fora[arq] += 1
            tab = 'FORA'
            continue
        continue
    if l == 'PAGTAB_FIM':
        tab = None if tab in ('FORA', 'FORA2') else tab
        if tab and tab[0].strip().upper() in ('LISTA DE CORTE', 'CUT PIECE LIST'):
            for i, v in enumerate(tab):
                m = re.match(r'^(\d+(?:\.\d+)?)MM$', v.strip())
                if m and i + 1 < len(tab):
                    # DN decimal (1.5") ou em fração (1 1/2", 3/4" - spec galvanizada roscada, 06/11/2026)
                    dn = re.match(r'^(?:(\d+(?:\.\d+)?)|(?:(\d+)\s+)?(\d+)/(\d+))"', tab[i + 1].strip())
                    if dn:
                        val = float(dn.group(1)) if dn.group(1) else (float(dn.group(2) or 0) + float(dn.group(3)) / float(dn.group(4)))
                        lista[arq][val] += float(m.group(1))
                        pedacos[arq][val] += 1
        tab = None; continue
    if tab == 'FORA' and l.startswith('PAGCEL|'):
        tit = l[7:].strip().upper()
        if tit in ('WELD LIST', 'LISTA DE SOLDAS'):   # removida no pos_iso.ps1 (A1): só informa
            fora[arq] -= 1; soldas_fora[arq] += 1
        else:
            fora_tit[arq].add(tit)
        tab = 'FORA2'; continue
    if isinstance(tab, list) and l.startswith('PAGCEL|'):
        tab.append(l[7:])
ruim = 0
for n in sorted(modelo):
    partes = []
    for dn in sorted(set(modelo[n]) | set(lista[n])):
        d = modelo[n][dn] - lista[n][dn]
        # o IsoGen arredonda cada pedaço para cima (até +1 mm por pedaço): lista maior que o modelo até isso é normal;
        # pedaço faltando (lista menor) é sempre > tol
        if d > tol or -d > tol + pedacos[n][dn]:
            partes.append(f'{dn:g}": modelo {modelo[n][dn]:.0f} / lista {lista[n][dn]:.0f} (falta {d:.0f})')
    if partes:
        ruim += 1
    if fora[n]:
        ruim += 0 if partes else 1
    print(n, ('OK' if not partes and not fora[n] else ('INCOMPLETA: ' + '; '.join(partes) if partes else 'TABELA FORA DA FOLHA'))
          + (f" ({fora[n]} tabela(s) fora da folha: {', '.join(sorted(fora_tit[n]))})" if fora[n] else '')
          + (f' [{soldas_fora[n]} pedaço(s) de lista de soldas fora da folha: removida no pos_iso]' if soldas_fora[n] else ''))
print('RESULTADO', 'OK' if not ruim else f'{ruim} linha(s) com lista incompleta ou tabela fora da folha')
'@
$pyf = Join-Path $tmp 'conf.py'
[IO.File]::WriteAllText($pyf, $py, (New-Object Text.UTF8Encoding($false)))
$env:PYTHONIOENCODING = 'utf-8'
& $Python -I $pyf (Join-Path $PSScriptRoot 'planta_anotacoes.py') $saida $Tolerancia $Largura @Pcf
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
