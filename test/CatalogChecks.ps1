$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'ResolveSources.ps1')
$src = (Get-FactorySources).ByName['Blueprints']
$csc=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$parent=[IO.Path]::GetFullPath($PSScriptRoot)
$dir=Join-Path $parent ('catalog-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir | Out-Null
try {
    $fixture="1"+[char]9+"sample.txt"+[char]9+"1"+[char]9+"test"+([string][char]9)*4+"1"+([string][char]9)*7+"hash"
    foreach($mode in 'absent','empty','index','public'){
        $exe=Join-Path $dir "$mode.exe"
        $options=@()
        if($mode -eq 'public'){$options+='/define:PUBLIC_RELEASE'}
        if($mode -in 'empty','index'){
            $file=Join-Path $dir "$mode.tsv"
            if($mode -eq 'empty'){[IO.File]::WriteAllText($file,'')}else{[IO.File]::WriteAllText($file,$fixture)}
            $options+="/resource:$file,FactoryCompass.Catalog"
        }
        & $csc /nologo /codepage:65001 /target:exe "/out:$exe" @options $src "$PSScriptRoot\CatalogChecks.cs"
        if($LASTEXITCODE){throw "catalog compiler $mode"}
        & $exe "$dir\$mode" $mode
        if($LASTEXITCODE){throw "catalog checks $mode"}
    }
} finally {
    $target=(Resolve-Path -LiteralPath $dir).Path
    if([IO.Path]::GetDirectoryName($target) -ne $parent -or [IO.Path]::GetFileName($target) -notmatch '^catalog-[0-9a-f]{32}$'){throw "Unexpected test path"}
    Remove-Item -LiteralPath $target -Recurse -Force
}
