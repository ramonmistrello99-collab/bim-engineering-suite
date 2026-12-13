<#
  Gera os ícones da faixa "PAG Tubulação" (PAG_Plant) em PNG: icones\<COMANDO>_32.png (botão grande) e _16.png (pequeno).
  Desenho vetorial simples, mesma paleta BIM Engineering Suite (azul/laranja), fundo transparente. Determinístico: mesmo script = mesmos PNG.
  Uso: powershell -File gerar_icones.ps1   (o Instalar_PAG_Plant.ps1 copia a pasta icones para o pacote)
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$dir = Join-Path $PSScriptRoot 'icones'
New-Item -ItemType Directory -Force $dir | Out-Null

$AZUL = [Drawing.Color]::FromArgb(255, 31, 78, 121)
$AZUL2 = [Drawing.Color]::FromArgb(255, 70, 130, 190)
$LARANJA = [Drawing.Color]::FromArgb(255, 230, 126, 34)
$VERDE = [Drawing.Color]::FromArgb(255, 46, 160, 67)
$VERMELHO = [Drawing.Color]::FromArgb(255, 210, 50, 45)
$CINZA = [Drawing.Color]::FromArgb(255, 120, 130, 140)

function Caneta($c, $w) { $p = New-Object Drawing.Pen($c, $w); $p.StartCap = 'Round'; $p.EndCap = 'Round'; $p.LineJoin = 'Round'; $p }
function Pincel($c) { New-Object Drawing.SolidBrush($c) }

# cada desenho recebe Graphics já escalado para 32x32
$desenhos = [ordered]@{
  'PAGNOVODESENHO' = {
    param($g)
    $g.FillRectangle((Pincel ([Drawing.Color]::White)), 6, 3, 18, 25)
    $g.DrawRectangle((Caneta $AZUL 2), 6, 3, 18, 25)
    $g.DrawLine((Caneta $AZUL2 3), 10, 18, 20, 18)                     # tubo
    $g.FillEllipse((Pincel $VERDE), 17, 17, 13, 13)
    $g.DrawLine((Caneta ([Drawing.Color]::White) 2.5), 23.5, 20, 23.5, 27)
    $g.DrawLine((Caneta ([Drawing.Color]::White) 2.5), 20, 23.5, 27, 23.5)
  }
  'PLANTPCFTOPIPE' = {
    param($g)
    $g.FillRectangle((Pincel ([Drawing.Color]::White)), 2, 3, 13, 17)
    $g.DrawRectangle((Caneta $CINZA 1.5), 2, 3, 13, 17)
    $f = New-Object Drawing.Font('Arial', 5.5, [Drawing.FontStyle]::Bold); $g.DrawString('PCF', $f, (Pincel $AZUL), 1.5, 8)
    $g.DrawLine((Caneta $LARANJA 2.5), 10, 23, 17, 23); $g.FillPolygon((Pincel $LARANJA), [Drawing.PointF[]]@((New-Object Drawing.PointF 16,19),(New-Object Drawing.PointF 21,23),(New-Object Drawing.PointF 16,27)))
    $g.DrawLine((Caneta $AZUL 6), 22, 9, 22, 29); $g.DrawLine((Caneta $AZUL 6), 22, 9, 30, 9)
  }
  'PAGCONECTAR' = {
    param($g)
    $g.DrawLine((Caneta $AZUL 7), 2, 16, 12, 16); $g.DrawLine((Caneta $AZUL 7), 20, 16, 30, 16)
    $g.FillRectangle((Pincel $LARANJA), 11, 10, 10, 12)
    $g.DrawRectangle((Caneta $AZUL 1.5), 11, 10, 10, 12)
    $g.DrawLine((Caneta ([Drawing.Color]::White) 1.5), 14, 11, 14, 21); $g.DrawLine((Caneta ([Drawing.Color]::White) 1.5), 18, 11, 18, 21)
  }
  'PAGPONTAS' = {
    param($g)
    $g.DrawLine((Caneta $AZUL 7), 3, 20, 18, 20); $g.DrawLine((Caneta $AZUL 7), 18, 20, 18, 9)
    $g.DrawEllipse((Caneta $VERMELHO 2.5), 12, 1, 12, 12)
    $g.DrawEllipse((Caneta $VERMELHO 2.5), 18, 18, 12, 12)
    $g.FillEllipse((Pincel $VERMELHO), 22, 22, 4, 4)
  }
  'PLANTPRODUCTIONISO' = {
    param($g)
    $c = Caneta $AZUL 3.5
    $g.DrawLine($c, 4, 24, 13, 19); $g.DrawLine($c, 13, 19, 13, 8); $g.DrawLine($c, 13, 8, 24, 14); $g.DrawLine($c, 24, 14, 24, 26)
    $g.DrawLine((Caneta $CINZA 1), 2, 30, 16, 22); $g.DrawLine((Caneta $CINZA 1), 16, 22, 30, 30)
    $g.FillEllipse((Pincel $LARANJA), 10.5, 16.5, 5, 5); $g.FillEllipse((Pincel $LARANJA), 21.5, 11.5, 5, 5)
  }
  'PAGCONFERIR' = {
    param($g)
    $g.FillRectangle((Pincel ([Drawing.Color]::White)), 5, 3, 20, 26); $g.DrawRectangle((Caneta $AZUL 2), 5, 3, 20, 26)
    foreach ($y in 9, 15, 21) { $g.DrawLine((Caneta $CINZA 2), 13, $y, 22, $y) }
    foreach ($y in 9, 15, 21) { $g.DrawLines((Caneta $VERDE 2), [Drawing.PointF[]]@((New-Object Drawing.PointF 7.5,$y),(New-Object Drawing.PointF 9,($y+1.5)),(New-Object Drawing.PointF 11.5,($y-2)))) }
  }
  'PAGEMITIR' = {
    param($g)
    $g.FillRectangle((Pincel ([Drawing.Color]::White)), 3, 6, 18, 23); $g.DrawRectangle((Caneta $AZUL 2), 3, 6, 18, 23)
    $g.DrawRectangle((Caneta $AZUL 1.5), 11, 22, 10, 7)
    $pts = [Drawing.PointF[]]@((New-Object Drawing.PointF 14,13),(New-Object Drawing.PointF 31,2),(New-Object Drawing.PointF 24,19),(New-Object Drawing.PointF 20,15))
    $g.FillPolygon((Pincel $LARANJA), $pts); $g.DrawPolygon((Caneta $AZUL 1.2), $pts)
  }
  'PAGPUBLICAR' = {
    param($g)
    $nuvem = Pincel $AZUL2
    $g.FillEllipse($nuvem, 3, 12, 12, 12); $g.FillEllipse($nuvem, 9, 6, 15, 15); $g.FillEllipse($nuvem, 17, 11, 13, 13); $g.FillRectangle($nuvem, 9, 17, 15, 7)
    $g.DrawLine((Caneta ([Drawing.Color]::White) 3), 16, 28, 16, 14)
    $g.FillPolygon((Pincel ([Drawing.Color]::White)), [Drawing.PointF[]]@((New-Object Drawing.PointF 10.5,17),(New-Object Drawing.PointF 16,11),(New-Object Drawing.PointF 21.5,17)))
  }
  'PAGPASTA' = {
    param($g)
    $g.FillPolygon((Pincel $LARANJA), [Drawing.PointF[]]@((New-Object Drawing.PointF 2,8),(New-Object Drawing.PointF 12,8),(New-Object Drawing.PointF 15,11),(New-Object Drawing.PointF 30,11),(New-Object Drawing.PointF 30,27),(New-Object Drawing.PointF 2,27)))
    $g.FillRectangle((Pincel ([Drawing.Color]::FromArgb(255, 245, 176, 65))), 2, 14, 28, 13)
    $g.DrawRectangle((Caneta $AZUL 1.2), 2, 14, 28, 13)
  }
  'PAGFLUXO' = {
    param($g)
    $g.FillRectangle((Pincel $AZUL2), 2, 3, 11, 7); $g.FillRectangle((Pincel $AZUL2), 19, 13, 11, 7); $g.FillRectangle((Pincel $VERDE), 2, 23, 11, 7)
    $c = Caneta $AZUL 2; $g.DrawLine($c, 7.5, 10, 7.5, 16.5); $g.DrawLine($c, 7.5, 16.5, 19, 16.5); $g.DrawLine($c, 24.5, 20, 24.5, 26.5); $g.DrawLine($c, 24.5, 26.5, 13, 26.5)
  }
}

foreach ($k in $desenhos.Keys) {
  foreach ($tam in 32, 16) {
    $bmp = New-Object Drawing.Bitmap($tam, $tam, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'; $g.Clear([Drawing.Color]::Transparent)
    $g.ScaleTransform($tam / 32.0, $tam / 32.0)
    & $desenhos[$k] $g
    $g.Dispose()
    $bmp.Save((Join-Path $dir "$($k)_$tam.png"), [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
  }
}
"ícones: $($desenhos.Count) comandos x 2 tamanhos em $dir"
