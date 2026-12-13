<#
  Pós-processamento dos isométricos de produção do Plant 3D (depois do "Create Production Iso").

  O DWG que o Plant gerou NÃO é alterado (o Plant relê o iso existente ao sobrescrever; um DWG regravado fora dele
  passa a falhar). Para cada DWG de iso das pastas indicadas, no AutoCAD Core Console (sem tela, sem COM):
    1. DATA do carimbo: o Plant grava no formato americano (mm/dd/aa: 11/04/26 = 4 de novembro) -> dd/mm/aaaa.
    2. LOGO da BIM Engineering Suite em cada carimbo (faixa do PROJETO, à direita, 12 mm de altura). Vai aqui e não no Iso.dwt:
       imagem dentro do bloco "Title Block" faz o Plant 2027 falhar nas linhas com mais de uma folha (ensaio 04/11/2026).
    3. IMAGEFRAME = 0 (sem moldura em volta do logo).
    4. Grava a CÓPIA DE ENTREGA (SAVEAS) em -Entrega e plota cada folha dela em PDF (DWG To PDF.pc3, folha ISO
       inteira A3/A2/A1 conforme o estilo, extensão ajustada e centralizada, monochrome.ctb, com espessuras).
  Depois junta um PDF por linha e o jogo completo (juntar_pdf.py).

  Uso: pos_iso.ps1 -Desenhos <...\Isometric\<estilo>\ProdIsos\Drawings>[,<outra>] -Entrega <pasta DWG>
                   -SaidaPdf <pasta PDF> -Jogo <nome do PDF completo> [-Logo <png>] [-Png <pasta p/ conferência>]
  O logo padrão é <...\Isometric>\PAGOLD_LOGO.png (cópia do logo do carimbo do Advance Steel).
  A imagem do logo é referência externa (caminho absoluto): ao mandar o DWG para fora, mandar o PNG junto.
#>
param(
  [Parameter(Mandatory)][string[]]$Desenhos,
  [Parameter(Mandatory)][string]$Entrega,
  [Parameter(Mandatory)][string]$SaidaPdf,
  [Parameter(Mandatory)][string]$Jogo,
  [string]$Logo = '',
  [string]$Png = '',
  # faixa do PROJETO tem 15 mm: logo 13,4 mm com 0,8 mm de folga em cima, embaixo, à direita e até a linha de separação
  [double]$AlturaLogo = 13.4,
  [double]$Folga = 0.8,
  # campos do carimbo na entrega (pedido do usuário 04/11/2026); vazio = mantém o que o Plant escreveu
  [string]$Projeto = '',
  [string]$Titulo = '',
  [string]$Area = '',
  [string]$NumeroProjeto = '',
  [string]$NumeroDesenho = '',
  # demais campos (emissão): revisão, unidade, condições de projeto, isolamento; vazio = não escreve
  [string]$Rev = '0',
  [string]$RevDescricao = 'EMISSÃO INICIAL',
  # revisões anteriores no quadro de revisões (linhas de baixo): 'A|EMITIDO PARA APROVAÇÃO|05/11/2026;...'
  [string]$RevAnteriores = '',
  [string]$Unidade = 'UTILIDADES',
  # campo SERVIÇO do carimbo (06/11/2026: vinha da propriedade Service da linha no Plant, vazia no PRJ0001)
  [string]$Servico = '',
  [string]$Tipo = 'ISOMÉTRICO',
  [string]$Pressao = 'A DEFINIR',
  [string]$Temperatura = 'A DEFINIR',
  [string]$Fluxograma = '—',
  [string]$EspIsolamento = 'SEM ISOLAMENTO',
  [string]$EspessuraIsolamento = '—',
  [string[]]$Somente = @(),
  # desenhos de spool (estilo Spool_A3): Nº DO DESENHO e folhas <linha>-SP01, -SP02...; cópia <linha><SufixoArquivo>.dwg
  [switch]$Spool,
  [string]$SufixoArquivo = '',
  [switch]$ManterTemp,
  [string]$Acc = 'C:\Program Files\Autodesk\AutoCAD 2027\accoreconsole.exe',
  [string]$Python = 'python'
)
$ErrorActionPreference = 'Stop'
$aqui = Split-Path -Parent $MyInvocation.MyCommand.Path
$folhas = Join-Path $SaidaPdf 'folhas'
New-Item -ItemType Directory -Force $folhas, $Entrega | Out-Null
Get-ChildItem $folhas -Filter *.pdf | Remove-Item -Force
$tmp = Join-Path $env:TEMP ("pag_pos_iso_" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $tmp | Out-Null
$fp = $folhas -replace '\\', '/'
$inv = [Globalization.CultureInfo]::InvariantCulture

# funções LISP do carimbo (data, atributos, células, logo, tabelas), comuns com o pos_planta.ps1
$lspComum = [IO.File]::ReadAllText((Join-Path $aqui 'pag_carimbo.lsp'), [Text.Encoding]::UTF8)

foreach ($pasta in $Desenhos) {
  # estilo pela pasta ...\Isometric\<estilo>\ProdIsos\Drawings
  $dirEstilo = Split-Path -Parent (Split-Path -Parent $pasta)
  $estilo = Split-Path -Leaf $dirEstilo
  $logoArq = if ($Logo) { $Logo } else { Join-Path (Split-Path -Parent $dirEstilo) 'PAGOLD_LOGO.png' }
  $lp = $logoArq -replace '\\', '/'
  # bloco do carimbo do Iso.dwt atual do estilo, exportado (WBLOCK) para redefinir o carimbo das cópias
  $tbEstilo = ''
  # Iso_entrega.dwt (se houver) = carimbo ajustado só para a entrega: no A2 o Plant 2027 não gera a 001 (19 folhas)
  # com os campos PROJETO/TÍTULO reposicionados no Iso.dwt (ensaiado 04/11/2026), então a geração usa o carimbo original
  $dwtEstilo = Join-Path $dirEstilo 'Iso_entrega.dwt'
  if (-not (Test-Path $dwtEstilo)) { $dwtEstilo = Join-Path $dirEstilo 'Iso.dwt' }
  if (Test-Path $dwtEstilo) {
    $tbArq = Join-Path $tmp "TB_$estilo.dwg"
    $tbEstilo = $tbArq -replace '\\', '/'
    $scrTb = Join-Path $tmp "tb_$estilo.scr"
    [IO.File]::WriteAllText($scrTb, "(setvar `"FILEDIA`" 0)`r`n(command `"_.-WBLOCK`" `"$tbEstilo`" `"Title Block`")`r`n_.QUIT _Y`r`n", [Text.Encoding]::GetEncoding(1252))
    $p = Start-Process $Acc -ArgumentList "/i `"$dwtEstilo`" /s `"$scrTb`" /l en-US" -NoNewWindow -PassThru -RedirectStandardOutput (Join-Path $tmp "tb_$estilo.log")
    if (-not $p.WaitForExit(120000)) { Stop-Process -Id $p.Id -Force }
    if (-not (Test-Path $tbArq)) { "${estilo}: não exportei o carimbo do Iso.dwt (cópias ficam com o carimbo da geração)"; $tbEstilo = '' }
  }
  $papel = if ($estilo -match 'A2') { 'ISO full bleed A2 (594.00 x 420.00 MM)' } elseif ($estilo -match 'A1') { 'ISO full bleed A1 (841.00 x 594.00 MM)' } else { 'ISO full bleed A3 (420.00 x 297.00 MM)' }
  # o carimbo do A1 é o do A2 ampliado √2 (estilo_iso_a1.ps1): medidas do logo e das células na mesma proporção
  $k = if ($estilo -match 'A1') { [math]::Sqrt(2) } else { 1.0 }
  $ks = $k.ToString('0.########', $inv)
  $plot = @"
(defun pag-plot (/ f)
 (foreach lay (pag-lays)
  (setq f (strcat "$fp/" lay ".pdf"))
  (command "_.-PLOT" "_Y" lay "DWG To PDF.pc3" "$papel" "_M" "_L" "_N" "_E" "_F" "_C" "_Y" "monochrome.ctb" "_Y" "_N" "_N" "_N" f "_N" "_Y")
  (princ (strcat "\nPAGPOS_FOLHA|" lay "|" (if (findfile f) "ok" "FALTOU"))))
 (princ))
"@
  foreach ($dwg in Get-ChildItem $pasta -Filter *.dwg | Sort-Object Name | Where-Object { -not $Somente -or $Somente -contains $_.BaseName }) {
    $nomeCopia = $dwg.BaseName + $SufixoArquivo + $dwg.Extension
    $copia = Join-Path $Entrega $nomeCopia
    # no fim, QUIT do Core Console pergunta "descartar alterações?": _Y descarta (a cópia já foi gravada pelo SAVEAS)
    foreach ($x in $copia, [IO.Path]::ChangeExtension($copia, '.bak')) { if (Test-Path $x) { Remove-Item $x -Force } }
    $cp = $copia -replace '\\', '/'
    $passos = @(
      ('(setq pag-k {0})' -f $ks)
      ('(pag-carimbo-novo "{0}")' -f $tbEstilo)
      '(pag-tabelas)'
      # texto das tabelas em PRETO (o IsoGen grava cor ciano por célula, que o monochrome.ctb não troca) - pedido do usuário 05/11/2026
      '(pag-tab-preto)'
      # A1: o IsoGen põe a continuação da LISTA DE SOLDAS fora das folhas (não aparece) - tabela removida; soldas continuam numeradas
      $(if ($estilo -match 'A1') { '(pag-sem-lista-soldas)' } else { '(princ)' })
      '(pag-data)'
      ('(pag-attr "Project_Name" "{0}")' -f $Projeto)
      ('(pag-attr "Project_Description" "{0}")' -f $Titulo)
      # pag-campo: o IsoGen só cria o atributo que tem valor (linha sem Service no Plant = sem atributo); escreve na
      # posição do ATTDEF e não sobrescreve valor que o Plant já pôs
      # a 80% da altura (como a UNIDADE): "AR COMPRIMIDO DE SERVIÇO" passava da célula no A3
      $(if ($Servico) { '(progn (setq pag-fator-h 0.8) (pag-campo "Service" "{0}") (setq pag-fator-h nil))' -f $Servico } else { '(princ)' })
      # o IsoGen só cria atributo com valor: Nº DO PROJETO vazio no Plant não existe no carimbo -> texto na célula;
      # com o número gravado no projeto (projeto_dados.py) o atributo existe e a célula não é escrita (senão duplica)
      ('(if (not (pag-tem-attr "Project_Number")) (pag-celula "Nº DO PROJETO:" "{0}"))' -f $NumeroProjeto)
      ('(if (not (pag-tem-attr "AREA")) (pag-celula "ÁREA:" "{0}"))' -f $Area)
      ('(pag-campo "InsulationSpec" "{0}")' -f $EspIsolamento)
      ('(pag-campo "InsulationThickness" "{0}")' -f $EspessuraIsolamento)
      ('(pag-tabela-meio "PRESSÃO MÁX." "{0}")' -f $Pressao)
      ('(pag-tabela-meio "TEMPERATURA MÁX." "{0}")' -f $Temperatura)
      ('(pag-tabela-meio "FLUXOGRAMA (P&ID)" "{0}")' -f $Fluxograma)
      # UNIDADE e TIPO: células estreitas, valor a 80% da altura
      '(setq pag-fator-h 0.8)'
      ('(pag-campo "Unit" "{0}")' -f $Unidade)
      ('(pag-como "UNIDADE:" "Unit" "TIPO:" "{0}")' -f $Tipo)
      '(setq pag-fator-h nil)'
      # revisão do carimbo (o Plant grava a da geração; a emissão manda)
      ('(pag-attr "REV" "{0}")' -f $Rev)
      $(if ($RevAnteriores) { '(pag-revisoes (list ' + (((@($RevAnteriores -split ';' | Where-Object { $_ }) + "$Rev|$RevDescricao|$(Get-Date -Format 'dd/MM/yyyy')") | ForEach-Object { $c = $_ -split '\|'; '(list "{0}" "{1}" "{2}")' -f $c[0], $c[1], $c[2] }) -join ' ') + '))' } else { '(pag-revisao "{0}" "{1}")' -f $Rev, $RevDescricao })
      ('(pag-arquivo "ARQUIVO: {0}")' -f $nomeCopia)
      ('(pag-logo "{0}" {1} {2})' -f $lp, [string]::Format($inv, '{0:0.###}', $AlturaLogo * $k), [string]::Format($inv, '{0:0.###}', $Folga * $k))
      # Nº DO DESENHO próprio (ex.: isométrico geral A1 da linha, que tem o mesmo nome de arquivo do jogo de fabricação)
      $(if ($NumeroDesenho) { '(pag-attr "DWGNAME" "{0}")' -f $NumeroDesenho } else { '(princ)' })
      $(if ($Spool) { '(pag-spool-nomes "{0}")' -f $dwg.BaseName } else { '(princ)' })
      # sem moldura no logo: no Core Console quem manda é FRAME (IMAGEFRAME sozinho não vale na plotagem)
      '(setvar "FRAME" 0)'
      '(setvar "IMAGEFRAME" 0)'
      ('(command "_.SAVEAS" "2018" "{0}")' -f $cp)
      '(princ (strcat "\nPAGPOS_COPIA " (getvar "DWGPREFIX") (getvar "DWGNAME")))'
    )
    # 2ª passada, na cópia já gravada: FRAME/IMAGEFRAME mudados na mesma sessão em que o logo foi anexado não valem
    # (a cópia ficava com FRAME=3 e a moldura saía no PDF); abrindo de novo, FRAME 0 vale
    $passos2 = @('(setvar "FRAME" 0)', '(setvar "IMAGEFRAME" 0)', '(command "_.REGENALL")', '(pag-plot)')
    $scr = Join-Path $tmp ($dwg.BaseName + '.scr')
    [IO.File]::WriteAllText($scr, $lspComum + "`r`n" + ($passos -join "`r`n") + "`r`n_.QUIT _Y`r`n", [Text.Encoding]::GetEncoding(1252))
    $scr2 = Join-Path $tmp ($dwg.BaseName + '_plot.scr')
    [IO.File]::WriteAllText($scr2, $lspComum + "`r`n" + $plot + "`r`n" + ($passos2 -join "`r`n") + "`r`n_.QUIT _Y`r`n", [Text.Encoding]::GetEncoding(1252))
    $log = Join-Path $tmp ($dwg.BaseName + '.log')
    $antes = (Get-FileHash $dwg.FullName).Hash
    $p = Start-Process $Acc -ArgumentList "/i `"$($dwg.FullName)`" /s `"$scr`" /l en-US" -NoNewWindow -PassThru -RedirectStandardOutput $log
    if (-not $p.WaitForExit(300000)) { Stop-Process -Id $p.Id -Force; "$($dwg.Name): TRAVOU (log $log)"; continue }
    $t = (Get-Content $log -Raw) -replace "`0", ''
    if (Test-Path $copia) {
      $log2 = Join-Path $tmp ($dwg.BaseName + '_plot.log')
      $p = Start-Process $Acc -ArgumentList "/i `"$copia`" /s `"$scr2`" /l en-US" -NoNewWindow -PassThru -RedirectStandardOutput $log2
      if (-not $p.WaitForExit(300000)) { Stop-Process -Id $p.Id -Force; "$($dwg.Name): plotagem TRAVOU (log $log2)"; continue }
      $t += (Get-Content $log2 -Raw) -replace "`0", ''
    }
    $ok = ([regex]::Matches($t, '(?m)^PAGPOS_FOLHA\|[^|]+\|ok')).Count
    $falta = ([regex]::Matches($t, '(?m)^PAGPOS_FOLHA\|[^|]+\|FALTOU')).Count
    $dt = ([regex]::Match($t, '(?m)^PAGPOS_DATA (\d+)')).Groups[1].Value
    $lg = ([regex]::Match($t, '(?m)^PAGPOS_LOGO (\d+)')).Groups[1].Value
    $intacto = if ((Get-FileHash $dwg.FullName).Hash -eq $antes) { 'original intacto' } else { 'ATENÇÃO: original mudou' }
    $temCopia = if (Test-Path $copia) { 'cópia gravada' } else { 'CÓPIA NÃO GRAVADA' }
    "{0} [{1}]: {2} folha(s) em PDF{3}; data {4}x; logo {5}x; {6}; {7}" -f $dwg.Name, $estilo, $ok, $(if ($falta) { ", $falta FALTARAM" } else { '' }), $dt, $lg, $temCopia, $intacto
  }
}
Get-ChildItem $SaidaPdf -Filter *.pdf | Remove-Item -Force
$args2 = @((Join-Path $aqui 'juntar_pdf.py'), $folhas, $SaidaPdf, $Jogo, '--dwg', $Entrega)
if ($Png) { $args2 += @('--png', $Png) }
& $Python -I @args2
if ($ManterTemp) { "temporários em $tmp" } else { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
