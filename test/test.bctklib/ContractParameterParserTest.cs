// Copyright (C) 2015-2026 The Neo Project.
//
// ContractParameterParserTest.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using FluentAssertions;
using Neo;
using Neo.BlockchainToolkit;
using Neo.Cryptography.ECC;
using Neo.Extensions;
using Neo.SmartContract;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Xunit;


namespace test.bctklib
{
    public class ContractParameterParserTest
    {
        readonly byte DEFAULT_ADDRESS_VERSION = Neo.ProtocolSettings.Default.AddressVersion;

        [Fact]
        public void ParseObjectParameter_bytearray_base64()
        {
            var value = "9WPqQLwoPU0OBcSOowWz8qBzQO8=";
            var expected = Convert.FromBase64String(value);
            var json = new JObject()
            {
                ["type"] = "ByteArray",
                ["value"] = value
            };
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseObjectParameter(json);
            param.Type.Should().Be(ContractParameterType.ByteArray);
            param.Value.Should().BeOfType<byte[]>();
            ((byte[])param.Value).AsSpan().SequenceEqual(expected).Should().BeTrue();
        }

        [Fact]
        public void ParseObjectParameter_bytearray_large_base64()
        {
            // The decode buffer is sized from the input string length. A large value
            // must be decoded on the heap; the previous stackalloc overflowed the stack.
            var expected = new byte[4 * 1024 * 1024];
            var value = Convert.ToBase64String(expected);
            var json = new JObject()
            {
                ["type"] = "ByteArray",
                ["value"] = value
            };
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseObjectParameter(json);
            param.Type.Should().Be(ContractParameterType.ByteArray);
            param.Value.Should().BeOfType<byte[]>();
            ((byte[])param.Value).Length.Should().Be(expected.Length);
            ((byte[])param.Value).AsSpan().SequenceEqual(expected).Should().BeTrue();
        }

        [Fact]
        public void ParseObjectParameter_bytearray_hex()
        {
            var value = "0xbcbbcd38fb0c097be28e6aef0177f5d65534eb3b";
            var expected = Convert.FromHexString(value.AsSpan(2));
            var json = new JObject()
            {
                ["type"] = "ByteArray",
                ["value"] = value
            };
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseObjectParameter(json);
            param.Type.Should().Be(ContractParameterType.ByteArray);
            param.Value.Should().BeOfType<byte[]>();
            ((byte[])param.Value).AsSpan().SequenceEqual(expected).Should().BeTrue();
        }

        [Fact]
        public void ParseObjectParameter_bytearray_uppercase_hex_prefix()
        {
            var value = "0XBCBBCD38FB0C097BE28E6AEF0177F5D65534EB3B";
            var expected = Convert.FromHexString(value.AsSpan(2));
            var json = new JObject()
            {
                ["type"] = "ByteArray",
                ["value"] = value
            };
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseObjectParameter(json);
            param.Type.Should().Be(ContractParameterType.ByteArray);
            param.Value.Should().BeOfType<byte[]>();
            ((byte[])param.Value).AsSpan().SequenceEqual(expected).Should().BeTrue();
        }

        // A 0x-prefixed hex string with an odd byte count has a length that is a
        // multiple of four and only base64 alphabet characters, so it is also
        // well-formed base64. The hex prefix must still win.
        [Theory]
        [InlineData("ByteArray", "0x01")]
        [InlineData("ByteArray", "0x010203")]
        [InlineData("ByteArray", "0X0A0B0C")]
        [InlineData("ByteArray", "0x0233de3496d32b8ea6ab5fb925d16009d05e41c109a129aa5b0be3db2809946ba8")]
        [InlineData("Signature", "0x010203")]
        public void ParseObjectParameter_binary_hex_odd_byte_count(string type, string value)
        {
            var expected = Convert.FromHexString(value.AsSpan(2));
            var json = new JObject()
            {
                ["type"] = type,
                ["value"] = value
            };
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseObjectParameter(json);
            param.Value.Should().BeOfType<byte[]>();
            ((byte[])param.Value).Should().Equal(expected);
        }

        [Fact]
        public void ParseObjectParameter_publickey()
        {
            const string value = "0233DE3496D32B8EA6AB5FB925D16009D05E41C109A129AA5B0BE3DB2809946BA8";
            var json = new JObject()
            {
                ["type"] = "PublicKey",
                ["value"] = value
            };

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseObjectParameter(json);

            param.Type.Should().Be(ContractParameterType.PublicKey);
            param.Value.Should().BeOfType<ECPoint>();
            param.Value.Should().Be(ECPoint.Parse(value, ECCurve.Secp256r1));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("not-a-public-key")]
        public void ParseObjectParameter_publickey_reports_malformed_values(string? value)
        {
            var json = new JObject()
            {
                ["type"] = "PublicKey",
                ["value"] = value == null ? JValue.CreateNull() : new JValue(value)
            };
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);

            var action = () => parser.ParseObjectParameter(json);

            action.Should().Throw<FormatException>()
                .WithMessage("*PublicKey*");
        }

        [Fact]
        public void TestParseStringParameter_string()
        {
            const string expected = "string-value";
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseStringParameter(expected);
            param.Type.Should().Be(ContractParameterType.String);
            param.Value.Should().Be(expected);
        }

        [Fact]
        public void TestParseStringParameter_empty_string()
        {
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseStringParameter(string.Empty);
            param.Type.Should().Be(ContractParameterType.String);
            param.Value.Should().Be(string.Empty);
        }

        [Fact]
        public void TestParseStringParameter_at_account()
        {
            const string account = "test-account";
            var expectedValue = UInt160.Parse("30f41a14ca6019038b055b585d002b287b5fdd47");
            var accounts = new Dictionary<string, UInt160>
            {
                { account, expectedValue }
            };
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, tryGetAccount: accounts.TryGetValue);
            var param = parser.ParseStringParameter($"@{account}");
            param.Type.Should().Be(ContractParameterType.Hash160);
            param.Value.Should().Be(expectedValue);
        }

        [Fact]
        public void TestParseStringParameter_at_account_missing()
        {
            const string account = "test-account";
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseStringParameter($"@{account}");
            param.Type.Should().Be(ContractParameterType.String);
            param.Value.Should().Be($"@{account}");
        }

        [Fact]
        public void TestParseStringParameter_at_address()
        {
            var expectedValue = UInt160.Parse("30f41a14ca6019038b055b585d002b287b5fdd47");
            var address = Neo.Wallets.Helper.ToAddress(expectedValue, DEFAULT_ADDRESS_VERSION);
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseStringParameter($"@{address}");
            param.Type.Should().Be(ContractParameterType.Hash160);
            param.Value.Should().Be(expectedValue);
        }


        [Fact]
        public void TestParseStringParameter_at_address_fallthru()
        {
            var uint160 = UInt160.Parse("30f41a14ca6019038b055b585d002b287b5fdd47");
            var address = Neo.Wallets.Helper.ToAddress(uint160, DEFAULT_ADDRESS_VERSION);
            var expected = string.Concat("@", address.AsSpan(0, address.Length - 1));

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseStringParameter(expected);
            param.Type.Should().Be(ContractParameterType.String);
            param.Value.Should().Be(expected);
        }

        [Fact]
        public void TestParseStringParameter_hash_uint160()
        {
            const string hashString = "30f41a14ca6019038b055b585d002b287b5fdd47";
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseStringParameter($"#{hashString}");
            param.Type.Should().Be(ContractParameterType.Hash160);
            param.Value.Should().Be(UInt160.Parse(hashString));
        }

        [Fact]
        public void TestParseStringParameter_hash_uint160_fail()
        {
            const string hashString = "#30f41a14ca6019038b055b585d002b287b5fdd4";
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseStringParameter(hashString);
            param.Type.Should().Be(ContractParameterType.String);
            param.Value.Should().Be(hashString);
        }

        [Fact]
        public void TestParseStringParameter_hash_uint256()
        {
            const string hashString = "0a372ac8f778eeebb1ccdbb250fe596b83d1d1b9f366d71dfd4c53956bed5cce";
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseStringParameter($"#{hashString}");
            param.Type.Should().Be(ContractParameterType.Hash256);
            param.Value.Should().Be(UInt256.Parse(hashString));
        }

        [Fact]
        public void TestParseStringParameter_hash_uint256_fail()
        {
            const string hashString = "#a372ac8f778eeebb1ccdbb250fe596b83d1d1b9f366d71dfd4c53956bed5cce";
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseStringParameter(hashString);
            param.Type.Should().Be(ContractParameterType.String);
            param.Value.Should().Be(hashString);
        }

        [Fact]
        public void TestParseStringParameter_hexstring()
        {
            const string hexstring = "0xbcbbcd38fb0c097be28e6aef0177f5d65534eb3b";
            var expected = Convert.FromHexString(hexstring.AsSpan()[2..]);
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseStringParameter(hexstring);
            param.Type.Should().Be(ContractParameterType.ByteArray);
            param.Value.Should().BeEquivalentTo(expected);
        }

        [Fact]
        public void TestParseStringParameter_uppercase_hex_prefix()
        {
            const string hexstring = "0XBCBBCD38FB0C097BE28E6AEF0177F5D65534EB3B";
            var expected = Convert.FromHexString(hexstring.AsSpan()[2..]);
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseStringParameter(hexstring);
            param.Type.Should().Be(ContractParameterType.ByteArray);
            param.Value.Should().BeEquivalentTo(expected);
        }

        static string FakeRootPath()
        {
            return RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? @"x:\fakepath" : "/fakepath";
        }

        [Fact]
        public void TestParseStringParameter_hash_script()
        {
            const string contractName = "test-contract";
            var expectedValue = UInt160.Parse("30f41a14ca6019038b055b585d002b287b5fdd47");

            var contracts = new Dictionary<string, UInt160>()
            {
                { contractName, expectedValue }
            };

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, tryGetContract: contracts.TryGetValue);
            var param = parser.ParseStringParameter($"#{contractName}");
            param.Type.Should().Be(ContractParameterType.Hash160);
            param.Value.Should().Be(expectedValue);
        }

        [Fact]
        public void TestParseStringParameter_hash_script_native_case_match()
        {
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseStringParameter("#OracleContract");
            param.Type.Should().Be(ContractParameterType.Hash160);
            param.Value.Should().Be(Neo.SmartContract.Native.NativeContract.Oracle.Hash);
        }

        [Fact]
        public void TestParseStringParameter_hash_script_native_case_mismatch()
        {
            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseStringParameter("#oraclecontract");
            param.Type.Should().Be(ContractParameterType.Hash160);
            param.Value.Should().Be(Neo.SmartContract.Native.NativeContract.Oracle.Hash);
        }

        [Fact]
        public void TestParseStringParameter_hex_string()
        {
            var expectedValue = new byte[] {
                0x01, 0x02, 0x03, 0x04,
                0x05, 0x06, 0x07, 0x08,
                0x09, 0x0a, 0x0b, 0x0c,
                0x0d, 0x0e, 0x0f, 0x10,
                0x11, 0x12, 0x13, 0x14,
                0x15, 0x16, 0x17, 0x18,
                0x19, 0x1a, 0x1b, 0x1c,
                0x1d, 0x1e, 0x1f, 0x20 };

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION);
            var param = parser.ParseStringParameter($"0x{expectedValue.ToHexString()}");
            param.Type.Should().Be(ContractParameterType.ByteArray);
            param.Value.Should().BeEquivalentTo(expectedValue);
        }

        [Fact]
        public void TestParseStringParameter_file_uri()
        {
            var fileSystem = new MockFileSystem();
            var rootPath = fileSystem.AllDirectories.First();
            var someFakePathFile = fileSystem.Path.Combine(rootPath, "some", "fake", "path", "file.txt");
            var mockFile = new MockFileData("2a333738-c897-45db-ac76-67b66deb4c1f");
            fileSystem.AddFile(someFakePathFile, mockFile);

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, fileSystem: fileSystem);
            var param = parser.ParseStringParameter($"file://{someFakePathFile}");
            param.Type.Should().Be(ContractParameterType.ByteArray);
            param.Value.Should().BeEquivalentTo(mockFile.Contents);
        }

        [Fact]
        public void TestParseStringParameter_file_uri_not_found()
        {
            var fileSystem = new MockFileSystem();
            var rootPath = fileSystem.AllDirectories.First();
            var someFakePathFile = fileSystem.Path.Combine(rootPath, "some", "fake", "path", "file.txt");
            var mockFile = new MockFileData("2a333738-c897-45db-ac76-67b66deb4c1f");

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, fileSystem: fileSystem);
            var exception = Assert.Throws<FileNotFoundException>(() => parser.ParseStringParameter($"file://{someFakePathFile}"));

            Assert.Equal(someFakePathFile, exception.FileName);
        }

        [Fact]
        public void TestParseStringParameter_file_uri_rejects_oversized_file()
        {
            var fileSystem = new MockFileSystem();
            var rootPath = fileSystem.AllDirectories.First();
            var someFakePathFile = fileSystem.Path.Combine(rootPath, "some", "fake", "path", "file.txt");
            fileSystem.AddFile(someFakePathFile, new MockFileData(new string(' ', (int)ContractParameterParser.MaxInvocationFileBytes + 1)));

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, fileSystem: fileSystem);
            var action = () => parser.ParseStringParameter($"file://{someFakePathFile}");

            var exception = action.Should().Throw<Exception>();
            exception.Which.Message.Should().Be($"Parameter file {someFakePathFile} is invalid: file is larger than {ContractParameterParser.MaxInvocationFileBytes} bytes");
        }

        [Theory]
        [InlineData("NaN")]
        [InlineData("\"not an invocation\"")]
        [InlineData("[\"not an invocation\"]")]
        public async Task LoadInvocationScriptAsync_reports_invalid_invocation_file(string content)
        {
            var fileSystem = new MockFileSystem();
            var rootPath = fileSystem.AllDirectories.First();
            var invocationPath = fileSystem.Path.Combine(rootPath, "bad.neo-invoke.json");
            fileSystem.AddFile(invocationPath, new MockFileData(content));

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, fileSystem: fileSystem);
            var action = () => parser.LoadInvocationScriptAsync(invocationPath);

            var exception = await action.Should().ThrowAsync<Exception>();
            exception.Which.Message.Should().StartWith($"Invocation file {invocationPath} is invalid:");
            exception.Which.InnerException.Should().BeNull();
        }

        [Fact]
        public async Task LoadInvocationScriptAsync_reports_an_invalid_parameter_type()
        {
            // A parameter with an unrecognized "type" string must be reported as an invalid
            // invocation file, not surface the raw "Requested value 'X' was not found." from
            // Enum.Parse.
            var fileSystem = new MockFileSystem();
            var rootPath = fileSystem.AllDirectories.First();
            var invocationPath = fileSystem.Path.Combine(rootPath, "bad-type.neo-invoke.json");
            var content = "[{\"contract\":\"0xbcbbcd38fb0c097be28e6aef0177f5d65534eb3b\",\"operation\":\"x\","
                + "\"args\":[{\"type\":\"NotAType\",\"value\":\"1\"}]}]";
            fileSystem.AddFile(invocationPath, new MockFileData(content));

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, fileSystem: fileSystem);
            var action = () => parser.LoadInvocationScriptAsync(invocationPath);

            var exception = await action.Should().ThrowAsync<Exception>();
            exception.Which.Message.Should().StartWith($"Invocation file {invocationPath} is invalid:");
            exception.Which.Message.Should().Contain("NotAType");
            exception.Which.InnerException.Should().BeNull();
        }

        [Theory]
        // A null public-key value reaches ECPoint.Parse and previously threw a raw
        // IndexOutOfRangeException; a bare float argument previously threw a raw ArgumentException.
        [InlineData("[{\"contract\":\"0xbcbbcd38fb0c097be28e6aef0177f5d65534eb3b\",\"operation\":\"x\",\"args\":[{\"type\":\"PublicKey\",\"value\":null}]}]")]
        [InlineData("[{\"contract\":\"0xbcbbcd38fb0c097be28e6aef0177f5d65534eb3b\",\"operation\":\"x\",\"args\":[1.5]}]")]
        public async Task LoadInvocationScriptAsync_reports_a_malformed_argument(string content)
        {
            var fileSystem = new MockFileSystem();
            var rootPath = fileSystem.AllDirectories.First();
            var invocationPath = fileSystem.Path.Combine(rootPath, "bad-arg.neo-invoke.json");
            fileSystem.AddFile(invocationPath, new MockFileData(content));

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, fileSystem: fileSystem);
            var action = () => parser.LoadInvocationScriptAsync(invocationPath);

            var exception = await action.Should().ThrowAsync<Exception>();
            exception.Which.Message.Should().StartWith($"Invocation file {invocationPath} is invalid:");
            exception.Which.InnerException.Should().BeNull();
        }

        [Fact]
        public async Task LoadInvocationScriptAsync_accepts_invocation_file_at_size_limit()
        {
            var fileSystem = new MockFileSystem();
            var rootPath = fileSystem.AllDirectories.First();
            var invocationPath = fileSystem.Path.Combine(rootPath, "limit.neo-invoke.json");
            const string prefix = "{\"contract\":\"0xbcbbcd38fb0c097be28e6aef0177f5d65534eb3b\",\"operation\":\"";
            const string suffix = "\"}";
            var content = prefix + new string('x', (int)ContractParameterParser.MaxInvocationFileBytes - prefix.Length - suffix.Length) + suffix;
            fileSystem.AddFile(invocationPath, new MockFileData(content));

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, fileSystem: fileSystem);
            var script = await parser.LoadInvocationScriptAsync(invocationPath);

            script.Length.Should().BeGreaterThan(0);
        }

        [Fact]
        public async Task LoadInvocationScriptAsync_rejects_oversized_invocation_file()
        {
            var fileSystem = new MockFileSystem();
            var rootPath = fileSystem.AllDirectories.First();
            var invocationPath = fileSystem.Path.Combine(rootPath, "large.neo-invoke.json");
            fileSystem.AddFile(invocationPath, new MockFileData(new string(' ', (int)ContractParameterParser.MaxInvocationFileBytes + 1)));

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, fileSystem: fileSystem);
            var action = () => parser.LoadInvocationScriptAsync(invocationPath);

            var exception = await action.Should().ThrowAsync<Exception>();
            exception.Which.Message.Should().Be($"Invocation file {invocationPath} is invalid: file is larger than {ContractParameterParser.MaxInvocationFileBytes} bytes");
        }

        [Fact]
        public void TestParseStringParameter_file_uri_relative_current_directory_unix()
        {
            var fileSystem = new MockFileSystem();
            var rootPath = fileSystem.AllDirectories.First();
            var someFakePath = fileSystem.Path.Combine(rootPath, "some", "fake", "path");
            fileSystem.Directory.SetCurrentDirectory(someFakePath);
            var mockFile = new MockFileData("2a333738-c897-45db-ac76-67b66deb4c1f");
            fileSystem.AddFile(fileSystem.Path.Combine(someFakePath, "file.txt"), mockFile);

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, fileSystem: fileSystem);
            var param = parser.ParseStringParameter($"file://./file.txt");

            param.Type.Should().Be(ContractParameterType.ByteArray);
            param.Value.Should().BeEquivalentTo(mockFile.Contents);
        }

        [Fact]
        public void TestParseStringParameter_file_uri_relative_current_directory_windows()
        {
            var fileSystem = new MockFileSystem();
            var rootPath = fileSystem.AllDirectories.First();
            var someFakePath = fileSystem.Path.Combine(rootPath, "some", "fake", "path");
            fileSystem.Directory.SetCurrentDirectory(someFakePath);
            var mockFile = new MockFileData("2a333738-c897-45db-ac76-67b66deb4c1f");
            fileSystem.AddFile(fileSystem.Path.Combine(someFakePath, "file.txt"), mockFile);

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, fileSystem: fileSystem);
            var param = parser.ParseStringParameter($"file://.\\file.txt");

            param.Type.Should().Be(ContractParameterType.ByteArray);
            param.Value.Should().BeEquivalentTo(mockFile.Contents);
        }

        [Fact]
        public void TestParseStringParameter_file_uri_relative_subdirectory_unix()
        {
            var fileSystem = new MockFileSystem();
            var rootPath = fileSystem.AllDirectories.First();
            var someFakePath = fileSystem.Path.Combine(rootPath, "some", "fake", "path");
            fileSystem.Directory.SetCurrentDirectory(fileSystem.Path.GetDirectoryName(someFakePath) ?? throw new Exception());
            var mockFile = new MockFileData("2a333738-c897-45db-ac76-67b66deb4c1f");
            fileSystem.AddFile(fileSystem.Path.Combine(someFakePath, "file.txt"), mockFile);

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, fileSystem: fileSystem);
            var param = parser.ParseStringParameter($"file://./path/file.txt");
            param.Type.Should().Be(ContractParameterType.ByteArray);
            param.Value.Should().BeEquivalentTo(mockFile.Contents);
        }

        [Fact]
        public void TestParseStringParameter_file_uri_relative_subdirectory_windows()
        {
            var fileSystem = new MockFileSystem();
            var rootPath = fileSystem.AllDirectories.First();
            var someFakePath = fileSystem.Path.Combine(rootPath, "some", "fake", "path");
            fileSystem.Directory.SetCurrentDirectory(fileSystem.Path.GetDirectoryName(someFakePath) ?? throw new Exception());
            var mockFile = new MockFileData("2a333738-c897-45db-ac76-67b66deb4c1f");
            fileSystem.AddFile(fileSystem.Path.Combine(someFakePath, "file.txt"), mockFile);

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, fileSystem: fileSystem);
            var param = parser.ParseStringParameter($"file://.\\path\\file.txt");
            param.Type.Should().Be(ContractParameterType.ByteArray);
            param.Value.Should().BeEquivalentTo(mockFile.Contents);
        }

        [Fact]
        public void TestParseStringParameter_file_uri_relative_parent_directory_unix()
        {
            var fileSystem = new MockFileSystem();
            var rootPath = fileSystem.AllDirectories.First();
            var someFakePath = fileSystem.Path.Combine(rootPath, "some", "fake", "path");
            fileSystem.Directory.SetCurrentDirectory(fileSystem.Path.Combine(someFakePath, "test"));
            var mockFile = new MockFileData("2a333738-c897-45db-ac76-67b66deb4c1f");
            fileSystem.AddFile(fileSystem.Path.Combine(someFakePath, "file.txt"), mockFile);

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, fileSystem: fileSystem);
            var param = parser.ParseStringParameter($"file://../file.txt");

            param.Type.Should().Be(ContractParameterType.ByteArray);
            param.Value.Should().BeEquivalentTo(mockFile.Contents);
        }

        [Fact]
        public void TestParseStringParameter_file_uri_relative_parent_directory_windows()
        {
            var fileSystem = new MockFileSystem();
            var rootPath = fileSystem.AllDirectories.First();
            var someFakePath = fileSystem.Path.Combine(rootPath, "some", "fake", "path");
            fileSystem.Directory.SetCurrentDirectory(fileSystem.Path.Combine(someFakePath, "test"));
            var mockFile = new MockFileData("2a333738-c897-45db-ac76-67b66deb4c1f");
            fileSystem.AddFile(fileSystem.Path.Combine(someFakePath, "file.txt"), mockFile);

            var parser = new ContractParameterParser(DEFAULT_ADDRESS_VERSION, fileSystem: fileSystem);
            var param = parser.ParseStringParameter($"file://..\\file.txt");

            param.Type.Should().Be(ContractParameterType.ByteArray);
            param.Value.Should().BeEquivalentTo(mockFile.Contents);
        }
    }
}
