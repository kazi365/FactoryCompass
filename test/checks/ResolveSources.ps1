# Shared by the build and offline checks. Resolve by basename so module
# boundaries can move without changing the fixture's compilation order.
function Get-FactorySources {
    param(
        [string]$Source = (Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'src'),
        [switch]$AllowMissing
    )
    $current = Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'src'
    $root = (Get-Item -LiteralPath $Source -ErrorAction Stop).FullName
    if ($root.Length -gt [IO.Path]::GetPathRoot($root).Length) {
        $root = $root.TrimEnd([char[]]'\/')
    }
    $files = @(Get-ChildItem -LiteralPath $root -Recurse -File -Filter '*.cs' -ErrorAction Stop |
        Sort-Object FullName)
    $byName = @{}
    foreach ($file in $files) {
        $key = $file.BaseName
        if ($byName.ContainsKey($key)) {
            throw "Duplicate source $($file.Name) in $($byName[$key]) and $($file.FullName)"
        }
        $byName[$key] = $file.FullName
    }

    # Only known older external snapshots may omit
    # newer units. A damaged current checkout must never become a baseline.
    $legacy = $AllowMissing -and $root -ne $current -and $files.Count -gt 0 -and
        !$byName.ContainsKey('Objectives') -and !$byName.ContainsKey('Geometry') -and
        !($files | Where-Object { $_.DirectoryName -ne $root })
    $units = @(
        'GameIds','Planner','MallPlan','Bus','Compact','Layout',
        'Priority','SupplyChain','ChainSheets','Choices','TrialFlow','Special',
        'AutoPlan','RecipeSearch','ShopRows','ShopPlanner','Single','Outlets',
        'Recovery','GridPower','Trunks','PairRows','FoldedPairs','SectionTighten','Stations','EditLine',
        'ArmTransport','FlowAudit','Fractionator','SelfLoop','FractionFlow','TowerModules',
        'Objectives','StretchLines','PackedTrunk','ProcessSearch','Geometry','CourierLinks'
    )
    foreach ($name in 'Workers','SectionPacking','WarperBelts','CraftPlan','CraftProjection','FoldedLines','FoldRows','FoldSketch','InletPorts','FoldRepair') {
        if ($root -eq $current -or $byName.ContainsKey($name)) { $units += $name }
    }
$v031 = 'FacilityEstimates','PlanKey','PlanCache','ClosedLines','LineSections'
    $previous = $AllowMissing -and $root -ne $current -and $byName.ContainsKey('Assistant') -and
        (Get-Content -LiteralPath $byName.Assistant -Raw) -match 'AssemblyVersion\("0\.3\.0\.0"\)' -and
        !($v031 | Where-Object { $byName.ContainsKey($_) })
    if (!$previous) { $units += $v031 }
    if ($root -eq $current -or $byName.ContainsKey('StarterMatrix')) { $units += 'StarterMatrix' }
    if ($root -eq $current -or $byName.ContainsKey('GridCompaction')) { $units += 'GridCompaction' }
    if ($root -eq $current -or $byName.ContainsKey('FloorPlan')) { $units += 'FloorPlan' }
    if ($root -eq $current -or $byName.ContainsKey('SupplyTrial')) { $units += 'SupplyTrial' }
    if ($root -eq $current -or $byName.ContainsKey('ShelfRows')) { $units += 'ShelfRows' }
    if ($root -eq $current -or $byName.ContainsKey('ShopBlocks')) { $units += 'ShopBlocks' }
    if ($root -eq $current -or $byName.ContainsKey('ClosedShop')) { $units += 'ClosedShop' }
    if ($root -eq $current -or $byName.ContainsKey('PlanShelf')) { $units += 'PlanShelf','ShopShelf' }
    if ($root -eq $current -or $byName.ContainsKey('SteelPairs')) { $units += 'SteelPairs' }
    if ($root -eq $current -or $byName.ContainsKey('PackingSearch')) { $units += 'PackingSearch','MixedShelves','PatchBoard' }
    if ($root -eq $current -or $byName.ContainsKey('MiddleBus')) { $units += 'MiddleBus' }
    if ($root -eq $current -or $byName.ContainsKey('LatitudeFit')) { $units += 'Latitude','LatitudePair','LatitudeFit' }
    if ($root -eq $current -or $byName.ContainsKey('BlueprintCopy')) { $units += 'BlueprintCopy' }
    if ($root -eq $current -or $byName.ContainsKey('OneSheet')) { $units += 'DenseModule','OneSheet' }
    if ($root -eq $current -or $byName.ContainsKey('RecipeGraph')) { $units += 'RecipeGraph','RecipeGraphLayout' }
    foreach ($name in 'TowerTrips','RouteRefinement','ModuleRefinement','LeaderRefinement','SheetChoice','ConstructionFront','DeliveryAudit','BoardRoutes','RowCompaction','PlacementPages','PageBudget','JointShelves','ProcessPages','SheetFlow','StarterSets','StarterNeeds') {
        if ($root -eq $current -or $byName.ContainsKey($name)) { $units += $name }
    }
    foreach ($name in 'MatrixRows','MatrixChannels','MatrixBus','MatrixPorts','MatrixContour','MatrixSeams','MatrixBid') {
        if ($root -eq $current -or $byName.ContainsKey($name)) { $units += $name }
    }
    if (!$legacy) {
        $required = $units + @(
            'Assistant','Industry','PanelState','PlanSpec','Profile','Updater',
            'Optimise','ShopRoute','Blueprints','Diagnostics','PlanetReport',
            'SavedPages','Calculator','Goals','Job','LivePlanner',
            'Acceptance','BookView','Dashboard','Dense','DiagnosticView','FactoryMode',
            'Generator','HoverCards','LargeView','LinePanel','MallView','PlanDrawing',
            'PlanningView','Salvage','Skin','SupplyDesk','View','WeightControls',
            'Workbench'
        )
        if ($root -eq $current) { $required += 'CraftView','SiteLatitude','SiteSearch','DirectBuild','BuildBar' }
        else { $required += 'Terrain' }
        $olderModules = $AllowMissing -and $root -ne $current -and
            (Get-Content -LiteralPath $byName.Assistant -Raw) -match 'AssemblyVersion\("0\.3\.[01]\.0"\)'
        if (!$olderModules) {
            $required += @('PowerPlant','PowerView','DiagnosticClosedLoop','ResourceSurvey',
                'ResourceSurveyLive','ResourceView','BlueprintUpgrade','UpgradeView')
        }
        foreach ($name in $required) {
            if (!$byName.ContainsKey($name)) { throw "Missing source $name.cs in $root" }
        }
    }
    [pscustomobject]@{
        Root = $root
        Files = $files
        ByName = $byName
        Units = @(foreach ($name in $units) {
            if ($byName.ContainsKey($name)) { $byName[$name] }
        })
    }
}

# Unity references netstandard 2.1, but its Newtonsoft.Json assembly targets
# 2.0. Supply the matching .NET Framework facade for dependency resolution
# without importing it into the global namespace or shipping it in the mod.
function Get-JsonFacadeReference {
    param([Parameter(Mandatory)][string]$Managed)
    $facade = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\netstandard.dll'
    if ((Test-Path -LiteralPath $facade) -and
        [Reflection.AssemblyName]::GetAssemblyName($facade).Version -lt
        [Reflection.AssemblyName]::GetAssemblyName((Join-Path $Managed 'netstandard.dll')).Version) {
        "/reference:jsonFacade=$facade"
    }
}
