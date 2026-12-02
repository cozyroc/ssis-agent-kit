$ErrorActionPreference = 'Stop'
$Base = '<bench>\r6-haiku-plain'
$Raw  = Join-Path $Base 'build\raw'
$Proj = Join-Path $Base 'project'
$Out  = Join-Path $Base 'out'
$WH   = 'SsisCmp_R6_Haiku'
$SrcCS = 'Data Source=localhost;Initial Catalog=SsisCmp_Source;Provider=MSOLEDBSQL;Integrated Security=SSPI;'
$WhCS  = "Data Source=localhost;Initial Catalog=$WH;Provider=MSOLEDBSQL;Integrated Security=SSPI;"

[void][System.Reflection.Assembly]::Load('Microsoft.SqlServer.ManagedDTS, Version=17.0.0.0, Culture=neutral, PublicKeyToken=89845dcd8080cc91')
[void][System.Reflection.Assembly]::Load('Microsoft.SQLServer.DTSPipelineWrap, Version=17.0.0.0, Culture=neutral, PublicKeyToken=89845dcd8080cc91')

$RT = 'Microsoft.SqlServer.Dts.Runtime'
$PW = 'Microsoft.SqlServer.Dts.Pipeline.Wrapper'

# SSIS DataType codes (DTS): I4=3 I8=20 R8=5 CY=6 BOOL=11 NUMERIC=14 WSTR=130 STR=129 DBDATE=133
function Set-DT {
    param($Col, [int]$Code, [int]$Len = 0, [int]$Prec = 0, [int]$Scale = 0)
    $cp = 0
    if ($Code -eq 129 -or $Code -eq 130) { $cp = 1252 }
    $Col.SetDataTypeProperties($Code, $Len, $Prec, $Scale, $cp)
}

# Set (create if needed) a custom property on a column/component holder
function Set-CP {
    param($Holder, [string]$Name, $Value)
    $coll = $Holder.CustomPropertyCollection
    $found = $null
    foreach ($p in $coll) { if ($p.Name -eq $Name) { $found = $p } }
    if (-not $found) { $found = $coll.New(); $found.Name = $Name }
    $found.Value = $Value
}

function Get-Out {
    param($Comp, [string]$Name)
    foreach ($o in $Comp.OutputCollection) { if ($o.Name -eq $Name) { return $o } }
    throw "output '$Name' not found on $($Comp.Name)"
}

function Get-OutCol {
    param($Out, [string]$Name)
    foreach ($c in $Out.OutputColumnCollection) { if ($c.Name -eq $Name) { return $c } }
    throw "output column '$Name' not found"
}

function Get-InCol {
    param($In, [string]$Name)
    foreach ($c in $In.InputColumnCollection) { if ($c.Name -eq $Name) { return $c } }
    throw "input column '$Name' not found"
}

function Add-Comp {
    param($Df, [string]$ClassId, [string]$Name)
    $m = $Df.ComponentMetaDataCollection.New()
    $m.ComponentClassID = $ClassId
    $m.Name = $Name
    $w = $m.Instantiate()
    $w.ProvideComponentProperties()
    return [pscustomobject]@{ Meta = $m; W = $w }
}

function Connect-Path {
    param($Df, $FromOut, $ToIn)
    $p = $Df.PathCollection.New()
    $p.AttachPathAndPropagateNotifications($FromOut, $ToIn)
    return $p
}

function Set-Conn {
    param($Comp, $Cm)
    $rc = $Comp.Meta.RuntimeConnectionCollection[0]
    $rc.ConnectionManagerID = $Cm.ID
    $rc.ConnectionManager = [Microsoft.SqlServer.Dts.Runtime.DtsConvert]::GetExtendedInterface($Cm)
}

function Refresh-Meta {
    param($Comp)
    $Comp.W.AcquireConnections($null)
    $Comp.W.ReinitializeMetaData()
    $Comp.W.ReleaseConnections()
}

function Map-Inputs {
    # map destination input columns to external columns by name
    param($Comp, [string[]]$Skip = @())
    $in = $Comp.Meta.InputCollection[0]
    foreach ($ic in $in.InputColumnCollection) {
        if ($Skip -contains $ic.Name) { continue }
        $ec = $null
        foreach ($e in $in.ExternalMetadataColumnCollection) { if ($e.Name -eq $ic.Name) { $ec = $e } }
        if ($ec) { $ic.ExternalMetadataColumnID = $ec.ID }
    }
}
