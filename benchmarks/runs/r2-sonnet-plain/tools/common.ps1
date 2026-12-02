$ErrorActionPreference = 'Stop'
$v='17.0.0.0'
foreach($n in 'Microsoft.SqlServer.ManagedDTS','Microsoft.SqlServer.DTSPipelineWrap','Microsoft.SqlServer.DTSRuntimeWrap','Microsoft.SqlServer.PipelineHost'){ [void][Reflection.Assembly]::Load("$n, Version=$v, Culture=neutral, PublicKeyToken=89845dcd8080cc91") }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$app = New-Object Microsoft.SqlServer.Dts.Runtime.Application
$Root = '<bench>\r2-sonnet-plain'
$OutFolder = "$Root\out"
$ConnStrSource = 'Data Source=localhost;Initial Catalog=SsisCmp_Source;Provider=MSOLEDBSQL;Integrated Security=SSPI;Use Encryption for Data=Optional;Application Name=SSIS-CustomerSales;'
$ConnStrWH     = 'Data Source=localhost;Initial Catalog=SsisCmp_R2_SonnetPlain;Provider=MSOLEDBSQL;Integrated Security=SSPI;Use Encryption for Data=Optional;Application Name=SSIS-CustomerSales;'

function New-OleDbCm($pkg, $name, $cs) {
  $cm = $pkg.Connections.Add('OLEDB'); $cm.Name = $name; $cm.ConnectionString = $cs; $cm
}
function Add-Comp($pipe, $info, $name) {
  $md = $pipe.ComponentMetaDataCollection.New()
  $md.ComponentClassID = ($app.PipelineComponentInfos | Where-Object { $_.Name -eq $info } | Select-Object -First 1).CreationName
  $md.Name = $name
  $inst = $md.Instantiate(); $inst.ProvideComponentProperties()
  [pscustomobject]@{ Md = $md; Inst = $inst }
}
function Set-Conn($c, $cm) {
  $rc = $c.Md.RuntimeConnectionCollection[0]
  $rc.ConnectionManagerID = $cm.ID
  $rc.ConnectionManager = [Microsoft.SqlServer.Dts.Runtime.DtsConvert]::GetExtendedInterface($cm)
}
function Reinit($c) { $c.Inst.AcquireConnections($null); $c.Inst.ReinitializeMetaData(); $c.Inst.ReleaseConnections() }
function Connect($pipe, $from, $fromOut, $to) {
  $p = $pipe.PathCollection.New()
  $o = if ($fromOut -is [int]) { $from.Md.OutputCollection[$fromOut] } else { $fromOut }
  $p.AttachPathAndPropagateNotifications($o, $to.Md.InputCollection[0])
}
function Use-Cols($c, $names) {
  $in = $c.Md.InputCollection[0]; $vin = $in.GetVirtualInput()
  foreach ($vc in $vin.VirtualInputColumnCollection) {
    if ($null -eq $names -or $names -contains $vc.Name) { [void]$c.Inst.SetUsageType($in.ID, $vin, $vc.LineageID, 1) }
  }
}
function Lineage($c, $name) {
  $vin = $c.Md.InputCollection[0].GetVirtualInput()
  foreach ($vc in $vin.VirtualInputColumnCollection) { if ($vc.Name -eq $name) { return $vc.LineageID } }
  throw "no column $name"
}
$DT = @{ I4=3; WSTR=130; STR=129; DBDATE=133; CY=6; NUMERIC=131; DBTIMESTAMP=135; DATE=7; R8=5 }
function Add-DerivedCol($c, $name, $expr, $dtype, $len, $prec, $scale, $cp) {
  $out = $c.Md.OutputCollection[0]
  $col = $c.Inst.InsertOutputColumnAt($out.ID, $out.OutputColumnCollection.Count, $name, '')
  $col.SetDataTypeProperties($dtype, $len, $prec, $scale, $cp)
  $lin = [regex]::Replace($expr, '\{([^}]+)\}', { param($m) '#{' + (Lineage $c $m.Groups[1].Value) + '}' })
  $fri = [regex]::Replace($expr, '\{([^}]+)\}', { param($m) $m.Groups[1].Value })
  $col.CustomPropertyCollection['Expression'].Value = $lin
  $col.CustomPropertyCollection['FriendlyExpression'].Value = $fri
}
function Map-Dest($c, $pairs) {
  $in = $c.Md.InputCollection[0]; $vin = $in.GetVirtualInput()
  foreach ($vc in $vin.VirtualInputColumnCollection) {
    if ($pairs.ContainsKey($vc.Name)) {
      $ic = $c.Inst.SetUsageType($in.ID, $vin, $vc.LineageID, 1)
      $ext = $in.ExternalMetadataColumnCollection | Where-Object { $_.Name -eq $pairs[$vc.Name] }
      if (-not $ext) { throw "no ext col $($pairs[$vc.Name])" }
      $ic.ExternalMetadataColumnID = $ext.ID
    }
  }
}
