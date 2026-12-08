// Copyright (C) 2015-2026 The Neo Project.
//
// ContractRunArgumentTests.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using FluentAssertions;
using Neo;
using Neo.BlockchainToolkit;
using Neo.SmartContract;
using NeoExpress;
using Xunit;

namespace test.workflowvalidation;

public class ContractRunArgumentTests
{
    static readonly ContractParameterParser parser = new(ProtocolSettings.Default);

    [Theory]
    [InlineData("0x0102", new byte[] { 0x01, 0x02 })]
    [InlineData("0xff", new byte[] { 0xff })]
    [InlineData("0x0102030405060708", new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08 })]
    [InlineData("0xffffffffffffffff", new byte[] { 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff })]
    [InlineData("0x010203040506070809", new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09 })]
    public void ConvertArg_parses_hex_as_byte_array(string arg, byte[] expected)
    {
        var param = TransactionExecutor.ConvertArg(arg, parser);

        param.Type.Should().Be(ContractParameterType.ByteArray);
        ((byte[])param.Value).Should().Equal(expected);
    }

    [Fact]
    public void ConvertArg_parses_json_object()
    {
        var param = TransactionExecutor.ConvertArg("{\"type\":\"Integer\",\"value\":\"5\"}", parser);

        param.Type.Should().Be(ContractParameterType.Integer);
        param.Value.Should().Be(new System.Numerics.BigInteger(5));
    }
}
