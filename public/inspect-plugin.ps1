param([Parameter(Mandatory)][string]$File, [string]$ExpectedVersion, [ValidateSet('Manual','Thunderstore')][string]$Channel)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Reflection.Metadata
$stream=[IO.File]::OpenRead((Resolve-Path -LiteralPath $File).Path)
try {
    $pe=[System.Reflection.PortableExecutable.PEReader]::new($stream)
    try {
        $metadata=[System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        $name=$metadata.GetString($metadata.GetAssemblyDefinition().Name)
        if($name -cne 'FactoryCompass'){throw "Unexpected assembly identity"}
        if($ExpectedVersion){
            $version=$metadata.GetAssemblyDefinition().Version.ToString()
            $info=[Diagnostics.FileVersionInfo]::GetVersionInfo($stream.Name)
            if($version -ne "$ExpectedVersion.0" -or $info.FileVersion -ne $version -or $info.ProductVersion -ne $ExpectedVersion){
                throw "Assembly, file or product version differs from $ExpectedVersion"
            }
        }
        if($Channel){
            $methods = foreach ($handle in $metadata.MethodDefinitions) {
                $metadata.GetString($metadata.GetMethodDefinition($handle).Name)
            }
            foreach ($method in 'DownloadUpdateRoutine','LaunchSwap') {
                if (($methods -ccontains $method) -ne ($Channel -eq 'Manual')) {
                    throw "Wrong update capabilities for $Channel ($method)"
                }
            }
        }
        if($metadata.ManifestResources.Count -ne 0 -or $pe.PEHeaders.CorHeader.ResourcesDirectory.Size -ne 0){
            throw 'Public DLL contains managed resources. Rebuild with -Public.'
        }
        foreach($row in $pe.ReadDebugDirectory()){
            if($row.Type.ToString() -in 'CodeView','EmbeddedPortablePdb'){throw 'Debug data in public DLL'}
        }
        Write-Output "PE verified: $name, 0 manifest resources, 0 managed resource bytes, no embedded symbols."
    } finally { $pe.Dispose() }
} finally { $stream.Dispose() }
