param([Parameter(Mandatory)][string]$InstalledRoot,[Parameter(Mandatory)][string]$Module,[Parameter(Mandatory)][string]$BackupFolder,[string]$Pasta='',
 [string]$Registro='HKCU:\Software\Autodesk\AutoCAD\R26.0',[string]$RegistroProdutos='HKLM:\SOFTWARE\Autodesk\AutoCAD\R26.0')
$ErrorActionPreference='Stop'
$installed=[IO.Path]::GetFullPath($InstalledRoot)
if([IO.Path]::GetFileName($installed)-ne'RMV1.bundle'-or$Module-notmatch'^RMV1_\d+_\d+_\d+_[A-F0-9]{12}\.dll$'){throw 'Identidade de instalação inválida.'}
# 06/11/2026: layout por versão (Contents\<Pasta>\<Module>, ver scripts\Instalar_RMV1.Funcoes.ps1); sem -Pasta, o layout antigo (Contents\<Module>)
if($Pasta-and$Pasta-notmatch('^'+[regex]::Escape([IO.Path]::GetFileNameWithoutExtension($Module))+'_[A-F0-9]{8}$')){throw 'Pasta de versão inválida.'}
$rel=if($Pasta){$Pasta+'/'+$Module}else{$Module}
[xml]$package=Get-Content -LiteralPath (Join-Path $installed 'PackageContents.xml') -Raw
# 1.1 (25/10/2026): a versão deixou de ser fixa no guard; o módulo tem de corresponder à AppVersion do pacote instalado.
if($package.ApplicationPackage.ProductCode-ne'{1E3DDA42-59F4-414F-BD67-740490B81148}'-or$Module-notlike('RMV1_'+([string]$package.ApplicationPackage.AppVersion).Replace('.','_')+'_*')){throw 'O pacote não é o R.M.V1 desta versão (ProductCode/AppVersion x módulo).'}
$loader=Join-Path $installed ('Contents\'+$rel.Replace('/','\'))
if(!(Test-Path -LiteralPath $loader)-or$package.ApplicationPackage.Components.ComponentEntry.ModuleName-ne('./Contents/'+$rel)){throw 'Módulo fora do manifesto.'}
$allowedBackup=[IO.Path]::GetFullPath((Join-Path (Split-Path $PSScriptRoot) 'instalacao_backup'))+[IO.Path]::DirectorySeparatorChar
$backup=[IO.Path]::GetFullPath($BackupFolder)
if(!$backup.StartsWith($allowedBackup,[StringComparison]::OrdinalIgnoreCase)-or!(Test-Path -LiteralPath $backup)){throw 'Pasta de backup inválida.'}
# 06/11/2026: o R.M.V1 é só do Advance Steel. O autoloader tinha registrado a carga também no AutoCAD (ACAD-A101) e no Plant 3D
# (ACAD-A117) - Platform="AutoCAD*" - e o Plant 3D abria com a DLL travada. Produto do registro = HKLM ...\R26.0\<chave>
# (UPILocation ...\ADVS\... ou ProductName "Advance Steel"): Advance Steel -> LOADER atualizado; outro produto conhecido -> o registro
# RMV1 sai (valores completos no backup, para a volta); produto desconhecido -> fica como está.
function TipoProduto([string]$chave){
 $k=Join-Path $RegistroProdutos $chave
 if(!(Test-Path -LiteralPath $k)){return 'desconhecido'}
 $p=Get-ItemProperty -LiteralPath $k
 if([string]$p.UPILocation-match'\\ADVS(\\|$)'-or[string]$p.ProductName-match'Advance Steel'){return 'ADVS'}
 if($p.ProductName-or$p.ProductId){return 'outro'}
 'desconhecido'
}
$records=[Collections.Generic.List[object]]::new()
if(Test-Path -LiteralPath $Registro){
 foreach($product in Get-ChildItem -LiteralPath $Registro){
  $path=Join-Path $product.PSPath 'Applications\RMV1'
  if(!(Test-Path -LiteralPath $path)){continue}
  $key=Get-Item -LiteralPath $path;$old=[string]$key.GetValue('LOADER')
  if(!$old-or!([IO.Path]::GetFullPath($old).StartsWith($installed+'\Contents\',[StringComparison]::OrdinalIgnoreCase))){continue}
  if([IO.Path]::GetFileName($old)-notmatch'^RMV1(?:_\d+_\d+_\d+_[A-F0-9]{12})?\.dll$'){throw 'Registro R.M.V1 não reconhecido; preservado.'}
  $tipo=TipoProduto $product.PSChildName
  if($tipo-eq'desconhecido'){continue}
  if($tipo-eq'ADVS'-and$old-eq$loader){continue}
  $values=@(foreach($name in $key.GetValueNames()){[pscustomobject]@{name=$name;kind=$key.GetValueKind($name).ToString();value=$key.GetValue($name)}})
  $records.Add([pscustomobject]@{key=$path;produto=$product.PSChildName;acao=$(if($tipo-eq'ADVS'){'loader'}else{'remover'});oldLoader=$old;newLoader=$(if($tipo-eq'ADVS'){$loader}else{''});values=$values})
 }
}
# Persist complete prior values before changing any registration.
if($records.Count){
 $file=Join-Path $backup ('carga-anterior-'+[DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff')+'.json')
 $records|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $file -Encoding utf8
 foreach($record in $records){
  if($record.acao-eq'remover'){
   Remove-Item -LiteralPath $record.key -Recurse
   if(Test-Path -LiteralPath $record.key){throw "Falha ao tirar a carga R.M.V1 de $($record.produto)."}
   continue
  }
  Set-ItemProperty -LiteralPath $record.key -Name LOADER -Value $loader
  if((Get-ItemProperty -LiteralPath $record.key).LOADER-ne$loader){throw 'Falha ao atualizar o carregamento R.M.V1.'}
 }
}
[pscustomobject]@{registrationsUpdated=@($records|Where-Object acao -eq 'loader').Count;registrationsRemoved=@($records|Where-Object acao -eq 'remover').Count;module=$rel;registrations=@($records|Select-Object key,produto,acao,oldLoader,newLoader)}
