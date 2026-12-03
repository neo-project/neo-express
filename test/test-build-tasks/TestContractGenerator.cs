// Copyright (C) 2015-2026 The Neo Project.
//
// TestContractGenerator.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo.BuildTasks;
using System;
using System.IO;
using Xunit;

namespace build_tasks
{
    public class TestContractGenerator
    {
        [Fact]
        public void throws_on_invalid_type_name()
        {
            var manifest = new NeoManifest() { Name = "Invalid Type Name" };
            Assert.ThrowsAny<Exception>(() => ContractGenerator.GenerateContractInterface(manifest, "", "", ""));
        }

        [Fact]
        public void generates_on_valid_type_name()
        {
            var manifest = new NeoManifest() { Name = "ValidTypeName" };
            var manifestPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            var code = ContractGenerator.GenerateContractInterface(manifest, manifestPath, "", "");
            Assert.NotEqual(-1, code.IndexOf("interface ValidTypeName"));
        }

        [Fact]
        public void generates_on_dotted_type_name()
        {
            var manifest = new NeoManifest() { Name = "Dotted.Type.Name" };
            var manifestPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            var code = ContractGenerator.GenerateContractInterface(manifest, manifestPath, "", "");
            Assert.NotEqual(-1, code.IndexOf("interface Name"));
        }

        [Fact]
        public void generates_on_contract_name_override()
        {
            var manifest = new NeoManifest() { Name = "Invalid Type Name" };
            var manifestPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            var code = ContractGenerator.GenerateContractInterface(manifest, manifestPath, "ValidTypeName", "");
            Assert.NotEqual(-1, code.IndexOf("interface ValidTypeName"));
        }

        [Fact]
        public void throws_on_invalid_contract_name_override()
        {
            var manifest = new NeoManifest() { Name = "ValidTypeName" };
            Assert.ThrowsAny<Exception>(() => ContractGenerator.GenerateContractInterface(manifest, "", "Invalid Type Name", ""));
        }

        [Fact]
        public void throws_on_dotted_contract_name_override()
        {
            var manifest = new NeoManifest() { Name = "ValidTypeName" };
            Assert.ThrowsAny<Exception>(() => ContractGenerator.GenerateContractInterface(manifest, "", "Dotted.Type.Name", ""));
        }

        [Theory]
        [InlineData("Bad-Name")]
        [InlineData("Bad+Name")]
        public void rejects_invalid_contract_identifier(string name)
        {
            var manifest = new NeoManifest { Name = "ValidTypeName" };
            Assert.Throws<Exception>(() => ContractGenerator.GenerateContractInterface(manifest, "file", name, ""));
        }

        [Fact]
        public void rejects_invalid_abi_identifiers()
        {
            var manifest = new NeoManifest
            {
                Name = "ContractName",
                Methods = new[] { new NeoManifest.Method { Name = "bad-name", ReturnType = "Void" } }
            };
            Assert.Throws<FormatException>(() => ContractGenerator.GenerateContractInterface(manifest, "file", "", ""));

            manifest.Methods = new[] { new NeoManifest.Method
            {
                Name = "method", ReturnType = "Void", Parameters = new[] { ("bad-name", "Integer") }
            } };
            Assert.Throws<FormatException>(() => ContractGenerator.GenerateContractInterface(manifest, "file", "", ""));

            manifest.Methods = Array.Empty<NeoManifest.Method>();
            manifest.Events = new[] { new NeoManifest.Event { Name = "bad-name" } };
            Assert.Throws<FormatException>(() => ContractGenerator.GenerateContractInterface(manifest, "file", "", ""));

            manifest.Events = new[] { new NeoManifest.Event
            {
                Name = "eventName", Parameters = new[] { ("bad-name", "Integer") }
            } };
            Assert.Throws<FormatException>(() => ContractGenerator.GenerateContractInterface(manifest, "file", "", ""));
        }

        [Fact]
        public void validates_namespace_and_escapes_manifest_path()
        {
            var manifest = new NeoManifest { Name = "ContractName" };
            Assert.Throws<FormatException>(() => ContractGenerator.GenerateContractInterface(manifest, "file", "", "bad-name"));
            Assert.Throws<FormatException>(() => ContractGenerator.GenerateContractInterface(manifest, "file\nname", "", ""));
            var code = ContractGenerator.GenerateContractInterface(manifest, "file\"name", "", "Valid.Namespace");
            Assert.Contains("file\"\"name", code);
        }
    }
}
