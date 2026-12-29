# Run separately from the unchanged production and blueprint regression suite.
# Requires PowerShell 7 with its bundled Roslyn runtime. Never launches DSP.
param([string]$Source=(Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'src'))
$ErrorActionPreference = 'Stop'
# Windows PowerShell can parse this BOM-encoded file but does not ship Roslyn.
if ($PSVersionTable.PSVersion.Major -lt 7) {
    $pwsh = (Get-Command pwsh.exe -CommandType Application -ErrorAction Stop).Source
    & $pwsh -NoProfile -File $PSCommandPath -Source $Source
    if ($LASTEXITCODE) { throw "UI verification failed ($LASTEXITCODE)" }
    return
}
$geometry = @{
    Label=2..6; Center=2..6; Right=2..6; Title=2..6
    Icon=2..4; MapIcon=2..4; ButtonAt=2..5; Box=2..5
    Border=1..4; Round=1..4; Tile=1..4; Stroke=1..4
    Options=1..4; TabStrip=1..4; Grid=2..5; Rows=2..5
    PaintPlan=2..5; InputBox=0..3; Arrow=1..2; CompactSearch=1..4
    HintOn=@(); Tick=1..2; Hero=1..4; Pager=3..5
    ChoiceRow=@(2,6); SpanControl=@(1); Metric=@(0); PartsMetric=@(0)
}
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$files = (Get-FactorySources -Source $Source).Files
$issues = [System.Collections.Generic.List[string]]::new()
$coordinates = 0
$all = foreach ($file in $files) {
    $code = [IO.File]::ReadAllText($file.FullName)
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($code)
    foreach($d in $tree.GetDiagnostics()) { if($d.Severity -eq 'Error') { $issues.Add($d.ToString()) } }
    foreach ($node in $tree.GetRoot().DescendantNodes()) {
        if ($node -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax]) { continue }
        $name = $node.Expression.ToString()
        if (!$geometry.ContainsKey($name)) { continue }
        foreach ($index in $geometry[$name]) {
            if ($node.ArgumentList.Arguments.Count -le $index) { continue }
            $arg = $node.ArgumentList.Arguments[$index]
            $coordinates++
            if ($arg.ToString() -match '\bGameIds\s*\.') {
                $line = 1+$arg.GetLocation().GetLineSpan().StartLinePosition.Line
                $issues.Add("$($file.Name) line $line, $name argument $index uses an item for geometry")
            }
        }
    }
    $code
}
$text = $all -join [Environment]::NewLine
$members = [regex]::Match($text,'enum Page\s*\{([^}]+)\}').Groups[1].Value
$pages = @(($members -split ',') | ForEach-Object { $_.Trim() })
if ($pages.Count -ne 25) { $issues.Add("Unexpected page count $($pages.Count)") }
foreach ($page in $pages) {
    if ($page -eq 'Calc' -and $text.Contains('page=row.Inventory?Page.Goals:Page.Calc;')) { continue }
    if ($page -ne 'Home' -and $text -notmatch "\b(?:Go|OpenTask)\(Page\.$page\b") { $issues.Add("Missing entry $page") }
}
foreach ($ref in [regex]::Matches($text,'\bPage\.(\w+)')) {
    if ($ref.Groups[1].Value -notin $pages) { $issues.Add("Residual reference $ref") }
}
if ($text -match 'LineDrawer|\bTuning\s*\(|计算设置') { $issues.Add('Retired settings or drawer found') }
if (!$text.Contains('new[]{"合成路线","本星产能"}') -or !$text.Contains('new[]{"图纸预览","物流与布局"}')) { $issues.Add('Unexpected planning tabs') }
# Lines and shops are pages of their own, reached by the same six tabs.
foreach ($entry in '{"规划产线","建筑超市","发电与黑雾","监测与查找","蓝图库","矿区规划"}','new[]{"规划超市","我的超市"}','NavBar(w);','if(dirty&&!MenuHolds)') {
    if (!$text.Contains($entry)) { $issues.Add("Missing navigation $entry") }
}
foreach ($retired in 'DashboardCard(','workspace.HasPair','自己划','"更多选项"','"高级调整"','跟随位置') {
    if ($text.Contains($retired)) { $issues.Add("Retired page or setting found $retired") }
}
if ($text -notmatch 'KeyCode\.Escape\)\)\s*\{\s*VFInput\.UseEscape\(\);\s*Back\(\)') { $issues.Add('Escape no longer uses Back') }
foreach ($tab in '图纸预览','物流与布局','工厂诊断','星球供需','施工验收','科技建议') {
    if (!$text.Contains('"' + $tab + '"')) { $issues.Add("Missing panel $tab") }
}
foreach ($removed in '补库存','持续生产','批量设置','返回选料','返回物料','工序与检查','比较方案','方案对比','试运行','布局偏好','保产量','省材料','深度优选','CalcPriority','Page.ComparePlans','配方与物料','"翘曲器槽"','常规配方','生产方式','外接推荐','一键外接余量充足的材料','RecipeSelector(','MaterialTab','FeedComparison','PlanTab.Materials','Page.Machines','Page.Basket','SetCount(','点 − / + 调台数') {
    if ($text.Contains($removed)) { $issues.Add("Retired manual planning control found $removed") }
}
if (!$text.Contains('internal bool ClosedLine = true;') -or !$text.Contains('new[]{"不进塔","可以进塔"}') -or $text.Contains('new[]{"可以进塔","不进塔"}')) { $issues.Add('Intermediates must stay out of towers by default') }
if ($text -match 'int ChangedOptions\(\)\s*\{[^}]*ClosedLine') { $issues.Add('The default line counts as a changed option') }
if ($text.Contains('黑盒')) { $issues.Add('Say 整条产线 on the panel') }
foreach ($required in '"允许半成品进塔"','"每张产量 / 分"','"每张用料"','SheetsPerPlanet(','Go(Page.Power)','Go(Page.Upgrade)','配电方案','规划补电','(ray?"透镜":"燃料")','Go(Page.Facilities)','PowerRow(','PreferRare(','WeightOverlay(map,height)','DraftPreview(live)','TryCached(ShowFinished)','planShelf.Find(shelfKey,model.Stock,desk.Local,ShowCandidate,planCache.Detach)','shopShelf.Find(shopKey,s,localFeeds)','|| LeftForGame()) { Hide(); return; }','RecipeSearch(model,desk.Local','自动配方','GoalMetric(bar','建造用料','一体图预览','看布局','GoalStatus(inputs,pending)') {
    if (!$text.Contains($required)) { $issues.Add("Missing automatic planning result $required") }
}
$shop = [IO.File]::ReadAllText((Join-Path $Source 'UI/Mall/ShopWorkbench.cs'))
$shop += [IO.File]::ReadAllText((Join-Path $Source 'UI/Planning/ProductionControls.cs'))
if ($text.Contains('PlanningTabs(')) { $issues.Add('Separate planning tabs reintroduced') }
foreach ($required in 'ShopShelves();','ShopPreview();','ShopRoute();','添加物品','批量选建筑','仅用于按产量目标','供料预设','按库存','按产量','production-targets','全部自动','ChoiceRow(WorkFamilies','ChoiceRow("传送带"','ChoiceRow("分拣器"','放大查看','进料明细','功耗与配船','材料明细','预计备齐','保存蓝图') {
    if (!$shop.Contains($required)) { $issues.Add("Missing shop workbench control $required") }
}
if ($text.Contains('看一体图  →')) { $issues.Add('Shop preview requires an extra step') }
foreach ($entry in 'ProductionControls(theoretical)','ProductionControls(null)','workspace.Accepts(ready.Ticket)','workspace.Accepts(pendingTicket)','ScanBudget.Step(ref samplingSupply,deadline)','"我的超市"','"自己选位置"','BuildTick();','BarTick();','if(TryBeginJob())BuildJob();','"返回重点"','"查看全部  ›"',
        'Go(Page.Locate)','FactoryLocations.Current(site)','LocationTick();','PlanetFactory.onFactoryBuildEntity-=SiteComplete;') {
    if (!$text.Contains($entry)) { $issues.Add("Missing workspace or location action $entry") }
}
# A second click on the page switch must never hit the resample button.
foreach ($entry in 'DiagnosticActions("查看全部  ›",true)','DiagnosticActions("返回重点",false)',
        'ButtonAt(body,caption,24,516+Taller,147,45','ButtonAt(body,"重新采样",180,516+Taller,121,45,Resample',
        'ui.inventoryWindow!=null&&ui.inventoryWindow.active') {
    if (!$text.Contains($entry)) { $issues.Add("Missing diagnosis or marker guard $entry") }
}
# The planet is also read while the panel is closed. Closing it, or going to
# another page, must not throw the findings away.
foreach ($entry in 'ReadScan(false)','ScanBudget.Quiet(deadline)','void Resample()') {
    if (!$text.Contains($entry)) { $issues.Add("Diagnosis only starts once the page is open: $entry") }
}
# Choosing a place on the globe. A whole planet is read in small steps and
# searched on a worker, and nothing of it outlives the planet or the save.
foreach ($entry in 'else if(page==Page.Site)SiteView();','"选位置"','"建在这里"','PickerTick(deadline);','ScanBudget.Step(ref board.Reading,deadline)',
        'ScanBudget.Step(ref run.Reading,ScanBudget.Deadline())','ThreadPool.QueueUserWorkItem(board.Offer.Run)','if(!Here(board.Session)){CloseBoard();','if(OnGround(board.Planet)!=board.Local)',
        'if(!Here(awaiting.Session)){awaiting=null;','ResourceSurveyLive.Visible(','if(Pick==null||e.dragging)return;') {
    if (!$text.Contains($entry)) { $issues.Add("Missing part of choosing a place: $entry") }
}
# A mining field: read in steps, planned on a worker, and built where it was
# drawn. Another place would have no ore under the machines.
foreach ($entry in 'else if(page==Page.Mine)MineView();','MineTick(deadline);','ScanBudget.Step(ref work.Reading,deadline)',
        'ThreadPool.QueueUserWorkItem(work.Task.Run)','if(!Here(mine.Session)||!visible||page!=Page.Mine||!OnGround(mine.Planet)){','if(run.Map==null&&!fixedPlace){','"回矿区规划"','ground.Reserve(t.Plan,t.Machine,t.Pole,t.Far)','Pole=MinePoles()?','Limit,Pole==null?null:wire,','if(run.Order.Batch){LeaveField(run,build,tool);return;}') {
    if (!$text.Contains($entry)) { $issues.Add("Missing part of planning a mining field: $entry") }
}
$minePage = [IO.File]::ReadAllText(($files | Where-Object BaseName -eq MineView).FullName)
if ($minePage.Contains('TurnMine(') -or $minePage.Contains('"建在这里"') -or !$minePage.Contains('"一键部署"')) { $issues.Add('A single field should deploy the best layout directly') }
if (!$minePage.Contains('GroupBy(r=>r.Type)')) { $issues.Add('Group the field list by ore') }
# Both the selector and planning must use the active miner's saved choice.
foreach ($entry in 'Config.Bind("Mining","Miners",MineAim.Ring,','Config.Bind("Mining","LargeMiners",LargeAim.Few,',
        'var now=AimFor(small);','AimFor(machine==GameIds.MiningMachine)','new[]{MineAim.Few,MineAim.Most}') {
    if (!$minePage.Contains($entry)) { $issues.Add("Keep miner preferences separate: $entry") }
}
$build = [IO.File]::ReadAllText(($files | Where-Object BaseName -eq DirectBuild).FullName)
foreach ($undo in 'UndoBuild','StepUndo') {
    if ($build -notmatch ("void " + $undo + "\(\)\{[^}]*!OnGround\(LocalId\)")) { $issues.Add("Check that the planet is loaded before dismantling in $undo") }
}
if (!$minePage.Contains('"撤销上次部署"') -or !$minePage.Contains('UndoBuild();') -or !$minePage.Contains('Here(last.Session)') -or !$minePage.Contains('last.Factory==GameMain.localPlanet.factory')) { $issues.Add('Keep a session- and planet-bound undo for a mine after the 45-second notice closes') }
if ($minePage.Contains('VeinName(row.Type)+"矿区"')) { $issues.Add('Avoid repeating the ore suffix in a construction card') }
if ($text.Contains('pool[i].powerPoint') -or $text.Contains('At=node.powerPoint')) { $issues.Add('Compare power grid links at the ground, not at the tops of the pylons') }
$gameInput = [IO.File]::ReadAllText(($files | Where-Object BaseName -eq GameInput).FullName)
$marker = [IO.File]::ReadAllText(($files | Where-Object BaseName -eq Marker).FullName)
$shopPage = [IO.File]::ReadAllText(($files | Where-Object BaseName -eq ShopLocationView).FullName)
if ($gameInput.Contains('new ManualBehaviour[')) { $issues.Add('Do not allocate a window table on every input frame') }
if (!$marker.Contains('AddComponent<PinLabel>()') -or !$marker.Contains('useGUILayout=false') -or !$marker.Contains('enabled=!visible')) { $issues.Add('Register marker GUI only for an active pin with the panel closed') }
if (!$shopPage.Contains('shopLook=ShopRowsSignature();') -or !$shopPage.Contains('string look=ShopRowsSignature();')) { $issues.Add('Remember the shop view on first draw to skip an unchanged refresh') }
$chrome = [IO.File]::ReadAllText(($files | Where-Object BaseName -eq View).FullName)
if (([regex]::Matches($chrome,'\.fillCenter=false;')).Count -lt 2 -or !$chrome.Contains('AddComponent<PanelShade>()') -or !$chrome.Contains('shade.raycastTarget=true')) { $issues.Add('Skip the covered area in the backdrop, outline and shadow while blocking clicks outside the panel') }
if (!$minePage.Contains('ToggleKind(') -or !$minePage.Contains('MineItems()') -or $minePage.Contains('rows.Length,57') -or $minePage.Contains('slot,102,0')) { $issues.Add('Use collapsible ore headings with one line per field') }
if (!$text.Contains('bool wrong=!Goal(out value);')) { $issues.Add('Empty production must use the same warning as incomplete expressions') }
if (!$text.Contains('FailedFields(')) { $issues.Add('Identify the unbuilt fields after a batch is cancelled') }
if ($text.Contains('Within=Nearby')) { $issues.Add('Do not move the chosen anchor on rejection') }
if (!$text.Contains('SaveFollow(') -or !$text.Contains('RestoreFollow(')) { $issues.Add('An unfinished construction card is lost across reload') }
if (!$text.Contains('ResumeFollow(') -or !$text.Contains('pendingFollow')) { $issues.Add('A construction card loaded before its factory must be deferred') }
if (!$text.Contains('ScanBudget.Step(ref w.Watch.SupplyScan')) { $issues.Add('Tower supply checks need a frame budget') }
if (!$text.Contains('SameStock(')) { $issues.Add('Steady shelves must not trigger a periodic page rebuild') }
if (!$minePage.Contains('Limit=World.Limit') -or !$minePage.Contains('MineSearch.SelectPlan(')) { $issues.Add('Avoid stranding a field above the current blueprint limit') }
if (!$text.Contains('playerMoved')) { $issues.Add('Refresh the globe when the player moves') }
if ($text -match 'SiteSearch ReadGround\(') { $issues.Add('The ground is read in one frame') }
if ($text.Contains('diagnosticsUi.Scan=null')) { $issues.Add('The findings are dropped with the page') }
# Guard the redraw path, including the globe. Selection and sampling own
# the cached arrays. Neither scrolling nor changing a marker re-reads pools.
$views = 'PriorityView','LocationView','LocationRows','ShopLocationView','ShopRowsView','ShopNotice','Globe','GalaxyPage','SiteView','SitePicks','SiteVeins','SiteMap','MineView','MineField','MinePanel','MineBasket'
$seen = @()
foreach ($file in $files | Where-Object { $_.BaseName -in 'DiagnosticSummary','LocationView','ShopLocationView','SiteGlobe','PlanetReport','SitePicker','MineView','MineBatch' }) {
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($file.FullName))
    foreach ($method in $tree.GetRoot().DescendantNodes()) {
        if ($method -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax]) { continue }
        $name = $method.Identifier.ValueText
        if ($name -notin $views) { continue }
        $seen += $name
        if ($method.ToString() -match 'DiagnosticPriority\.Rank|FactoryLocations\.(Read|Scan)|ShopFinder\.|ReadShops\(|\.\w+Pool\b|\.ReadContext\(|\.Sample\(') {
            $issues.Add("Pool scan or new ranking during $name redraw")
        }
        if ($name -eq 'PriorityView' -and [regex]::Matches($method.ToString(),'查看全部').Count -ne 1) {
            $issues.Add('Keep a single show-all action')
        }
    }
}
foreach ($view in $views) { if ($view -notin $seen) { $issues.Add("Missing draw path $view") } }
foreach ($entry in 'else if(page==Page.Structure)StructurePage();','"看结构图"','OpenStructure(id);else ToProduct(id)','SiteTries(plan,run.Wet)','SelectShelf(stock.Item)','定位超市中心','跨星导航至超市','"缺货   ›"','ChooseShop',
        'GroupTitle(g)','Fill(row,Color.clear)','"展开"','"收起明细"','"近 1 分钟 "','需求槽 · 慎取',
        '也跟着停工，先补','出料口堵住了','估计少产','issue.Affected','ScanBudget.Deadline()',
        'ScanBudget.Step(ref locating,deadline)','ScanBudget.Step(ref worldRead,deadline)',
        'ScanBudget.Step(ref diagnosticSample,deadline)','ScanBudget.Step(ref inventoryRead,deadline)',
        'ScanBudget.Step(ref reading,deadline)','ScanBudget.Step(ref shopRead,deadline)','ScanBudget.Step(ref indexing,waiting?deadline:ScanBudget.Quiet(deadline))','ScanBudget.Step(ref fetching,deadline)','ShopIndexTick(deadline)','shopList=new ShopEntry[0];shopRow=0;','ShopNotice(details','FetchPart(part.Key,part.Value)',
        'WatchPlacement(pendingShelves)','WatchSavedShop(e)','page==Page.Locate&&!locatingShops',
        'PlanSpec.Parse(job.Spec).Orders.Keys.ToArray():shelves','WatchPlacement(run.Shelves)','distance/GalaxyData.LY') {
    if (!$text.Contains($entry)) { $issues.Add("Missing location or diagnosis behavior $entry") }
}
if ($issues.Count) { throw ($issues -join [Environment]::NewLine) }
"UI checks OK. $($files.Count) source files, $coordinates geometry arguments, $($pages.Count) pages."
