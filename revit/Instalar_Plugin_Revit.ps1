# Instala o RVT RM 1.1 no Revit 2025 (aba "RVT RM 1.1": Guarda-corpo, Caldeiraria, Escadas, Integração AS, Ajuda).
# 29/10/2026 (ensaio de interface, item 4): o <Name> do manifesto é "RVT RM 1.1". O Revit põe esse nome na frente do título de
# toda janela (TaskDialog) do plugin; com "BIM Engineering Suite - Guarda-corpo" saía "BIM Engineering Suite - Guarda-corpo - RVT RM 1.1 - Atualizar chapas".
# O código dá só o comando (Mensagens.Titulo) e a janela sai "RVT RM 1.1 - Atualizar chapas". Não mude um sem o outro.
# Copia a DLL e a família para %APPDATA%\Autodesk\Revit\Addins\2025\PAG_Gold e cria o manifesto PAG_RevitTools.addin.
# Feche o Revit antes (ou reinicie depois) - o Revit só lê os plugins ao abrir.
param([string]$FonteAssembly = (Join-Path $PSScriptRoot 'bin\PAG_RevitTools.dll'))
$ErrorActionPreference = 'Stop'
if (Get-Process -Name Revit -ErrorAction SilentlyContinue) { throw 'Feche todas as sessões do Revit antes de instalar. Nada foi alterado.' }
$orig = $PSScriptRoot
$source = [IO.Path]::GetFullPath($FonteAssembly)
if (!(Test-Path -LiteralPath $source)) { throw 'Compile primeiro com build.ps1 no PowerShell 7.' }
$addins = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2025'
$dest = Join-Path $addins 'PAG_Gold'
New-Item -ItemType Directory -Force $dest | Out-Null
$backup = Join-Path $orig ('instalacao_backup\' + [DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff'))
New-Item -ItemType Directory -Force $backup | Out-Null
foreach ($anterior in @((Join-Path $dest 'PAG_RevitTools.dll'), (Join-Path $dest 'PAG_Revit.raiz.txt'), (Join-Path $addins 'PAG_RevitTools.addin'))) {
    if (Test-Path -LiteralPath $anterior) { Copy-Item -LiteralPath $anterior -Destination $backup }
}
Copy-Item -LiteralPath $source -Destination (Join-Path $dest 'PAG_RevitTools.dll') -Force
if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath (Join-Path $dest 'PAG_RevitTools.dll')).Hash) { throw 'Falha ao verificar a DLL instalada. Backup preservado.' }
# caminho da pasta Plugins\PAG_Revit (famílias, planos) nesta máquina - o plugin lê daqui (23/10/2026)
Set-Content -LiteralPath (Join-Path $dest 'PAG_Revit.raiz.txt') -Value $orig -Encoding UTF8
$rfa = Join-Path $orig 'Familias\PAG_Guarda-corpo_Painel.rfa'
if (Test-Path -LiteralPath $rfa) { Copy-Item -LiteralPath $rfa -Destination $dest -Force }
$assemblyXml = [Security.SecurityElement]::Escape((Join-Path $dest 'PAG_RevitTools.dll'))
$man = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>RVT RM 1.1</Name>
    <Assembly>$assemblyXml</Assembly>
    <AddInId>5B0C2E7A-3F4D-4C6B-9A21-7D2F8E1C0A55</AddInId>
    <FullClassName>PAGold.RevitTools.App</FullClassName>
    <VendorId>PAGOLD</VendorId>
    <VendorDescription>BIM Engineering Suite</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
Set-Content -LiteralPath (Join-Path $addins 'PAG_RevitTools.addin') -Value $man -Encoding UTF8
Write-Host "Plugin instalado em $dest"
# 29/10/2026 (ensaio, item 9): o painel Detalhamento fica oculto pela própria faixa do RVT RM (RmFaixa + Mensagens.PaineisOcultos),
# mesmo com o manifesto PAG_Detalhamento.addin de instalações antigas. Este instalador não apaga nem mexe nesse manifesto.
if (Test-Path -LiteralPath (Join-Path $addins 'PAG_Detalhamento.addin')) {
    Write-Host "Aviso: PAG_Detalhamento.addin continua instalado em $addins. O painel Detalhamento fica oculto na aba RVT RM 1.1, mas a DLL dele ainda carrega. Para não carregá-la, tire o manifesto da pasta (com o Revit fechado)."
}
Write-Host "Abra (ou reinicie) o Revit 2025: aba 'RVT RM 1.1'. Na 1a vez o Revit pergunta se carrega o plugin: escolha 'Sempre carregar'."
