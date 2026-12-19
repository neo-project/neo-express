// Copyright (C) 2015-2026 The Neo Project.
//
// TokenEqualityComparerTests.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using FluentAssertions;
using Neo;
using Neo.BlockchainToolkit.Plugins;
using System;
using System.Collections.Generic;
using Xunit;

namespace test.bctklib;

public class TokenEqualityComparerTests
{
    [Fact]
    public void Matches_equal_script_hash_and_sliced_token_bytes()
    {
        var comparer = ToolkitRpcServer.TokenEqualityComparer.Instance;
        var hash = UInt160.Parse("0x0102030405060708090a0b0c0d0e0f1011121314");
        var left = (hash, (ReadOnlyMemory<byte>)new byte[] { 0x01, 0x02, 0x03 });
        var right = (hash, new byte[] { 0xaa, 0x01, 0x02, 0x03, 0xbb }.AsMemory(1, 3));

        comparer.Equals(left, right).Should().BeTrue();
        comparer.GetHashCode(left).Should().Be(comparer.GetHashCode(right));

        var map = new Dictionary<(UInt160 scriptHash, ReadOnlyMemory<byte> tokenId), int>(comparer)
        {
            [left] = 42
        };
        map[right].Should().Be(42);
    }

    [Fact]
    public void Distinguishes_different_script_hashes_or_token_bytes()
    {
        var comparer = ToolkitRpcServer.TokenEqualityComparer.Instance;
        var hashA = UInt160.Parse("0x0102030405060708090a0b0c0d0e0f1011121314");
        var hashB = UInt160.Parse("0x2102030405060708090a0b0c0d0e0f1011121314");
        var tokenA = new byte[] { 0x01, 0x02 };
        var tokenB = new byte[] { 0x01, 0x03 };

        comparer.Equals((hashA, tokenA), (hashB, tokenA)).Should().BeFalse();
        comparer.Equals((hashA, tokenA), (hashA, tokenB)).Should().BeFalse();
        comparer.Equals((hashA, tokenA), (hashA, Array.Empty<byte>())).Should().BeFalse();
    }
}
