# Rebuild the Neo Express host and its RPC client against the exact tested overlay.
# The host is temporary. No files are written to either source checkout.
param([Parameter(Mandatory)][string]$Work)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$source = $env:NEO_EXPRESS_SOURCE ?? (Join-Path $root '../../neo-express')
$nodeSource = $env:NEO_NODE_SOURCE ?? (Join-Path $root '../../neo-node')
$clientRevision = '7313f8087724e1de4caa88edd2ada58c1fe54abc'
$revision = '3373db93ddc7c3e7abb52cdec73fad89103f4208'
$adapter = '183f2a4d95655c041423b56f3a6cba0f53cb5dfe'
$installed = Join-Path $HOME '.dotnet/tools/.store/neo.express/3.10.1/neo.express/3.10.1/tools/net10.0/any'
$runtime = Join-Path $Work 'runtime'
$deps = Join-Path $root 'tests/SmartAccount.Native.Tests/bin/Release/net10.0'
$overlay = Join-Path $root 'contracts/native/bin/Release/net10.0/Neo.dll'
if ($env:NEO_EXPRESS_ARTIFACTS) {
    $deps = Join-Path $env:NEO_EXPRESS_ARTIFACTS 'bin/SmartAccount.Tests/release'
    $overlay = Join-Path $env:NEO_EXPRESS_ARTIFACTS 'bin/Neo/release/Neo.dll'
}
$nodeDigest = (Get-FileHash -LiteralPath $overlay).Hash
if ((Get-FileHash -LiteralPath "$deps/node/Neo.dll").Hash -ne $nodeDigest) {
    throw 'Rebuild SmartAccount.Tests.csproj in Release. Its staged node library differs from the overlay.'
}
if ((Get-FileHash -LiteralPath "$deps/Neo.dll").Hash -eq $nodeDigest) {
    throw 'The production overlay and the instrumented test library must be separate builds.'
}
if (Get-ChildItem -LiteralPath $Work -Force) { throw 'An empty temporary directory is required.' }
Copy-Item -LiteralPath $installed -Destination $runtime -Recurse
Copy-Item -LiteralPath $overlay -Destination $runtime -Force
if ((Get-FileHash -LiteralPath "$runtime/Neo.dll").Hash -ne $nodeDigest) {
    throw 'The selected node library changed during staging.'
}
$nodeDir = Split-Path -Parent $overlay
foreach ($name in 'uov_is_pkc.dll','neo_sqisign_i.dll','SQIsign.LICENSE','SQIsign.NOTICE') {
    Copy-Item -LiteralPath "$nodeDir/$name" -Destination $runtime -Force
    if ((Get-FileHash -LiteralPath "$runtime/$name").Hash -ne (Get-FileHash -LiteralPath "$nodeDir/$name").Hash) {
        throw "Staged native dependency differs from production output: $name"
    }
}
$files = @('Neo.Json.dll', 'Neo.IO.dll', 'Neo.Extensions.dll', 'Neo.VM.dll',
    'Akka.dll', 'Microsoft.Bcl.Cryptography.dll', 'Microsoft.IdentityModel.Tokens.dll',
    'Microsoft.IdentityModel.Abstractions.dll', 'Microsoft.IdentityModel.Logging.dll',
    'Serilog.dll', 'Newtonsoft.Json.dll', 'System.IO.Hashing.dll')
foreach ($name in $files) {
    Copy-Item -LiteralPath "$deps/$name" -Destination $runtime -Force
}
$manifest = Join-Path $runtime 'neoxp.deps.json'
$def = Get-Content $manifest -Raw | ConvertFrom-Json -AsHashtable
$def.targets['.NETCoreApp,Version=v10.0']['neoxp/3.10.1'].runtime['Microsoft.Bcl.Cryptography.dll'] = @{}
$def | ConvertTo-Json -Depth 50 | Set-Content -LiteralPath $manifest -Encoding utf8NoBOM

# New core interfaces take Find(..., skip) and PostExecuteInstruction(..., RunStats).
# Every Iara node uses the matching consensus plugin.
# Recompile the matching RPC client because KeyPair.PublicKey is now a property.
git -C $nodeSource archive --format=zip -o "$Work/client.zip" $clientRevision plugins/RpcClient
Expand-Archive -LiteralPath "$Work/client.zip" -DestinationPath $Work
git -C $nodeSource archive --format=zip -o "$Work/dbft.zip" $clientRevision plugins/DBFTPlugin plugins/PluginHelper
Expand-Archive -LiteralPath "$Work/dbft.zip" -DestinationPath $Work -Force
Push-Location $Work
try { git apply --no-index --ignore-space-change "$root/contracts/native/Runtime/DBFTPlugin.patch" }
finally { Pop-Location }
git -C $source archive --format=zip -o "$Work/src.zip" $revision src/bctklib src/neoxp
git -C $source diff --output="$Work/compat.diff" "$adapter^" $adapter -- src/bctklib/persistence src/bctklib/smart-contract
Expand-Archive -LiteralPath "$Work/src.zip" -DestinationPath $Work
Push-Location $Work
try { git apply --no-index --ignore-space-change compat.diff } finally { Pop-Location }

# Bind to local binaries without resolving another Neo version from NuGet.
$refs = Get-ChildItem $runtime -File -Filter '*.dll' |
    Where-Object { $_.Name -notin ('bctklib.dll','neoxp.dll','uov_is_pkc.dll','neo_sqisign_i.dll') } |
    ForEach-Object {
        '<Reference Include="'+$_.BaseName+'"><HintPath>'+[Security.SecurityElement]::Escape($_.FullName)+'</HintPath><Private>false</Private></Reference>'
    }
$projects = @('RpcClient','bctklib','neoxp','DBFTPlugin')
foreach ($proj in $projects) {
    $projectDir = if ($proj -in 'RpcClient','DBFTPlugin') { "$Work/plugins/$proj" } else { "$Work/src/$proj" }
    $assemblies = $refs | Where-Object { $_ -notlike "*Include=`"$proj`"*" }
    $extra = switch ($proj) {
        'neoxp' { '<ProjectReference Include="../bctklib/bctklib.csproj"/>' }
        'DBFTPlugin' { '<Compile Include="../PluginHelper/PluginHelper.cs"/>' }
        default { '' }
    }
    $type = if ($proj -eq 'neoxp') { 'Exe' } else { 'Library' }
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework><OutputType>$type</OutputType>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks><ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable><Version>3.10.1</Version>
  </PropertyGroup>
  <ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App"/>$extra $assemblies</ItemGroup>
</Project>
"@ | Set-Content "$projectDir/$proj.csproj" -Encoding utf8NoBOM
}
# The archived source has no Git metadata for the version source generator.
(Get-Content "$Work/src/neoxp/Program.cs" -Raw).Replace('ThisAssembly.AssemblyInformationalVersion','"3.10.1.18+3373db93dd.local"') |
    Set-Content "$Work/src/neoxp/Program.cs" -Encoding utf8NoBOM
(Get-Content "$Work/src/bctklib/models/ToolkitWallet.cs" -Raw).Replace('ThisAssembly.AssemblyFileVersion','"3.10.1.18"') |
    Set-Content "$Work/src/bctklib/models/ToolkitWallet.cs" -Encoding utf8NoBOM
dotnet build "$Work/plugins/RpcClient/RpcClient.csproj" -c Release -o "$Work/client-build" --nologo
Copy-Item -LiteralPath "$Work/client-build/RpcClient.dll" -Destination $runtime -Force
dotnet build "$Work/plugins/DBFTPlugin/DBFTPlugin.csproj" -c Release -o "$Work/dbft-build" -p:DefineConstants=NEO_EXPRESS_TEST --nologo
Copy-Item -LiteralPath "$Work/dbft-build/DBFTPlugin.dll" -Destination $runtime -Force
dotnet build "$Work/src/neoxp/neoxp.csproj" -c Release -o "$Work/build" --nologo
foreach ($lib in 'bctklib.dll','neoxp.dll') {
    Copy-Item -LiteralPath "$Work/build/$lib" -Destination $runtime -Force
}
