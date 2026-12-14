// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.SmartContract.Native;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class UT_CryptoLib_Build
{
    private static HashSet<string> ReadMembers(string path)
    {
        using var stream = File.OpenRead(path);
        using var image = new PEReader(stream);
        var metadata = image.GetMetadataReader();
        Assert.AreEqual("Neo", metadata.GetString(metadata.GetAssemblyDefinition().Name));
        var names = metadata.TypeDefinitions.Select(handle => metadata.GetString(metadata.GetTypeDefinition(handle).Name));
        return names.Concat(metadata.MethodDefinitions.Select(handle => metadata.GetString(metadata.GetMethodDefinition(handle).Name)))
            .ToHashSet(StringComparer.Ordinal);
    }

    [TestMethod]
    public void NodeOmitsTestRegistryAndMatchesFeatureProfile()
    {
        var fixture = ReadMembers(typeof(CryptoLib).Assembly.Location);
        var node = ReadMembers(Path.Combine(AppContext.BaseDirectory, "node", "Neo.dll"));
        foreach (var name in new[] {
            "RegisterSchemeForTesting", "ScopedSchemeRegistration",
            "get_SchemeStatusOverride", "set_SchemeStatusOverride", "get_StatusOverride", "set_StatusOverride"
        })
        {
            Assert.Contains(name, fixture, $"Missing test hook {name}.");
            Assert.DoesNotContain(name, node, $"Node contains test hook {name}.");
        }
#if SMARTACCOUNT_PAYMASTER
        const bool paymaster = true;
#else
        const bool paymaster = false;
#endif
        Assert.AreEqual(paymaster, fixture.Contains("PaymasterCandidate"));
        Assert.AreEqual(paymaster, node.Contains("PaymasterCandidate"));
    }
}
