<#
  Manda um comando para UM Plant 3D específico, escolhido pelo PID (WM_COPYDATA na janela principal desse processo).
  Seguro com vários AutoCAD/Plant/Advance Steel abertos ao mesmo tempo (não usa COM GetActiveObject, que pega qualquer um).
  Uso:  plant_cmd.ps1 -ProcessoId 12345 -Comando '_PAGNOVODESENHO PRJ0001-AR_COMPRIMIDO'
        (o comando vai como se fosse digitado; o script acrescenta o Enter no fim)
  Confere antes: o processo é acad.exe com /product PLNT3D; se não for, não manda nada.
#>
param([Parameter(Mandatory)][int]$ProcessoId, [Parameter(Mandatory)][AllowEmptyString()][string]$Comando, [switch]$SemEnter)
$ErrorActionPreference = 'Stop'
$p = Get-CimInstance Win32_Process -Filter "ProcessId=$ProcessoId"
if (-not $p -or $p.Name -ne 'acad.exe' -or $p.CommandLine -notmatch 'PLNT3D') { throw "PID $ProcessoId não é um Plant 3D (acad.exe /product PLNT3D). Nada enviado." }
$h = (Get-Process -Id $ProcessoId).MainWindowHandle
if ($h -eq [IntPtr]::Zero) { throw "PID $ProcessoId sem janela principal ainda. Nada enviado." }
if (-not ('PlantCmd' -as [type])) {
Add-Type @"
using System; using System.Runtime.InteropServices;
public class PlantCmd {
  [StructLayout(LayoutKind.Sequential)] public struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, ref COPYDATASTRUCT l, uint f, uint t, out IntPtr r);
  public static bool Send(IntPtr h, string s) {
    var data = Marshal.StringToHGlobalUni(s);
    try { var cds = new COPYDATASTRUCT { dwData = (IntPtr)1, cbData = (s.Length + 1) * 2, lpData = data }; IntPtr r;
          return SendMessageTimeout(h, 0x004A, IntPtr.Zero, ref cds, 0x0002, 10000, out r) != IntPtr.Zero; }
    finally { Marshal.FreeHGlobal(data); } } }
"@
}
# a janela recusa enquanto termina outro comando/diálogo: tenta de novo algumas vezes
$ok = $false
for ($i = 0; $i -lt 8 -and -not $ok; $i++) { $ok = [PlantCmd]::Send($h, $(if ($SemEnter) { $Comando } else { $Comando + "`n" })); if (-not $ok) { Start-Sleep -Seconds 2 } }
"PID $ProcessoId <- '$Comando' : " + $(if ($ok) { 'enviado' } else { 'FALHOU (janela ocupada?)' })
