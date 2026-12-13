# Funções do Instalar_RMV1.ps1 (06/11/2026), separadas para o teste offline (Testes/Plugins/AS_RM/tests/test-instalador-pendente.ps1).
# PowerShell 7. Nada aqui fala com o AutoCAD: os processos só são LIDOS (linha de comando e lista de módulos carregados).
#
# Layout do pacote desde 06/11/2026 (uma pasta por versão, para instalar com o Advance Steel aberto sem tocar no que ele usa):
#   RMV1.bundle\PackageContents.xml          Platform="ADVS" (só o Advance Steel carrega; o Plant 3D e o AutoCAD não)
#   RMV1.bundle\Contents\<versão>\           RMV1_x_x_x_<hash12>.dll + Legacy\ Flow\ scripts\ mcp\ dependencias.json compilacao.json
#   RMV1.bundle\Contents\runtime\            Python/Node privados (comuns às versões; dependencias.json aponta para cá)
#   RMV1.bundle\Contents\mcp\rmv1_mcp.py     cópia de caminho fixo para o registro do MCP
# <versão> = nome da DLL sem extensão + "_" + 8 hex do conteúdo da pasta (scripts mudam sem a DLL mudar: pasta nova, nunca a em uso).
# O plugin acha tudo pela pasta da própria DLL (Runtime.Home, Painel.Obra.Raiz, EmissionHost, FlowStore.Root): nada no C# muda.

$script:RMV1ProductCode = '{1E3DDA42-59F4-414F-BD67-740490B81148}'
# Plataforma do autoloader para o Advance Steel 2027 (tabela do AcAutoLoader.crx: "ADVS" = "AutoCAD Advance Steel", ao lado de
# "Plant3D" = "AutoCAD Plant 3D"). Antes era "AutoCAD*": o Plant 3D e o AutoCAD também carregavam (e travavam) a DLL.
$script:RMV1Plataforma = 'ADVS'

function New-RMV1PackageXml([string]$Versao, [string]$ModuloRel) {
  @"
<?xml version="1.0" encoding="utf-8"?>
<ApplicationPackage SchemaVersion="1.0" AutodeskProduct="AutoCAD" ProductType="Application" Name="R.M.V1" Description="R.M.V1 - detalhamento, materiais e emissão por perfil/API" Author="R.M.V1" AppVersion="$Versao" ProductCode="$($script:RMV1ProductCode)" UpgradeCode="{54845336-867A-4BBC-A829-434158080C59}">
 <CompanyDetails Name="R.M.V1" />
 <Components>
  <RuntimeRequirements OS="Win64" Platform="$($script:RMV1Plataforma)" SeriesMin="R26.0" SeriesMax="R26.9" />
  <ComponentEntry AppName="RMV1" ModuleName="./Contents/$ModuloRel" LoadOnAutoCADStartup="True" AppDescription="R.M.V1 - prévia de integração API/MCP" />
 </Components>
</ApplicationPackage>
"@
}

function Read-RMV1Package([string]$Bundle) {
  $f = Join-Path $Bundle 'PackageContents.xml'
  if (-not (Test-Path -LiteralPath $f)) { return $null }
  try { [xml]$x = Get-Content -LiteralPath $f -Raw } catch { return $null }
  [pscustomobject]@{
    ProductCode = [string]$x.ApplicationPackage.ProductCode; Versao = [string]$x.ApplicationPackage.AppVersion
    Plataforma = [string]$x.ApplicationPackage.Components.RuntimeRequirements.Platform
    Modulo = ([string]$x.ApplicationPackage.Components.ComponentEntry.ModuleName) -replace '^\./Contents/', ''
  }
}

# hash do conteúdo de uma pasta de versão (caminho relativo + SHA-256 de cada arquivo, ordem ordinal; compilacao.json fora: tem a hora)
function Get-RMV1HashPasta([string]$Pasta) {
  $l = [Collections.Generic.List[string]]::new()
  foreach ($f in Get-ChildItem -LiteralPath $Pasta -Recurse -File) {
    $rel = [IO.Path]::GetRelativePath($Pasta, $f.FullName).Replace('/', '\')
    if ($rel -eq 'compilacao.json') { continue }
    $l.Add($rel.ToUpperInvariant() + '|' + (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash)
  }
  $a = $l.ToArray(); [Array]::Sort($a, [StringComparer]::Ordinal)
  $sha = [Security.Cryptography.SHA256]::Create()
  try { [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($a -join "`n")))).Replace('-', '') } finally { $sha.Dispose() }
}

# Processos do Windows com o que interessa para saber quem usa o pacote: exe, linha de comando e, no acad.exe, os módulos carregados
# (a DLL .NET do plugin aparece na lista de módulos com o caminho). Módulos ilegíveis = $null (conta como "em uso").
function Get-RMV1Processos {
  @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | ForEach-Object {
      $mods = @()
      if ($_.Name -ieq 'acad.exe') {
        try { $mods = @((Get-Process -Id $_.ProcessId -ErrorAction Stop).Modules | ForEach-Object { [string]$_.FileName }) } catch { $mods = $null }
      }
      [pscustomobject]@{ Pid = [int]$_.ProcessId; Nome = [string]$_.Name; Exe = [string]$_.ExecutablePath; Linha = [string]$_.CommandLine; Modulos = $mods }
    })
}

# Quem usa arquivos de dentro do pacote: [{Pid; Nome; Motivo; Caminhos}]. Caminhos = os arquivos do pacote em uso (para a limpeza
# saber qual versão ainda está carregada). acad.exe com módulos ilegíveis conta como "em uso" com Caminhos = $null (pacote inteiro).
function Get-RMV1UsoDoPacote([string]$Bundle, [object[]]$Processos = (Get-RMV1Processos)) {
  $raiz = [IO.Path]::GetFullPath($Bundle).TrimEnd('\') + '\'
  $dentro = { param($p) $p -and ([string]$p).Replace('/', '\').StartsWith($raiz, [StringComparison]::OrdinalIgnoreCase) }
  @(foreach ($p in @($Processos | Where-Object { $_ -and $_.Pid -ne $PID })) {
      $cam = @()
      if ($null -eq $p.Modulos -and $p.Nome -ieq 'acad.exe') { [pscustomobject]@{ Pid = $p.Pid; Nome = $p.Nome; Motivo = 'módulos do processo não puderam ser lidos'; Caminhos = $null; SoMcp = $false }; continue }
      $cam += @($p.Modulos | Where-Object { & $dentro $_ })
      if (& $dentro $p.Exe) { $cam += $p.Exe }
      if ($p.Linha -and $p.Linha.IndexOf($raiz.TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase) -ge 0) {
        $cam += @([regex]::Matches($p.Linha, '[A-Za-z]:\\[^"<>|*?]+') | ForEach-Object { $_.Value.Trim() } | Where-Object { & $dentro $_ })
        if (-not $cam.Count) { $cam += $raiz }
      }
      # SoMcp: só o servidor MCP (python do runtime rodando Contents\mcp\rmv1_mcp.py, de alguma sessão do Claude) - não impede instalar
      # (como antes de 06/11/2026); a sessão do Claude reabre o MCP depois
      # 2.0 (07/11/2026): o servidor MCP do AS RM 2.0 (asrm_mcp.py) também só lê arquivos: não impede instalar
      $soMcp = -not @($p.Modulos | Where-Object { & $dentro $_ }).Count -and $p.Linha -match 'rmv1_mcp\.py|asrm_mcp\.py'
      if ($cam.Count) { [pscustomobject]@{ Pid = $p.Pid; Nome = $p.Nome; Motivo = $(if ($soMcp) { 'servidor MCP' } else { 'usa arquivos do pacote' }); Caminhos = @($cam | Select-Object -Unique); SoMcp = $soMcp } }
    })
}

function Format-RMV1Uso($Uso) { (@($Uso) | ForEach-Object { "$($_.Nome) PID $($_.Pid)" }) -join ', ' }

# Copia uma pasta conferindo o SHA-256 de cada arquivo; destino não pode existir
function Copy-RMV1Pasta([string]$Origem, [string]$Destino) {
  if (Test-Path -LiteralPath $Destino) { throw "Destino já existe: $Destino" }
  foreach ($f in Get-ChildItem -LiteralPath $Origem -Recurse -File) {
    $alvo = Join-Path $Destino ([IO.Path]::GetRelativePath($Origem, $f.FullName))
    [void][IO.Directory]::CreateDirectory((Split-Path $alvo))
    Copy-Item -LiteralPath $f.FullName -Destination $alvo
    if ((Get-FileHash -LiteralPath $alvo).Hash -ne (Get-FileHash -LiteralPath $f.FullName).Hash) { throw "Cópia divergente: $alvo" }
  }
}

# INSTALAÇÃO PENDENTE (Advance Steel aberto): só ACRESCENTA a pasta da versão nova e troca o PackageContents.xml; não move nem
# apaga nada que um processo aberto usa (a DLL carregada fica no lugar: a ponte de API dela continua achando o próprio arquivo -
# antes, arquivar o pacote com o AS aberto quebrava a ponte, Runtime.Hash do próprio assembly, até reiniciar). O AS aberto e o
# job em andamento seguem com a versão velha (DLL e scripts dela); o próximo AS a abrir carrega a nova.
# Pacote = RMV1.bundle preparado (Contents\<versão>, Contents\mcp; SEM Contents\runtime: runtime diferente exige -Instalar).
function Install-RMV1Pendente([string]$Pacote, [string]$Destino, [string]$Backup) {
  $inst = Read-RMV1Package $Destino
  if (-not $inst -or $inst.ProductCode -ne $script:RMV1ProductCode) { throw 'Instalação pendente só sobre um R.M.V1 já instalado; use -Instalar com os Advance Steel fechados.' }
  $novo = Read-RMV1Package $Pacote
  if (-not $novo) { throw 'Pacote sem PackageContents.xml.' }
  if (Test-Path -LiteralPath (Join-Path $Pacote 'Contents\runtime')) { throw 'O runtime privado (Python/Node) mudou: não dá para trocar com o Advance Steel aberto. Feche os Advance Steel e use -Instalar.' }
  $pasta = ($novo.Modulo -split '/')[0]
  if ($novo.Modulo -notmatch '^[^/]+/RMV1_\d+_\d+_\d+_[A-F0-9]{12}\.dll$') { throw "Módulo do pacote fora do layout por versão: $($novo.Modulo)" }
  $origem = Join-Path $Pacote ('Contents\' + $pasta); $alvo = Join-Path $Destino ('Contents\' + $pasta)
  $estado = 'copiada'
  if (Test-Path -LiteralPath $alvo) {
    if ((Get-RMV1HashPasta $alvo) -ne (Get-RMV1HashPasta $origem)) { throw "A pasta $pasta já existe no pacote instalado com outro conteúdo; preservada (use -Instalar com os Advance Steel fechados)." }
    $estado = 'já estava'
  }
  else {
    $tmp = $alvo + '.novo-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    try { Copy-RMV1Pasta $origem $tmp; Move-Item -LiteralPath $tmp -Destination $alvo }
    catch { if (Test-Path -LiteralPath $tmp) { Move-Item -LiteralPath $tmp -Destination (Join-Path $Backup ('pendente-parcial-' + $pasta)) -ErrorAction SilentlyContinue }; throw }
  }
  # PackageContents.xml: o antigo vai para o backup; o novo entra pela troca atômica do arquivo
  [void][IO.Directory]::CreateDirectory($Backup)
  $xmlAlvo = Join-Path $Destino 'PackageContents.xml'
  Copy-Item -LiteralPath $xmlAlvo -Destination (Join-Path $Backup 'PackageContents.anterior.xml') -Force
  $tmpX = $xmlAlvo + '.novo'
  Copy-Item -LiteralPath (Join-Path $Pacote 'PackageContents.xml') -Destination $tmpX -Force
  [IO.File]::Move($tmpX, $xmlAlvo, $true)   # MoveFileEx com substituição: o arquivo nunca fica pela metade
  $mcpN = Join-Path $Pacote 'Contents\mcp\rmv1_mcp.py'; $mcpI = Join-Path $Destino 'Contents\mcp\rmv1_mcp.py'
  $mcpPendente = (Test-Path -LiteralPath $mcpN) -and (-not (Test-Path -LiteralPath $mcpI) -or (Get-FileHash -LiteralPath $mcpN).Hash -ne (Get-FileHash -LiteralPath $mcpI).Hash)
  Sync-ASRM2Mcp (Join-Path $Pacote 'Contents\mcp') (Join-Path $Destino 'Contents\mcp')
  [pscustomobject]@{ Pasta = $pasta; Modulo = $novo.Modulo; Estado = $estado; ModuloAnterior = $inst.Modulo; PlataformaAnterior = $inst.Plataforma; McpPendente = $mcpPendente }
}

# Volta os registros de carga do backup (carga-anterior-*.json do Atualizar_Carga_RMV1.ps1): LOADER antigo nos atualizados e a chave
# inteira (com todos os valores) nos removidos (AutoCAD/Plant 3D). Só chaves ...\AutoCAD\R26.0\<produto>\Applications\RMV1.
function Restore-RMV1Registro([string]$Backup) {
  foreach ($receipt in Get-ChildItem -LiteralPath $Backup -Filter 'carga-anterior-*.json' -ErrorAction SilentlyContinue) {
    foreach ($record in @(Get-Content -LiteralPath $receipt.FullName -Raw | ConvertFrom-Json)) {
      if ($record.key -notlike '*\AutoCAD\R26.0\*\Applications\RMV1') { continue }
      if ($record.acao -eq 'remover') {
        if (-not (Test-Path -LiteralPath $record.key)) { [void](New-Item -Path $record.key -Force) }
        foreach ($v in @($record.values)) { if ($v.name) { [void](New-ItemProperty -LiteralPath $record.key -Name $v.name -Value $v.value -PropertyType $v.kind -Force) } }
      }
      else { Set-ItemProperty -LiteralPath $record.key -Name LOADER -Value $record.oldLoader }
    }
  }
}

# LIMPEZA: move para o backup (nunca apaga) o que sobrou de versões anteriores em Contents (DLL e pastas do layout antigo, pastas de
# versão velhas), menos o que algum processo ainda usa; e atualiza a cópia de caminho fixo do MCP com a da versão atual.
function Move-RMV1Antigas([string]$Destino, [string]$Backup, [object[]]$Uso = @()) {
  $inst = Read-RMV1Package $Destino
  if (-not $inst -or $inst.ProductCode -ne $script:RMV1ProductCode) { throw 'Pacote instalado não é o R.M.V1.' }
  $c = Join-Path $Destino 'Contents'
  $atual = ($inst.Modulo -split '/')[0]
  if ($inst.Modulo -notmatch '/') { return [pscustomobject]@{ Movidos = @(); EmUso = @(); Mantidos = @(); Mcp = $false; Nota = 'pacote instalado no layout antigo (sem pasta por versão): nada a limpar' } }
  $todoEmUso = @($Uso | Where-Object { $null -eq $_.Caminhos })
  $caminhos = @($Uso | ForEach-Object { $_.Caminhos } | Where-Object { $_ } | ForEach-Object { [IO.Path]::GetFullPath($_) })
  $movidos = @(); $emUso = @()
  [void][IO.Directory]::CreateDirectory($Backup)
  foreach ($it in Get-ChildItem -LiteralPath $c -Force) {
    if ($it.Name -in 'runtime', 'mcp', $atual) { continue }
    $p = $it.FullName.TrimEnd('\')
    $usado = $todoEmUso.Count -or @($caminhos | Where-Object { $_.Equals($p, [StringComparison]::OrdinalIgnoreCase) -or $_.StartsWith($p + '\', [StringComparison]::OrdinalIgnoreCase) }).Count
    # layout antigo: a DLL carregada usa os scripts que estão AO LADO dela (Legacy, Flow, scripts, dependencias.json...)
    if (-not $usado -and $it.Name -notmatch '^RMV1_\d+_\d+_\d+_[A-F0-9]{12}_[A-F0-9]{8}$') {
      $usado = @($caminhos | Where-Object { (Split-Path $_) -ieq $c -and (Split-Path $_ -Leaf) -match '^RMV1.*\.dll$' }).Count -gt 0
    }
    if ($usado) { $emUso += $it.Name; continue }
    $destinoB = Join-Path $Backup ('antigas\' + $it.Name)
    [void][IO.Directory]::CreateDirectory((Split-Path $destinoB))
    Move-Item -LiteralPath $it.FullName -Destination $destinoB
    $movidos += $it.Name
  }
  # a cópia fixa do MCP só muda quando nenhuma versão antiga está mais em uso (MCP novo x ponte de API velha: não arriscar)
  $mcp = $false
  $mcpV = Join-Path $c ($atual + '\mcp\rmv1_mcp.py'); $mcpI = Join-Path $c 'mcp\rmv1_mcp.py'
  if (-not $emUso.Count -and -not $todoEmUso.Count -and (Test-Path -LiteralPath $mcpV) -and (-not (Test-Path -LiteralPath $mcpI) -or (Get-FileHash -LiteralPath $mcpV).Hash -ne (Get-FileHash -LiteralPath $mcpI).Hash)) {
    [void][IO.Directory]::CreateDirectory((Split-Path $mcpI))
    if (Test-Path -LiteralPath $mcpI) { Copy-Item -LiteralPath $mcpI -Destination (Join-Path $Backup 'rmv1_mcp.anterior.py') -Force }
    Copy-Item -LiteralPath $mcpV -Destination $mcpI -Force; $mcp = $true
  }
  Sync-ASRM2Mcp (Join-Path $c ($atual + '\mcp')) (Join-Path $c 'mcp')
  [pscustomobject]@{ Movidos = $movidos; EmUso = $emUso; Mcp = $mcp; Nota = '' }
}

# 2.0 (07/11/2026): servidor MCP do AS RM 2.0 no caminho fixo Contents\mcp (o registro do Claude Code aponta para ele). O servidor
# confere o protocolo com o plugin a cada pedido, então trocar o arquivo com um AS aberto não mistura versões em silêncio.
function Sync-ASRM2Mcp([string]$Origem, [string]$Destino) {
  if (-not (Test-Path -LiteralPath (Join-Path $Origem 'asrm_mcp.py'))) { return }
  [void][IO.Directory]::CreateDirectory((Join-Path $Destino 'conhecimento'))
  foreach ($n in 'asrm_mcp.py', 'ferramentas.json') { Copy-Item -LiteralPath (Join-Path $Origem $n) -Destination $Destino -Force }
  if (Test-Path -LiteralPath (Join-Path $Origem 'conhecimento')) { Copy-Item -Path (Join-Path $Origem 'conhecimento\*.md') -Destination (Join-Path $Destino 'conhecimento') -Force }
}
