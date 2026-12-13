using namespace System.Reflection.Metadata
using namespace System.Reflection.Metadata.Ecma335
using namespace System.Reflection.PortableExecutable

param([Parameter(Mandatory)][string]$Image)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Resolve-FrameworkCall([MetadataReader]$Reader, [byte[]]$IL, [int]$Offset) {
    if ($IL[$Offset] -ne 40) { throw "Expected call at offset $Offset" }
    $token = [BitConverter]::ToUInt32($IL, $Offset + 1)
    if (($token -shr 24) -ne 10) { throw "Expected a MemberRef" }
    $member = $Reader.GetMemberReference([MetadataTokens]::MemberReferenceHandle($token -band 0xffffff))
    $type = $Reader.GetTypeReference([TypeReferenceHandle]$member.Parent)
    $assembly = $Reader.GetAssemblyReference([AssemblyReferenceHandle]$type.ResolutionScope)
    if ($Reader.GetString($assembly.Name) -cne 'System.Runtime' -or
        [Convert]::ToHexString($Reader.GetBlobBytes($assembly.PublicKeyOrToken)) -cne 'B03F5F7F11D50A3A') {
        throw "Expected a System.Runtime member"
    }
    $name = $Reader.GetString($type.Namespace) + '.' + $Reader.GetString($type.Name)
    return $name + '.' + $Reader.GetString($member.Name) + '/' + [Convert]::ToHexString($Reader.GetBlobBytes($member.Signature))
}

# Read the metadata and IL from the very same bytes used for the receipt.
$bytes = [IO.File]::ReadAllBytes($Image)
$stream = [IO.MemoryStream]::new($bytes, $false)
$pe = [PEReader]::new($stream)
try {
    $reader = [PEReaderExtensions]::GetMetadataReader($pe)
    if ($reader.GetString($reader.GetAssemblyDefinition().Name) -cne 'Neo') { throw "Expected Neo assembly" }
    $methods = @{}
    $owners = 0
    foreach ($handle in $reader.TypeDefinitions) {
        $type = $reader.GetTypeDefinition($handle)
        if ($reader.GetString($type.Namespace) -cne 'Neo.SmartContract.Native' -or
            $reader.GetString($type.Name) -cne 'SmartAccountProtocol') { continue }
        $owners++
        foreach ($id in $type.GetMethods()) {
            $method = $reader.GetMethodDefinition($id)
            $name = $reader.GetString($method.Name)
            if ($name -cnotin 'MatchesQuorum', 'DataPushSize', 'ComputeEffectiveTimelockBlocks') { continue }
            if ($methods.ContainsKey($name) -or !($method.Attributes -band [Reflection.MethodAttributes]::Static) -or
                $method.ImplAttributes -ne [Reflection.MethodImplAttributes]::IL) { throw "Unexpected method $name" }
            $body = [PEReaderExtensions]::GetMethodBody($pe, $method.RelativeVirtualAddress)
            if ($body.ExceptionRegions.Length -ne 0) { throw "Unexpected exception handlers for $name" }
            $il = $body.GetILBytes()
            $locals = ''
            if (!$body.LocalSignature.IsNil) {
                $locals = [Convert]::ToHexString($reader.GetBlobBytes($reader.GetStandaloneSignature($body.LocalSignature).Signature))
            }
            $call = switch ($name) {
                MatchesQuorum { Resolve-FrameworkCall $reader $il 9 }
                ComputeEffectiveTimelockBlocks { Resolve-FrameworkCall $reader $il 35 }
                default { '' }
            }
            $methods[$name] = @{
                signature = [Convert]::ToHexString($reader.GetBlobBytes($method.Signature))
                locals = $locals
                maxStack = $body.MaxStack
                il = [Convert]::ToHexString($il)
                call = $call
            }
        }
    }
    if ($owners -ne 1 -or $methods.Count -ne 3) { throw "Expected one SmartAccountProtocol and three method bodies" }
    @{
        imageSha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
        methods = $methods
    } | ConvertTo-Json -Depth 4 -Compress
} finally {
    $pe.Dispose()
    $stream.Dispose()
}
