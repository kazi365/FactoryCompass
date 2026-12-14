# Run separately from the unchanged production and blueprint regression suite.
# Requires PowerShell 7 with its bundled Roslyn runtime. Never launches DSP.
param([string]$Source=(Join-Path (Split-Path $PSScriptRoot -Parent) 'src'))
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
$files = @(Get-ChildItem -LiteralPath $Source -Filter '*.cs' -File)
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
if ($pages.Count -ne 26) { $issues.Add("Unexpected page count $($pages.Count)") }
foreach ($page in $pages) {
    if ($page -ne 'Home' -and $text -notmatch "\b(?:Go|OpenTask)\(Page\.$page\b") { $issues.Add("Missing entry $page") }
}
foreach ($ref in [regex]::Matches($text,'\bPage\.(\w+)')) {
    if ($ref.Groups[1].Value -notin $pages) { $issues.Add("Residual reference $ref") }
}
if ($text -match 'LineDrawer|\bTuning\s*\(|计算设置') { $issues.Add('Retired settings or drawer found') }
if ($text -notmatch 'Center\(body,"来源",1002,') { $issues.Add('Supply source column moved') }
if ($text -notmatch 'KeyCode\.Escape\)\)\s*\{\s*VFInput\.UseEscape\(\);\s*Back\(\)') { $issues.Add('Escape no longer uses Back') }
foreach ($tab in '图纸预览','物流与布局','配方与物料','方案对比','工厂诊断','星球供需','施工验收','科技建议') {
    if (!$text.Contains('"' + $tab + '"')) { $issues.Add("Missing panel $tab") }
}
if ($issues.Count) { throw ($issues -join [Environment]::NewLine) }
"UI checks OK. $($files.Count) source files, $coordinates geometry arguments, $($pages.Count) pages."
