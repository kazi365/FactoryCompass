# Shared by the build and offline checks. Resolve by basename so module
# boundaries can move without changing the fixture's compilation order.
function Get-FactorySources {
    param(
        [string]$Source = (Join-Path (Split-Path $PSScriptRoot -Parent) 'src'),
        [switch]$AllowMissing
    )
    $current = Join-Path (Split-Path $PSScriptRoot -Parent) 'src'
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

    # Only external, flat snapshots predating the new planner may omit
    # newer units. A damaged current checkout must never become a baseline.
    $legacy = $AllowMissing -and $root -ne $current -and $files.Count -gt 0 -and
        !$byName.ContainsKey('Objectives') -and !$byName.ContainsKey('Geometry') -and
        !($files | Where-Object { $_.DirectoryName -ne $root })
    $units = @(
        'GameIds','Planner','MallPlan','Bus','Compact','Layout',
        'Priority','SupplyChain','ChainSheets','Choices','TrialFlow','Special',
        'AutoPlan','RecipeSearch','ShopRows','ShopPlanner','Single','Outlets',
        'Recovery','GridPower','Trunks','PairRows','Stations','EditLine',
        'ArmTransport','FlowAudit','Fractionator','SelfLoop','FractionFlow','TowerModules',
        'Objectives','StretchLines','PackedTrunk','ProcessSearch','Geometry','CourierLinks'
    )
    if (!$legacy) {
        $required = $units + @(
            'Assistant','Industry','PanelState','PlanSpec','Profile','Updater',
            'Optimise','ShopRoute','Blueprints','Diagnostics','Examples','PlanetReport',
            'SavedPages','Terrain','Calculator','Goals','Job','LivePlanner',
            'Acceptance','BookView','Dashboard','Dense','DiagnosticView','FactoryMode',
            'Generator','HoverCards','LargeView','LinePanel','MallView','PlanDrawing',
            'PlanningView','Salvage','Skin','SupplyDesk','View','WeightControls',
            'Workbench'
        )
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
