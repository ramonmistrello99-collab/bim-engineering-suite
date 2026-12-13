param(
    [Parameter(Mandatory)][ValidateSet('preparar','finalizar','verificar-dependencias')][string]$Modo,
    [string]$Config,[string]$Run,[string]$Python
)
$ErrorActionPreference='Stop'
$dependencies=Get-Content -LiteralPath (Join-Path (Split-Path $PSScriptRoot) 'dependencias.json') -Raw -Encoding utf8|ConvertFrom-Json
if(!$Python){$Python=$dependencies.pythonExecutable;if(![IO.Path]::IsPathRooted($Python)){$Python=[IO.Path]::GetFullPath((Join-Path (Split-Path $PSScriptRoot) $Python))}}   # relativo ao RMV1
if(!(Test-Path -LiteralPath $Python)){throw 'Python configurado não encontrado. Ajuste dependencias.json; nenhuma instalação automática foi feita.'}
$arguments=@('-I','-X','utf8',(Join-Path $PSScriptRoot 'emissao_rmv1.py'),$Modo)
if($Modo -eq 'preparar'){if(!$Config){throw '-Config obrigatório.'};$arguments+=@('--config',[IO.Path]::GetFullPath($Config))}
if($Modo -eq 'finalizar'){if(!$Run){throw '-Run obrigatório.'};$arguments+=@('--run',[IO.Path]::GetFullPath($Run))}
& $Python @arguments
if($LASTEXITCODE -ne 0){throw "Emissão R.M.V1 pendente/reprovada (código $LASTEXITCODE). Consulte o relatório do run."}
