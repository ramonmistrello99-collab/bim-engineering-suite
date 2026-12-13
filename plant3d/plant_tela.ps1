<#
  Captura a imagem da janela de UM Plant 3D (pelo PID), mesmo atrás de outras janelas (PrintWindow): não mexe na tela.
  Uso: plant_tela.ps1 -ProcessoId 12345 -Saida C:\...\tela.png [-SoLinhaDeComando]
#>
param([Parameter(Mandatory)][int]$ProcessoId, [Parameter(Mandatory)][string]$Saida, [switch]$SoLinhaDeComando)
Add-Type -AssemblyName System.Drawing
if (-not ('PlantTela' -as [type])) {
  Add-Type 'using System; using System.Runtime.InteropServices; public class PlantTela { [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f); [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r); public struct R { public int L, T, Rr, B; } }'
}
[PlantTela]::SetProcessDPIAware() | Out-Null
$h = (Get-Process -Id $ProcessoId).MainWindowHandle
$r = New-Object PlantTela+R; [PlantTela]::GetWindowRect($h, [ref]$r) | Out-Null
$w = [Math]::Max(800, $r.Rr - $r.L); $ht = [Math]::Max(600, $r.B - $r.T)
$bmp = New-Object Drawing.Bitmap $w, $ht; $g = [Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc(); [PlantTela]::PrintWindow($h, $hdc, 2) | Out-Null; $g.ReleaseHdc($hdc)
if ($SoLinhaDeComando) { $bmp.Clone((New-Object Drawing.Rectangle(0, ($ht - 270), [Math]::Min($w, 1600), 175)), $bmp.PixelFormat).Save($Saida) }
else { (New-Object Drawing.Bitmap -ArgumentList $bmp, ([int]($w / 2)), ([int]($ht / 2))).Save($Saida) }
