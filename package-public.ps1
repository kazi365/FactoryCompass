param([string]$GameRoot='', [switch]$CheckOnly)
$ErrorActionPreference='Stop'
$python=(Get-Command python -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$flags=@()
if($GameRoot){$flags+=@('--game-root',$GameRoot)}
if($CheckOnly){$flags+='--check-only'}
& $python (Join-Path $PSScriptRoot 'package-public.py') @flags
if($LASTEXITCODE){throw "Public release failed ($LASTEXITCODE)"}
