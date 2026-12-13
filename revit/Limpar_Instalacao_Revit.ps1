# Limpa a pasta instalada do RVT RM 1.1: backups e DLLs antigas que nenhum .addin usa.
# 26/10/2026 (revisão 1.1.1): por padrão NÃO apaga nada - só lista (backup é prova de rollback; mesma regra do instalador
# do AS RM desde 26/10). Para mandar para a Lixeira, rode manualmente com -Apagar depois de conferir a versão instalada.
param([string]$Ano='2025',[switch]$Apagar)
Add-Type -AssemblyName Microsoft.VisualBasic
$addins=Join-Path $env:APPDATA "Autodesk\Revit\Addins\$Ano"; $pasta=Join-Path $addins 'PAG_Gold'
if(!(Test-Path -LiteralPath $pasta)){return}
$usadas=@(Get-ChildItem -LiteralPath $addins -Filter '*.addin'|ForEach-Object{([xml](Get-Content -Raw -LiteralPath $_.FullName)).RevitAddIns.AddIn.Assembly}|ForEach-Object{[IO.Path]::GetFileName($_)})
$alvos=@(Get-ChildItem -LiteralPath $pasta -Directory -Filter 'backup*')+@(Get-ChildItem -LiteralPath $pasta -File -Filter '*.dll'|Where-Object{$usadas -notcontains $_.Name})
if(!$Apagar){"RVT RM: $($alvos.Count) backup(s)/DLL(s) antiga(s) preservados em $pasta (nada apagado). Para liberar espaço, confira a versão instalada e rode Limpar_Instalacao_Revit.ps1 -Apagar.";return}
$n=0
foreach($a in $alvos){try{if($a.PSIsContainer){[Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory($a.FullName,'OnlyErrorDialogs','SendToRecycleBin')}else{[Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($a.FullName,'OnlyErrorDialogs','SendToRecycleBin')};$n++}catch{}}
"RVT RM: $n backup(s)/DLL(s) antiga(s) enviados para a Lixeira (pedido explícito -Apagar)."