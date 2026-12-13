<#
  Gera isométricos de produção (Create Production Iso) SEM MOUSE, num Plant 3D escolhido pelo PID.
  Ensaiado 06/11/2026 (PRJ0001): no diálogo WPF do Plant, marcar caixa pela automação (TogglePattern) só muda a tela — o
  Plant não registra. O que funciona: foco no item (UIA SetFocus) + tecla Espaço/setas mandadas por PostMessage SÓ para a
  janela do diálogo (precisa estar ativa; vem para a frente por alguns segundos, sem mexer no mouse).
  A versão de linha de comando (-PLANTPRODUCTIONISO) tem as opções trocadas no Plant 2027 e não escolhe o estilo.

  Uso: gerar_isos_teclado.ps1 -ProcessoId 21760 -Linhas 700-ARS-002,700-ARS-003 -Estilo Final_A3 [-SemSobrescrever]
  Confere antes do Create: só as linhas pedidas marcadas, estilo certo, Create habilitado. Se algo não bater, cancela.
#>
param(
  [Parameter(Mandatory)][int]$ProcessoId,
  [Parameter(Mandatory)][string[]]$Linhas,
  [Parameter(Mandatory)][string]$Estilo,
  [switch]$SemSobrescrever
)
$ErrorActionPreference = 'Stop'
# com powershell -File as linhas chegam numa string só: "700-ARS-002,700-ARS-003"
$Linhas = @($Linhas | ForEach-Object { $_ -split '[,;\s]+' } | Where-Object { $_ })
$aqui = Split-Path -Parent $MyInvocation.MyCommand.Path
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
if (-not ('PagIsoTecla' -as [type])) {
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices;
public class PagIsoTecla {
  public delegate bool EP(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EP f, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern void keybd_event(byte k, byte s, uint f, UIntPtr e);
  public static IntPtr Top(uint pid, string title) { IntPtr r = IntPtr.Zero; EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); var t = new StringBuilder(256); GetWindowText(h, t, 256); if (p == pid && IsWindowVisible(h) && t.ToString() == title) { r = h; return false; } return true; }, IntPtr.Zero); return r; } }
"@
}
$TITULO = 'Create Production Iso'
$dh = [PagIsoTecla]::Top($ProcessoId, $TITULO)
if ($dh -eq [IntPtr]::Zero) {
  & (Join-Path $aqui 'plant_cmd.ps1') -ProcessoId $ProcessoId -Comando '_PLANTPRODUCTIONISO' | Out-Null
  for ($i = 0; $i -lt 20 -and $dh -eq [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 700; $dh = [PagIsoTecla]::Top($ProcessoId, $TITULO) }
}
if ($dh -eq [IntPtr]::Zero) { throw "diálogo '$TITULO' não abriu no PID $ProcessoId" }
function Frente { if ([PagIsoTecla]::GetForegroundWindow() -ne $dh) { [PagIsoTecla]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero); [PagIsoTecla]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero); [PagIsoTecla]::SetForegroundWindow($dh) | Out-Null; Start-Sleep -Milliseconds 600 } }
function Tecla($vk, $sc) { [PagIsoTecla]::PostMessage($dh, 0x0100, [IntPtr]$vk, [IntPtr]([int64](1 -bor ($sc -shl 16)))) | Out-Null; Start-Sleep -Milliseconds 120; [PagIsoTecla]::PostMessage($dh, 0x0101, [IntPtr]$vk, [IntPtr]([int64](0xC0000001 -bor ($sc -shl 16)))) | Out-Null; Start-Sleep -Milliseconds 450 }
$w = [System.Windows.Automation.AutomationElement]::FromHandle($dh)
function Todos { $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition) }
function Estado($el) { $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState }
# foco com novas tentativas: o item pode estar fora da área visível da lista (rola com ScrollItem) ou o diálogo ainda montando
function Foco($el) {
  for ($t = 0; $t -lt 5; $t++) {
    try { try { $el.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch {}
          Frente; $el.SetFocus(); Start-Sleep -Milliseconds 350; return $true } catch { Start-Sleep -Milliseconds 700 } }
  return $false }
Frente
# o diálogo abre vazio e só depois carrega as linhas e o combo de estilos (06/11: ler cedo demais = 0 linhas / combo nulo)
$itens = @(); $nAnt = -1
for ($i = 0; $i -lt 40; $i++) {
  $itens = @(Todos | Where-Object { $_.Current.ControlType.ProgrammaticName -eq 'ControlType.ListItem' })
  $temCombo = @(Todos | Where-Object { $_.Current.AutomationId -eq 'comboBox_IsoType' }).Count -gt 0
  if ($itens.Count -gt 0 -and $temCombo -and $itens.Count -eq $nAnt) { break }   # carregado e estável em duas leituras
  $nAnt = $itens.Count; Start-Sleep -Milliseconds 750
}
if ($itens.Count -eq 0) { throw "o diálogo '$TITULO' não carregou a lista de linhas" }
# 1) linhas: o CheckBox está dentro do ListItem; Espaço com foco no ListItem alterna (e o Plant registra)
foreach ($li in $itens) {
  $cb = $li.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::CheckBox)))
  if (-not $cb) { continue }
  $quer = if ($Linhas -contains $cb.Current.Name) { 'On' } else { 'Off' }
  if ((Estado $cb) -ne $quer) {
    if (-not (Foco $li)) { throw "não consegui focar a linha $($cb.Current.Name)" }
    # 06/11/2026: com o foco fora do item, o Espaço caiu no botão Create e gerou isos com o estilo errado.
    # Só aperta Espaço se o foco está MESMO no item da linha (ou no CheckBox dele).
    $foc = [System.Windows.Automation.AutomationElement]::FocusedElement
    $rid = { param($e) try { ($e.GetRuntimeId() -join '.') } catch { '' } }
    if (-not $foc -or ((& $rid $foc) -ne (& $rid $li) -and (& $rid $foc) -ne (& $rid $cb))) {
      $cancel = @(Todos | Where-Object { $_.Current.AutomationId -eq 'm_buttonCancel' })[0]
      if ($cancel) { $cancel.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
      throw "foco não está na linha $($cb.Current.Name) (está em '$(try { $foc.Current.Name } catch { '?' })'): diálogo cancelado, nada gerado"
    }
    Tecla 0x20 0x39
  }
}
# 2) estilo: foco no combo e setas (para baixo, depois para cima) até o nome pedido
$combo = @(Todos | Where-Object { $_.Current.AutomationId -eq 'comboBox_IsoType' })[0]
function EstiloAtual { (($combo.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()) | ForEach-Object { $_.Current.Name }) -join ',' }
foreach ($dir in @(@(0x28, 0x50), @(0x26, 0x48))) {
  for ($n = 0; $n -lt 15 -and (EstiloAtual) -ne $Estilo; $n++) { [void](Foco $combo); Tecla $dir[0] $dir[1] }
}
# 3) sobrescrever
$ow = @(Todos | Where-Object { $_.Current.AutomationId -eq 'checkBox_OverwriteExisting' })[0]
$querOw = if ($SemSobrescrever) { 'Off' } else { 'On' }
for ($n = 0; $n -lt 3 -and (Estado $ow) -ne $querOw; $n++) { [void](Foco $ow); Tecla 0x20 0x39 }
# 4) conferência e Create
Start-Sleep -Milliseconds 600
$marcadas = @(Todos | Where-Object { $_.Current.ControlType.ProgrammaticName -eq 'ControlType.CheckBox' -and $_.Current.AutomationId -ne 'checkBox_OverwriteExisting' -and (Estado $_) -eq 'On' } | ForEach-Object { $_.Current.Name } | Sort-Object)
$create = @(Todos | Where-Object { $_.Current.AutomationId -eq 'm_buttonCreate' })[0]
$okLinhas = (($marcadas -join ',') -eq (($Linhas | Sort-Object) -join ','))
"linhas marcadas: $($marcadas -join ', ') | estilo: $(EstiloAtual) | sobrescrever: $(Estado $ow) | Create habilitado: $($create.Current.IsEnabled)"
if (-not $okLinhas -or (EstiloAtual) -ne $Estilo -or -not $create.Current.IsEnabled) {
  $cancel = @(Todos | Where-Object { $_.Current.AutomationId -eq 'm_buttonCancel' })[0]
  $cancel.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  throw 'seleção não confere: diálogo cancelado, nada gerado'
}
$create.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
'Create acionado (a geração roda em segundo plano no Plant; ver Isometric\<estilo>\IsoCreationLog.txt)'
