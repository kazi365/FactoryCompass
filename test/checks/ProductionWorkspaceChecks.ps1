#requires -Version 7.0
# Exercise the actual session adapter and navigation with an offline host.
param([string]$SourceRoot=(Join-Path $PSScriptRoot '..\..\src'))
$ErrorActionPreference='Stop'
$src=(Resolve-Path -LiteralPath $SourceRoot).Path
$body=Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $PSScriptRoot 'ProductionWorkspaceTests.cs.in')
function Get-WorkspaceCode([string]$file,[string]$begin,[string]$end){
    $text=Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $src "$file.cs")
    $i=$text.IndexOf($begin,[StringComparison]::Ordinal)
    if ($end -eq '#end') { $j=$text.LastIndexOf("`n    }",[StringComparison]::Ordinal) }
    elseif ($end -eq '#namespace') { $j=$text.LastIndexOf('}') }
    else { $j=$text.IndexOf($end,$i,[StringComparison]::Ordinal) }
    if ($i -lt 0 -or $j -le $i) {throw "Production fragment missing in $file at $begin"}
    return $text.Substring($i,$j-$i)
}
$extract=@{
    Nav=Get-WorkspaceCode 'UI\Common\View' 'void Go(Page next)' 'void StartHome()'
    Areas=Get-WorkspaceCode 'UI\Common\Navigation' 'enum Area ' '// Where the panel was put away.'
    Roots=Get-WorkspaceCode 'UI\Common\Navigation' 'string Query ' 'void OpenArea('
    Search=Get-WorkspaceCode 'UI\Common\Navigation' 'void LeaveSearch()' '// The hotkey brings back'
    Overlay=Get-WorkspaceCode 'UI\Planning\StructureView' 'static bool Overlay(Page p)' '// Any two of these'
    Entry=Get-WorkspaceCode 'UI\Planning\ProductionTabs' 'void OpenLines()' 'void ShopNavigation('
    Starter=Get-WorkspaceCode 'UI\Planning\StarterView' 'void UseStarter(' '#end'
    ShopBar=Get-WorkspaceCode 'UI\Planning\ProductionTabs' 'void ShopNavigation(' '#end'
    Site=Get-WorkspaceCode 'Monitor\DirectBuild' 'void BuildJob(bool choose=false)' '// A plan of several latitude bands'
    FeedMenu=Get-WorkspaceCode 'UI\Planning\ProductionControls' 'static string FeedName(' 'const int AccessWidth='
    Presets=Get-WorkspaceCode 'Mall\ShopRoute' 'static readonly string[] ShopLabels' 'IEnumerable<int> ShopModes('
    MenuEntry=Get-WorkspaceCode 'UI\Common\HoverCards' 'sealed class MenuEntry' 'bool CloseFlyout('
    Units=Get-WorkspaceCode 'Planning\Calculator' 'void ToggleUnit()' 'void Calculator()'
    Expression=Get-WorkspaceCode 'Planning\Planner' 'public sealed class Expression' 'public sealed class Machine'
    Rate=Get-WorkspaceCode 'Planning\Objectives' 'internal static class RateInput' '#namespace'
    Gear=Get-WorkspaceCode 'UI\Mall\ShopWorkbench' 'sealed class ShopGear' 'ShopGear shopGear='
    Pools=Get-WorkspaceCode 'Mall\MallPlan' 'public static readonly int[][] Pools=' 'internal static bool IsBelt('
    Feeder=Get-WorkspaceCode 'UI\Planning\SupplyDesk' 'void StartFeeder(' '#end'
    Ports=Get-WorkspaceCode 'UI\Planning\CraftView' 'void ResetInlets()' 'void EditPorts('
    Pins=Get-WorkspaceCode 'UI\Planning\ProductionControls' 'void ClearFamilyPins(' 'void SharedFeed('
    Pitch=Get-WorkspaceCode 'UI\Planning\ProductionControls' 'const int TargetPitch' 'void TargetRows('
}
foreach($key in $extract.Keys){$body=$body.Replace("/*$key*/",$extract[$key])}
$sourceFiles=@('Core\GameIds.cs','Core\PlanSpec.cs','Planning\ProductionWorkspace.cs','Planning\StarterSets.cs','UI\Planning\ProductionSession.cs') |
    ForEach-Object {Join-Path $src $_}
$base=Join-Path ([IO.Path]::GetTempPath()) ('FactoryCompass-Workspace-'+[guid]::NewGuid().ToString('N'))
try {
    Set-Content -LiteralPath "$base.cs" -Value $body -Encoding utf8
    & "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /codepage:65001 /warn:4 /warnaserror+ /nowarn:0414,0649 "/out:$base.exe" "$base.cs" @sourceFiles
    if($LASTEXITCODE){throw "Workspace fixture compilation failed"}
    & "$base.exe"
    if($LASTEXITCODE){throw "Production workspace verification failed"}
} finally {
    foreach ($path in @("$base.exe","$base.cs")){
        if(Test-Path -LiteralPath $path){Remove-Item -LiteralPath $path}
    }
}
