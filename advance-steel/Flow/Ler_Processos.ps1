param([Parameter(Mandatory)][string]$Saida)
# Somente SELECT. Não inicia/para a instância explicitamente nem altera bancos/estilos.
$ErrorActionPreference = 'Stop'
$cn = New-Object System.Data.SqlClient.SqlConnection 'Server=(LocalDB)\AdvanceSteel2027;Integrated Security=true;Initial Catalog=C:\ProgramData\Autodesk\Advance Steel 2027\BRA\Steel\Data\AstorDetails.mdf;Connect Timeout=15;ApplicationIntent=ReadOnly'
try {
  $cn.Open()
  $cmd = $cn.CreateCommand()
  $cmd.CommandText = 'select d.[Key], d.RunName, d.[Number of Steps] as Steps, s.ModelObjectSelectParameter from DetailProcessDefinition d left join DetailProcessStep s on s.[Key]=d.Step1 order by d.[Key]'
  $rd = $cmd.ExecuteReader()
  $rows = @()
  while ($rd.Read()) {
    $rows += [pscustomobject]@{ Key=[int]$rd['Key']; Name=[string]$rd['RunName']; Steps=[int]$rd['Steps']; Selector=[int]$rd['ModelObjectSelectParameter'] }
  }
  $outputPath=[IO.Path]::GetFullPath($Saida)
  if($outputPath.Length -ge 240 -and !$outputPath.StartsWith('\\?\')){$outputPath='\\?\'+$outputPath}
  [IO.File]::WriteAllText($outputPath, (ConvertTo-Json -InputObject @($rows) -Depth 4), (New-Object Text.UTF8Encoding($false)))
} finally { $cn.Dispose() }
