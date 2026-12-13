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
if ((Get-FileHash "$deps/Neo.dll").Hash -ne (Get-FileHash $overlay).Hash) {
    throw 'Rebuild SmartAccount.Tests.csproj in Release. Its Neo.dll differs from the overlay.'
}
if (Get-ChildItem -LiteralPath $Work -Force) { throw 'An empty temporary directory is required.' }
Copy-Item -LiteralPath $installed -Destination $runtime -Recurse
$files = @('Neo.dll', 'Neo.Json.dll', 'Neo.IO.dll', 'Neo.Extensions.dll', 'Neo.VM.dll',
    'Akka.dll', 'uov_is_pkc.dll', 'Microsoft.Bcl.Cryptography.dll', 'Microsoft.IdentityModel.Tokens.dll',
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
# Use just the corresponding upstream toolkit update, leaving consensus and RPC untouched.
# Recompile the matching RPC client because KeyPair.PublicKey is now a property.
git -C $nodeSource archive --format=zip -o "$Work/client.zip" $clientRevision plugins/RpcClient
Expand-Archive -LiteralPath "$Work/client.zip" -DestinationPath $Work
git -C $source archive --format=zip -o "$Work/src.zip" $revision src/bctklib src/neoxp
git -C $source diff --output="$Work/compat.diff" "$adapter^" $adapter -- src/bctklib/persistence src/bctklib/smart-contract
Expand-Archive -LiteralPath "$Work/src.zip" -DestinationPath $Work
Push-Location $Work
try { git apply --no-index --ignore-space-change compat.diff } finally { Pop-Location }

# Bind to local binaries without resolving another Neo version from NuGet.
$refs = Get-ChildItem $runtime -File -Filter '*.dll' |
    Where-Object { $_.Name -notin ('bctklib.dll','neoxp.dll','uov_is_pkc.dll') } |
    ForEach-Object {
        '<Reference Include="'+$_.BaseName+'"><HintPath>'+[Security.SecurityElement]::Escape($_.FullName)+'</HintPath><Private>false</Private></Reference>'
    }
foreach ($proj in 'RpcClient','bctklib','neoxp') {
    $projectDir = if ($proj -eq 'RpcClient') { "$Work/plugins/RpcClient" } else { "$Work/src/$proj" }
    $assemblies = if ($proj -eq 'RpcClient') { $refs | Where-Object { $_ -notlike '*Include="RpcClient"*' } } else { $refs }
    $extra = if ($proj -eq 'neoxp') { '<ProjectReference Include="../bctklib/bctklib.csproj"/>' } else { '' }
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
dotnet build "$Work/src/neoxp/neoxp.csproj" -c Release -o "$Work/build" --nologo
foreach ($lib in 'bctklib.dll','neoxp.dll') {
    Copy-Item -LiteralPath "$Work/build/$lib" -Destination $runtime -Force
}
