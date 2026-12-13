param([switch]$Instalar,[switch]$Pendente,[switch]$Limpar,[string]$Destino=(Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'Autodesk\ApplicationPlugins\RMV1.bundle'),[string]$PastaBuild=(Join-Path $PSScriptRoot 'bin'))
# Modos (06/11/2026):
#   (nenhum)   prepara o pacote em bin\pacotes (não instala);
#   -Instalar  instalação completa: arquiva o pacote instalado e copia o novo. Exige que NENHUM processo use o pacote (Advance Steel
#              com o R.M.V1 carregado, job/python dele); Plant 3D e AutoCAD abertos não impedem, desde que não tenham o R.M.V1
#              carregado (a partir desta versão o pacote é só do Advance Steel: Platform="ADVS");
#   -Pendente  com o Advance Steel aberto: só ACRESCENTA a pasta da versão nova e troca o PackageContents.xml e a carga do registro;
#              nada do que está em uso é movido (a DLL carregada e os scripts do job em andamento ficam). O próximo Advance Steel
#              aberto carrega a versão nova. Exige o mesmo runtime privado (Python/Node) já instalado; senão, -Instalar. Sem nenhum
#              processo usando o pacote, vira a instalação completa;
#   -Limpar    depois de reiniciar os Advance Steel: move para instalacao_backup (não apaga) as versões antigas que ninguém usa.
# Layout por versão e funções: scripts\Instalar_RMV1.Funcoes.ps1.
$ErrorActionPreference='Stop'
if($PSVersionTable.PSEdition-ne'Core'){throw 'Execute com PowerShell7 (pwsh).'}
$root=$PSScriptRoot
. (Join-Path $root 'scripts\Instalar_RMV1.Funcoes.ps1')
if(@($Instalar,$Pendente,$Limpar|Where-Object{$_.IsPresent}).Count-gt1){throw 'Use só um modo: -Instalar, -Pendente ou -Limpar.'}
$resolved=[IO.Path]::GetFullPath($Destino)
if([IO.Path]::GetFileName($resolved)-ne'RMV1.bundle'){throw 'A instalação deve ter pasta exclusiva RMV1.bundle.'}
$backupRoot=[IO.Path]::GetFullPath((Join-Path $root 'instalacao_backup'))
$version='2.0.0'   # 07/11/2026: AS RM 2.0 (Plugins\AS_RM2, + MCP); mesmo pacote RMV1.bundle, ProductCode/UpgradeCode e comandos.
                   # Voltar para a 1.1: com o Advance Steel fechado, Plugins\AS_RM\Instalar_RMV1.ps1 -Instalar (a 1.1 continua intacta em Plugins\AS_RM).
if($Limpar){
 $backup=Join-Path $backupRoot ([DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff')+'-limpeza')
 $r=Move-RMV1Antigas $resolved $backup (Get-RMV1UsoDoPacote $resolved)
 if($r.Nota){$r.Nota}
 "Movidos para $backup (nada apagado): $(if($r.Movidos.Count){$r.Movidos-join', '}else{'nada'})."
 if($r.EmUso.Count){"Ainda em uso (ficam até fechar o Advance Steel que os carregou): $($r.EmUso-join', ')."}
 if($r.Mcp){'Cópia do MCP (Contents\mcp\rmv1_mcp.py) atualizada para a versão instalada.'}
 return
}
# 23/10/2026: nunca trocar o pacote em uso (o Contents some no meio do uso e a DLL carregada fica travada). 06/11/2026: em uso =
# processo com módulo carregado de dentro do pacote ou com arquivo dele no exe/linha de comando (não mais "qualquer acad.exe aberto").
$usoTodo=@(if(($Instalar-or$Pendente)-and(Test-Path -LiteralPath $resolved)){Get-RMV1UsoDoPacote $resolved})
$uso=@($usoTodo|Where-Object{!$_.SoMcp})   # servidor MCP de uma sessão do Claude não impede (reabre depois), como antes
if(@($usoTodo|Where-Object SoMcp).Count){"Aviso: servidor MCP do R.M.V1 aberto ($(Format-RMV1Uso @($usoTodo|Where-Object SoMcp))); reabra o MCP nas sessões do Claude depois de instalar."}
if($Instalar-and$uso.Count){throw "Feche o Advance Steel/AutoCAD que usa o R.M.V1 antes de instalar (em uso por: $(Format-RMV1Uso $uso)). Com o Advance Steel aberto use -Pendente. Nada foi alterado."}
$modoPendente=$Pendente-and$uso.Count-gt0
if($Pendente-and!$modoPendente){'Nenhum processo usa o pacote instalado: instalação completa (como -Instalar).';$Instalar=[switch]$true}
$dll=Join-Path $PastaBuild 'RMV1.dll'
$manifest=Join-Path $PastaBuild 'RMV1.dll.build.json'
if(!(Test-Path -LiteralPath $dll)-or!(Test-Path -LiteralPath $manifest)){throw 'Compile primeiro com build.ps1.'}
$build=Get-Content -Raw -LiteralPath $manifest|ConvertFrom-Json
$hash=(Get-FileHash -LiteralPath $dll).Hash
if($hash-ne$build.assemblySha256){throw 'A DLL diverge do manifesto de compilação.'}
if([Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString()-ne($version+'.0')){throw 'A versão da DLL não corresponde ao instalador.'}
$deps=Get-Content -Raw -LiteralPath (Join-Path $root 'dependencias.json')|ConvertFrom-Json
# dependencias.json do repositório usa caminhos RELATIVOS ao RMV1 (pasta Plugins portátil: ..\_runtime\rmv1\v015); aqui viram absolutos
foreach($k in 'pythonExecutable','nodeExecutable','nodeModulesDirectory'){
 if($deps.$k-and![IO.Path]::IsPathRooted($deps.$k)){$deps.$k=[IO.Path]::GetFullPath((Join-Path $root $deps.$k))}
 if(!(Test-Path -LiteralPath $deps.$k)){throw "Runtime do R.M.V1 não encontrado ($k): $($deps.$k). Copie a pasta Plugins inteira (inclui _runtime\rmv1\v015) ou ajuste dependencias.json."}
}
$resolvedDeps=Join-Path $root 'bin\dependencias.resolvido.json'
New-Item -ItemType Directory -Path (Split-Path $resolvedDeps) -Force|Out-Null
$deps|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $resolvedDeps -Encoding utf8
$env:RMV1_DEPENDENCIAS=$resolvedDeps
& $deps.pythonExecutable -I -X utf8 (Join-Path $root 'scripts\Preparar_Runtime_RMV1.py')
if($LASTEXITCODE-ne0){throw 'Runtime privado divergente; instalação anterior preservada.'}
if(!(Test-Path -LiteralPath $deps.pythonExecutable)){throw 'Python configurado não encontrado; confira dependencias.json.'}
& $deps.pythonExecutable -I -X utf8 (Join-Path $root 'scripts\emissao_rmv1.py') verificar-dependencias
if($LASTEXITCODE-ne0){throw 'Dependências da emissão incompletas.'}
if(!(Test-Path -LiteralPath $deps.nodeExecutable)){throw 'Node configurado para o resumo de materiais não encontrado.'}
& $deps.nodeExecutable (Join-Path $PastaBuild 'Legacy\AdvanceSteel\Tabelas_PAGold\resumo_materiais_rmv1.mjs') $resolvedDeps --check-deps
if($LASTEXITCODE-ne0){throw 'Bibliotecas do resumo de materiais indisponíveis; instalação anterior preservada.'}
# The runtime has its own directory and manifest, independent of any AI client cache.
$privateRoot=Split-Path (Split-Path $deps.pythonExecutable)
$privateManifest=Join-Path $privateRoot 'runtime-manifest.json'
$installedManifest=Join-Path $resolved 'Contents\runtime\runtime-manifest.json'
$runtimeIgual=(Test-Path -LiteralPath $installedManifest)-and(Get-FileHash -LiteralPath $installedManifest).Hash-eq(Get-FileHash -LiteralPath $privateManifest).Hash
if($modoPendente-and!$runtimeIgual){throw "O runtime privado (Python/Node) mudou desde a instalação: não dá para trocar com o Advance Steel aberto (em uso por: $(Format-RMV1Uso $uso)). Feche-o e use -Instalar. Nada foi alterado."}
$package=Join-Path $root ('bin\pacotes\'+$version+'_'+[DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff')+'\RMV1.bundle')
$contents=Join-Path $package 'Contents'
$versao=Join-Path $contents '_versao'
New-Item -ItemType Directory -Path $versao -Force|Out-Null
$module='RMV1_'+$version.Replace('.','_')+'_'+$hash.Substring(0,12)+'.dll'   # 1.1.0 -> RMV1_1_1_0_<hash12>.dll
Copy-Item -LiteralPath $dll -Destination (Join-Path $versao $module) -Force
foreach($record in $build.runtime){
 $source=if([IO.Path]::IsPathRooted($record.file)){$record.file}else{Join-Path (Split-Path $dll) $record.file}   # relativo a bin\ (build portátil)
 $relative=[IO.Path]::GetRelativePath((Split-Path $dll),$source)
 if($relative.StartsWith('..')-or[IO.Path]::IsPathRooted($relative)){throw 'Runtime fora da compilação.'}
 if((Get-FileHash -LiteralPath $source).Hash-ne$record.sha256){throw "Runtime diverge da compilação: $relative"}
 $target=Join-Path $versao $relative
 New-Item -ItemType Directory -Path (Split-Path $target) -Force|Out-Null
 Copy-Item -LiteralPath $source -Destination $target
}
New-Item -ItemType Directory -Path (Join-Path $versao 'scripts'),(Join-Path $versao 'mcp'),(Join-Path $contents 'mcp') -Force|Out-Null
foreach($name in @('emissao_rmv1.py','Emitir_RMV1.ps1','EMISSAO_RMV1.md','Atualizar_Carga_RMV1.ps1','gerar_folhas_planificacao.py','corrigir_smlx_chapas.py','marcas_tanque.py')){Copy-Item -LiteralPath (Join-Path $root ('scripts\'+$name)) -Destination (Join-Path $versao 'scripts') -Force}
if(!(Test-Path -LiteralPath (Join-Path $root 'mcp\rmv1_mcp.py'))){throw 'Ponte MCP ainda não preparada.'}
Copy-Item -LiteralPath (Join-Path $root 'mcp\rmv1_mcp.py') -Destination (Join-Path $versao 'mcp') -Force
Copy-Item -LiteralPath (Join-Path $root 'mcp\rmv1_mcp.py') -Destination (Join-Path $contents 'mcp') -Force   # caminho fixo do registro do MCP
# 2.0 (07/11/2026): servidor MCP do AS RM 2.0 (asrm_mcp.py + ferramentas.json + conhecimento\), na versão e no caminho fixo Contents\mcp
foreach($alvoMcp in @((Join-Path $versao 'mcp'),(Join-Path $contents 'mcp'))){
 foreach($name in @('asrm_mcp.py','ferramentas.json')){Copy-Item -LiteralPath (Join-Path $root ('mcp\'+$name)) -Destination $alvoMcp -Force}
 New-Item -ItemType Directory -Path (Join-Path $alvoMcp 'conhecimento') -Force|Out-Null
 Copy-Item -Path (Join-Path $root 'mcp\conhecimento\*.md') -Destination (Join-Path $alvoMcp 'conhecimento') -Force
}
$installedDeps=$deps.PSObject.Copy()
$installedDeps.pythonExecutable=Join-Path $resolved 'Contents\runtime\python\python.exe'
$installedDeps.nodeExecutable=Join-Path $resolved 'Contents\runtime\node\node.exe'
$installedDeps.nodeModulesDirectory=Join-Path $resolved 'Contents\runtime\node\node_modules'
$installedDeps|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $versao 'dependencias.json') -Encoding utf8
Copy-Item -LiteralPath $manifest -Destination (Join-Path $versao 'compilacao.json') -Force
foreach($name in @('README.md','MATERIALS.md')){if(Test-Path -LiteralPath (Join-Path $root $name)){Copy-Item -LiteralPath (Join-Path $root $name) -Destination $versao -Force}}
# pasta da versão = DLL + 8 hex do conteúdo (scripts mudam sem a DLL mudar: nunca reaproveita o nome de uma pasta em uso)
$pasta=[IO.Path]::GetFileNameWithoutExtension($module)+'_'+(Get-RMV1HashPasta $versao).Substring(0,8)
Rename-Item -LiteralPath $versao -NewName $pasta
$moduloRel=$pasta+'/'+$module
# runtime privado: no pacote só quando a instalação vai trocá-lo (no modo pendente ele é igual ao instalado e não é tocado)
if(!$modoPendente){
 $runtimeManifest=Get-Content -LiteralPath $privateManifest -Raw|ConvertFrom-Json
 $runtimeDestination=Join-Path $contents 'runtime'
 foreach($record in $runtimeManifest.files){
  $source=Join-Path $privateRoot $record.path
  if((Get-FileHash -LiteralPath $source).Hash-ne$record.sha256){throw "Dependência privada alterada: $($record.path)"}
  $target=Join-Path $runtimeDestination $record.path
  New-Item -ItemType Directory -Path (Split-Path $target) -Force|Out-Null
  Copy-Item -LiteralPath $source -Destination $target
 }
 Copy-Item -LiteralPath $privateManifest -Destination $runtimeDestination
}
[IO.File]::WriteAllText((Join-Path $package 'PackageContents.xml'),(New-RMV1PackageXml $version $moduloRel),[Text.UTF8Encoding]::new($false))
$client=[ordered]@{mcpServers=[ordered]@{rmv1=[ordered]@{command=$installedDeps.pythonExecutable;args=@('-I','-X','utf8',(Join-Path $resolved 'Contents\mcp\rmv1_mcp.py'),'--serve')};
 'as-rm'=[ordered]@{command=$installedDeps.pythonExecutable;args=@('-I','-X','utf8',(Join-Path $resolved 'Contents\mcp\asrm_mcp.py'))}}}
$client|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $root 'bin\mcp-registration.json') -Encoding utf8
$files=@(Get-ChildItem -LiteralPath $package -Recurse -File|ForEach-Object{@{path=[IO.Path]::GetRelativePath($package,$_.FullName);sha256=(Get-FileHash -LiteralPath $_.FullName).Hash;bytes=$_.Length}})
[ordered]@{version=$version;package=$package;assemblySha256=$hash;module=$moduloRel;platform=$script:RMV1Plataforma;files=$files;nativeValidationComplete=$false;uiAutomationRequired=$false;otherPluginsModified=$false}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $root 'bin\pacote-manifesto.json') -Encoding utf8
if(!$Instalar-and!$modoPendente){"Pacote preparado: $package";"MCP: $(Join-Path $root 'bin\mcp-registration.json')";return}
$plugins=Split-Path $resolved -Parent
$protected=@{}
foreach($name in @('PAG_AdvanceSteel.bundle','PAG_Fluxos.bundle')){
 $p=Join-Path $plugins $name
 if(Test-Path -LiteralPath $p){foreach($f in Get-ChildItem -LiteralPath $p -Recurse -File){$protected[$f.FullName]=(Get-FileHash -LiteralPath $f.FullName).Hash}}
}
if($modoPendente){
 # --- INSTALAÇÃO PENDENTE: acrescenta a versão, troca PackageContents.xml e a carga; nada em uso é movido
 $backup=Join-Path $backupRoot ([DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff')+'-pendente-'+$version)
 New-Item -ItemType Directory -Path $backup -Force|Out-Null
 $r=Install-RMV1Pendente $package $resolved $backup
 try{$registration=& (Join-Path $root 'scripts\Atualizar_Carga_RMV1.ps1') -InstalledRoot $resolved -Module $module -Pasta $pasta -BackupFolder $backup}
 catch{
  $reason=$_
  [IO.File]::Copy((Join-Path $backup 'PackageContents.anterior.xml'),(Join-Path $resolved 'PackageContents.xml'),$true)
  Restore-RMV1Registro $backup
  throw $reason
 }
 foreach($file in $protected.Keys){if((Get-FileHash -LiteralPath $file).Hash-ne$protected[$file]){throw "Outro plugin foi alterado durante a instalação: $file"}}
 $limpeza=Move-RMV1Antigas $resolved $backup (Get-RMV1UsoDoPacote $resolved)
 [ordered]@{status='PENDENTE_AGUARDA_REINICIO';version=$version;path=$resolved;module=$moduloRel;sha256=$hash;backup=$backup;versionFolder=$r.Estado;previousModule=$r.ModuloAnterior;previousPlatform=$r.PlataformaAnterior;platform=$script:RMV1Plataforma;inUseBy=@($uso|Select-Object Pid,Nome);registrationsUpdated=$registration.registrationsUpdated;registrationsRemoved=$registration.registrationsRemoved;movedOld=$limpeza.Movidos;stillInUse=$limpeza.EmUso;mcpPending=($r.McpPendente-and!$limpeza.Mcp);utc=[DateTime]::UtcNow}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $root 'bin\instalacao.json') -Encoding utf8
 "AS RM $version PENDENTE em $resolved\Contents\$pasta (pasta $($r.Estado)); PackageContents.xml -> $moduloRel, Platform=$($script:RMV1Plataforma)."
 "Em uso agora (continuam com a versão anterior até fechar): $(Format-RMV1Uso $uso). O próximo Advance Steel aberto carrega a versão nova."
 "Registro: $($registration.registrationsUpdated) carga(s) do Advance Steel atualizada(s); $($registration.registrationsRemoved) carga(s) de outros produtos (AutoCAD/Plant 3D) removida(s). Backup: $backup."
 if($limpeza.EmUso.Count){"Depois de reiniciar os Advance Steel, rode Instalar_RMV1.ps1 -Limpar para arquivar: $($limpeza.EmUso-join', ')."}
 return
}
# Only packages with this product identity are retired. Backups stay outside all autoload roots.
$product=$script:RMV1ProductCode
$roots=@($plugins,(Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins'),(Join-Path $env:ProgramData 'Autodesk\ApplicationPlugins'),(Join-Path $env:ProgramFiles 'Autodesk\ApplicationPlugins'))|Select-Object -Unique
$retire=@(foreach($parent in $roots){
 if(!(Test-Path -LiteralPath $parent)){continue}
 foreach($candidate in Get-ChildItem -LiteralPath $parent -Directory){
  $identity=Join-Path $candidate.FullName 'PackageContents.xml'
  if(!(Test-Path -LiteralPath $identity)){continue}
  try{[xml]$px=Get-Content -LiteralPath $identity -Raw}catch{continue}
  if($px.ApplicationPackage.ProductCode-eq$product){
   $absolute=[IO.Path]::GetFullPath($candidate.FullName)
   if((Split-Path $absolute)-ne[IO.Path]::GetFullPath($parent)){throw 'Pasta antiga fora do diretório de plugins verificado.'}
   [pscustomobject]@{path=$absolute;version=$px.ApplicationPackage.AppVersion}
  }
 }
})|Sort-Object path -Unique
if((Test-Path -LiteralPath $resolved)-and!($retire.path-contains$resolved)){throw 'O destino existente não pertence ao R.M.V1; preservado.'}
# 06/11/2026: nenhum dos pacotes a arquivar pode estar em uso (o destino já foi conferido acima)
$usoOutros=@(foreach($old in $retire){if($old.path-ne$resolved){Get-RMV1UsoDoPacote $old.path}})
if($usoOutros.Count){throw "Outro pacote R.M.V1 está em uso ($(Format-RMV1Uso $usoOutros)); feche esses programas. Nada foi alterado."}
$backup=Join-Path $backupRoot ([DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff')+'-antes-'+$version)
New-Item -ItemType Directory -Path $backup -Force|Out-Null
$archived=[Collections.Generic.List[object]]::new()
try{
 $index=0
 foreach($old in $retire){
  $index++;$destination=[IO.Path]::GetFullPath((Join-Path $backup ($index.ToString('00')+'-'+[IO.Path]::GetFileName($old.path))))
  if(!$destination.StartsWith($backupRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Backup fora da pasta prevista.'}
  $oldFiles=@(Get-ChildItem -LiteralPath $old.path -Recurse -File|ForEach-Object{[pscustomobject]@{path=[IO.Path]::GetRelativePath($old.path,$_.FullName);sha256=(Get-FileHash -LiteralPath $_.FullName).Hash}})
  Move-Item -LiteralPath $old.path -Destination $destination
  $entry=[pscustomobject]@{original=$old.path;backup=$destination;version=$old.version;files=$oldFiles};$archived.Add($entry)
  foreach($f in $oldFiles){if((Get-FileHash -LiteralPath (Join-Path $destination $f.path)).Hash-ne$f.sha256){throw 'Falha na conferência do backup.'}}
 }
 Copy-Item -LiteralPath $package -Destination $resolved -Recurse
 foreach($file in $files){if((Get-FileHash -LiteralPath (Join-Path $resolved $file.path)).Hash-ne$file.sha256){throw "Falha de instalação: $($file.path)"}}
 $installedDlls=@(Get-ChildItem -LiteralPath (Join-Path $resolved 'Contents') -File -Recurse -Filter 'RMV1*.dll')
 if($installedDlls.Count-ne1-or[IO.Path]::GetRelativePath((Join-Path $resolved 'Contents'),$installedDlls[0].FullName).Replace('\','/')-ne$moduloRel){throw 'A instalação precisa conter somente a DLL desta versão.'}
 $registration=& (Join-Path $root 'scripts\Atualizar_Carga_RMV1.ps1') -InstalledRoot $resolved -Module $module -Pasta $pasta -BackupFolder $backup
 foreach($file in $protected.Keys){if((Get-FileHash -LiteralPath $file).Hash-ne$protected[$file]){throw "Outro plugin foi alterado durante a instalação: $file"}}
}catch{
 $reason=$_
 # Preserve a partial new package, then restore every old package to its original location.
 if((Test-Path -LiteralPath $resolved)-and($archived.original-contains$resolved)){
  $partial=[IO.Path]::GetFullPath((Join-Path $backup 'instalacao-parcial-RMV1.bundle'))
  if((Split-Path $partial)-ne$backup){throw 'Caminho de recuperação inválido.'}
  Move-Item -LiteralPath $resolved -Destination $partial
 }
 foreach($a in $archived){if(!(Test-Path -LiteralPath $a.original)){Move-Item -LiteralPath $a.backup -Destination $a.original}}
 Restore-RMV1Registro $backup
 throw $reason
}
$archived|ConvertTo-Json -Depth 7|Set-Content -LiteralPath (Join-Path $backup 'versoes-arquivadas.json') -Encoding utf8
# 26/10/2026: a instalação NÃO apaga mais backup nenhum (nem para a Lixeira). Backup é prova de rollback e
# só o usuário decide quando descartar. Antes, cada instalação mandava os backups anteriores para a Lixeira.
$backupsExistentes=@(Get-ChildItem -LiteralPath $backupRoot -Directory -ErrorAction SilentlyContinue).Count
$pacotesExistentes=@(Get-ChildItem -LiteralPath (Join-Path $root 'bin\pacotes') -Directory -ErrorAction SilentlyContinue).Count
"Backups preservados: $backupsExistentes em $backupRoot (nenhum removido). Pacotes em bin\pacotes: $pacotesExistentes."
"Para liberar espaço, apague manualmente os mais antigos depois de confirmar que a versão instalada está boa."
[ordered]@{status='INSTALADO_AGUARDA_REINICIO';version=$version;path=$resolved;module=$moduloRel;sha256=$hash;platform=$script:RMV1Plataforma;backup=$backup;retiredPackages=@($archived|Select-Object original,backup,version);registrationsUpdated=$registration.registrationsUpdated;registrationsRemoved=$registration.registrationsRemoved;otherPluginFilesUnchanged=$protected.Count;restartRequired=[bool]@(Get-Process -Name acad -ErrorAction SilentlyContinue).Count;utc=[DateTime]::UtcNow}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $root 'bin\instalacao.json') -Encoding utf8
"AS RM $version instalado em $resolved (Contents\$pasta, Platform=$($script:RMV1Plataforma): só o Advance Steel carrega). Plugins existentes preservados ($($protected.Count) arquivos)."
"Versão $version; versões antigas arquivadas em $backup. Abra o Advance Steel de novo para carregar a versão nova."
