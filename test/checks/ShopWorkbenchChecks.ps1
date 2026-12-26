#requires -Version 7.0
# Offline callbacks and dimensions. No Unity renderer or game process.
param([string]$SourceRoot=(Join-Path $PSScriptRoot '..\..\src'))
$ErrorActionPreference='Stop'
$src=(Resolve-Path -LiteralPath $SourceRoot).Path
$cases=Join-Path $PSScriptRoot 'ShopWorkbench'
function Invoke-ShopFixture([string]$name,[string]$body){
    $base=Join-Path ([IO.Path]::GetTempPath()) ('Shop-'+$name+'-'+[guid]::NewGuid().ToString('N'))
    $file=$base+'.cs'
    $target=$base+'.exe'
    try {
        # The saved list only asks how many ways in there are.
        $body+="`nnamespace FactoryCompass { internal static class InletPolicy { internal const int MostKinds=5; } }"
        Set-Content -LiteralPath $file -Value $body -Encoding utf8
        $spec=Join-Path $src 'Core\PlanSpec.cs'
        $workspace=Join-Path $src 'Planning\ProductionWorkspace.cs'
        $ids=Join-Path $src 'Core\GameIds.cs'
        # Test doubles represent unobserved UI state too, including fields
        # assigned only by Unity. All other diagnostics are fatal.
        $flags=@(if($name -eq 'Interactions'){'/nowarn:0414,0649'})
        & "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /codepage:65001 /optimize+ /warn:4 /warnaserror+ @flags "/out:$target" $file $ids $spec $workspace
        if($LASTEXITCODE){throw "Could not compile $name"}
        & $target
        if($LASTEXITCODE){throw "Shop workbench $name failed"}
    } finally {
        foreach ($path in @($target,$file)) {
            if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
        }
    }
}

$code=Get-Content -LiteralPath (Join-Path $cases 'Geometry.cs.in') -Raw -Encoding utf8
$tests=@(
    @('UI\Mall\ShopWorkbench.cs','sealed class ShopGear {','ShopGear shopGear=new ShopGear()'),
    @('UI\Mall\ShopWorkbench.cs','HashSet<int> shopKinds=','void UpdateShelf('),
    @('UI\Mall\ShopWorkbench.cs','void UpdateShelf(','void EditShelf('),
    @('UI\Planning\ProductionControls.cs','void ProductionControls(',"}#END"),
    @('UI\Mall\ShopWorkbench.cs','void ShopPreview()',"}#END"),
    @('UI\Planning\Workbench.cs','static readonly string[] WorkFamilies','static readonly string[] PowerModes'),
    @('Planning\LivePlanner.cs','const int BenchW=','// Keep only'),
    @('UI\Common\View.cs','void Resize()','void Footer()'),
    @('UI\Common\Dense.cs','void Grid(Transform parent',"}#END"),
    @('Mall\MallPlan.cs','public static readonly int[][] Pools=','internal static bool IsBelt('),
    @('Planning\Goals.cs','void GoalMetric(','static string ShopDuration('),
    @('UI\Planning\ProductionTabs.cs','void ShopNavigation(',"}#END"),
    @('UI\Mall\ShopWorkbench.cs','void ShopShelves(','void SaveShop('),
    @('Planning\Planner.cs','public sealed class Expression','public sealed class Machine'),
    @('Mall\ShopRoute.cs','static readonly string[] ShopLabels','IEnumerable<int> ShopModes('),
    @('UI\Planning\CraftView.cs','void TransportSelector(','bool CanSelectSource('),
    @('UI\Mall\RouteWidgets.cs','const int RouteLeft=',"}#END"),
    @('Mall\ShopRoute.cs','sealed class ShopLine','void ShopSource('),
    @('Mall\ShopRoute.cs','List<RouteChip> ShopChips(','bool ShopHasRecipes('),
    @('Mall\ShopRoute.cs','void DrawShopLine(','            DataHint(cell,delegate{'),
    @('Planning\AutoPlan.cs','internal sealed class LocalFeed','// The key describes'),
    @('Layout\Modules\InletPorts.cs','internal enum InletKind','// Map contains'),
    @('UI\Planning\CraftView.cs','static string PortShort(','InletKind RequestedPort('),
    @('UI\Mall\ShopTransport.cs','bool ShopMixed {',"}#END"),
    @('UI\Planning\Workbench.cs','RectTransform Metric(','string ShortStep(')
)
$index=0
foreach ($test in $tests) {
    $current=Get-Content -LiteralPath (Join-Path $src $test[0]) -Raw -Encoding utf8
    $start=$current.IndexOf($test[1],[StringComparison]::Ordinal)
    if ($test[2] -eq '}#END') { $stop=$current.LastIndexOf("`n    }",[StringComparison]::Ordinal) }
    else { $stop=$current.IndexOf($test[2],$start,[StringComparison]::Ordinal) }
    if ($start -lt 0 -or $stop -le $start) { throw "Source fragment missing $($test[0]) at $($test[1])" }
    $code=$code.Replace("/*Source$index*/",$current.Substring($start,$stop-$start))
    $index++
}
foreach($file in 'UI\Planning\SupplyDesk.cs','Mall\ShopRoute.cs'){
    $projection=Get-Content -LiteralPath (Join-Path $src $file) -Raw -Encoding utf8
    foreach($widget in 'CapacityHeader','CapacityRow','CapacityFooter'){
        if(!$projection.Contains($widget+'(')){throw "$file must share $widget"}
    }
}
foreach($file in 'UI\Planning\CraftView.cs','Mall\ShopRoute.cs'){
    $projection=Get-Content -LiteralPath (Join-Path $src $file) -Raw -Encoding utf8
    foreach($widget in 'RouteInlets','RouteTools','RouteLevel','RouteRow','RouteFooter'){
        if(!$projection.Contains($widget+'(')){throw "$file must share $widget"}
    }
}
"Verified $($tests.Count) live fragments, shared route and capacity panels, machine pools and scaling logic"
Invoke-ShopFixture 'Geometry' $code

$view=Get-Content -LiteralPath (Join-Path $src 'UI\Common\View.cs') -Raw -Encoding utf8
$skin=Get-Content -LiteralPath (Join-Path $src 'UI\Common\Skin.cs') -Raw -Encoding utf8
if (!$view.Contains('var t=Border(host??window,x-1,y-1,w+2,h+2,Ink,') -or !$skin.Contains('return Round(t,1,1,w-2,h-2,bg,r-1);')) {throw "Input box or border structure changed"}
$code=Get-Content -LiteralPath (Join-Path $cases 'Interactions.cs.in') -Raw -Encoding utf8
function Get-ShopInteractionFragment([string]$file,[string]$begin,[string]$end){
    $raw=Get-Content -LiteralPath (Join-Path $src "$file.cs") -Raw -Encoding utf8
    $i=$raw.IndexOf($begin,[StringComparison]::Ordinal)
    $j=$raw.IndexOf($end,$i,[StringComparison]::Ordinal)
    if ($i -lt 0 -or $j -le $i){throw "Fragment missing in $file $begin"}
    return $raw.Substring($i,$j-$i)
}
$parts=@{}
$parts.Expression=Get-ShopInteractionFragment 'Planning\Planner' 'public sealed class Expression' 'public sealed class Machine'
$parts.Pools=Get-ShopInteractionFragment 'Mall\MallPlan' 'public static readonly int[][] Pools=' 'internal static bool IsBelt('
$parts.MallState=(Get-ShopInteractionFragment 'Core\PanelState' 'sealed class MallState' 'readonly RecoveryState').Replace('internal Draft Draft;','').Replace('internal List<ChainSheets> Choices = new List<ChainSheets>();','')
$parts.Gear=Get-ShopInteractionFragment 'UI\Mall\ShopWorkbench' 'sealed class ShopGear' 'HashSet<int> shopKinds='
$parts.Targets=Get-ShopInteractionFragment 'Planning\Goals' 'static int StackFor(' 'void EditTarget('
$parts.Editor=Get-ShopInteractionFragment 'UI\Mall\ShopWorkbench' 'void UpdateShelf(' 'void ShopShelves('
$parts.Routes=(Get-ShopInteractionFragment 'Mall\ShopRoute' 'readonly HashSet<int> shopSelf=' 'static readonly string[] ShopLabels')+(Get-ShopInteractionFragment 'Mall\ShopRoute' 'void ResetShopRoute(' 'sealed class ShopLine')
$parts.Selector=Get-ShopInteractionFragment 'Mall\ShopRoute' 'static readonly string[] ShopLabels' 'IEnumerable<int> ShopModes('
$parts.Focus=Get-ShopInteractionFragment 'Mall\ShopRoute' 'void FocusShopInlet(' 'void ShopRoute('
$parts.Temp=Get-ShopInteractionFragment 'UI\Planning\Generator' 'void StartTemporary()' 'BlueprintData pendingLayout'
$parts.Clear=Get-ShopInteractionFragment 'UI\Planning\Generator' 'void Replan()' 'void PickSet('
$parts.Open=Get-ShopInteractionFragment 'UI\Planning\PlanningView' 'void OpenPlanning()' 'void ComputePlan('
$parts.Shared=Get-ShopInteractionFragment 'UI\Planning\ProductionControls' 'void SharedFeed()' 'const int AccessWidth='
foreach ($key in $parts.Keys) { $code=$code.Replace("/*$key*/",$parts[$key]) }
Invoke-ShopFixture 'Interactions' $code
