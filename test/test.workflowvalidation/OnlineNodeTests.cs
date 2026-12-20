// Copyright (C) 2015-2026 The Neo Project.
//
// OnlineNodeTests.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using FluentAssertions;
using Neo;
using Neo.BlockchainToolkit;
using Neo.BlockchainToolkit.Models;
using Neo.Extensions;
using Neo.IO;
using Neo.Json;
using Neo.Network.P2P.Payloads;
using Neo.Network.RPC;
using Neo.VM;
using NeoExpress;
using NeoExpress.Commands;
using NeoExpress.Node;
using System;
using System.IO.Abstractions.TestingHelpers;
using System.Reflection;
using Xunit;

namespace test.workflowvalidation;

public class OnlineNodeTests
{
    [Theory]
    [InlineData("assertion failed")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Fault_stops_before_transaction_construction(string? message)
    {
        var fs = new MockFileSystem();
        var chain = ExpressChainManagerFactory.CreateChain(1, null);
        var manager = new ExpressChainManager(fs, chain);
        var script = new byte[] { (byte)OpCode.ABORT };
        var rpc = new InvocationRpcClient(Convert.ToBase64String(script), 1000, VMState.FAULT, message);
        var node = new OnlineNode(chain.GetProtocolSettings(), chain, rpc);
        using var output = new StringWriter();
        using var executor = new TransactionExecutor(fs, manager, node, false, output);

        var act = () => executor.ContractInvokeAsync(script, "genesis", "", WitnessScope.CalledByEntry);

        var error = await act.Should().ThrowAsync<InvalidOperationException>();
        error.Which.Message.Should().EndWith(message == "assertion failed"
            ? "FAULT; transaction not submitted: assertion failed"
            : "FAULT; transaction not submitted");
        rpc.Methods.Should().Equal("invokescript");
        rpc.TargetInvocations.Should().Be(1);
        output.ToString().Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, 1234567L)]
    [InlineData(false, 0L)]
    [InlineData(true, 1234567L)]
    public async Task Contract_invocation_simulates_target_once_and_adds_gas_once(bool force, long fee)
    {
        var fs = new MockFileSystem();
        var chain = ExpressChainManagerFactory.CreateChain(1, null);
        var manager = new ExpressChainManager(fs, chain);
        var script = new byte[] { (byte)OpCode.RET };
        var rpc = new InvocationRpcClient(Convert.ToBase64String(script), fee, force ? VMState.FAULT : VMState.HALT);
        var node = new OnlineNode(chain.GetProtocolSettings(), chain, rpc);
        using var output = new StringWriter();
        using var executor = new TransactionExecutor(fs, manager, node, false, output);

        await executor.ContractInvokeAsync(script, "genesis", "", WitnessScope.Global, 1.25m, force);

        rpc.TargetInvocations.Should().Be(1);
        rpc.Methods.Should().ContainSingle(m => m == "sendrawtransaction");
        var tx = rpc.Submitted!;
        tx.SystemFee.Should().Be(fee + 125_000_000L);
        ((ReadOnlyMemory<byte>)tx.Script).ToArray().Should().Equal(script);
        var signer = tx.Signers.Should().ContainSingle().Which;
        signer.Account.Should().Be(chain.GetGenesisAccount(node.ProtocolSettings).accountHash);
        signer.Scopes.Should().Be(WitnessScope.Global);
        rpc.EstimatedSigner!["account"]!.AsString().Should().Be(signer.Account.ToString());
        rpc.EstimatedSigner["scopes"]!.AsString().Should().Be(signer.Scopes.ToString());
        output.ToString().Should().Contain(UInt256.Zero.ToString());
    }

    [Fact]
    public async Task Execute_with_default_arguments_keeps_transaction_manager_estimation()
    {
        var chain = ExpressChainManagerFactory.CreateChain(1, null);
        var script = new byte[] { (byte)OpCode.ABORT };
        var rpc = new InvocationRpcClient(Convert.ToBase64String(script), 1234567L, VMState.FAULT);
        using IExpressNode node = new OnlineNode(chain.GetProtocolSettings(), chain, rpc);
        var (wallet, account) = chain.GetGenesisAccount(node.ProtocolSettings);

        await node.ExecuteAsync(wallet, account, WitnessScope.CalledByEntry, script);

        rpc.TargetInvocations.Should().Be(1);
        rpc.Methods.Should().ContainSingle(m => m == "sendrawtransaction");
        rpc.Submitted!.SystemFee.Should().Be(1234567L);
    }

    sealed class InvocationRpcClient(string target, long fee, VMState state, string? message = null) : RpcClient(new Uri("http://localhost"))
    {
        public int TargetInvocations { get; private set; }
        public List<string> Methods { get; } = new();
        public JToken? EstimatedSigner { get; private set; }
        public Transaction? Submitted { get; private set; }

        public override Task<JToken> RpcSendAsync(string method, params JToken[] args)
        {
            Methods.Add(method);
            switch (method)
            {
                case "invokescript":
                case "invokefunction":
                    if (method == "invokescript" && args[0].AsString() == target)
                    {
                        TargetInvocations++;
                        EstimatedSigner = args[1][0];
                        return Task.FromResult<JToken>(new JObject
                        {
                            ["script"] = args[0],
                            ["state"] = state.ToString(),
                            ["exception"] = message,
                            ["gasconsumed"] = fee.ToString(),
                            ["stack"] = new JArray { new JObject { ["type"] = "Boolean", ["value"] = false } }
                        });
                    }
                    return Task.FromResult<JToken>(new JObject
                    {
                        ["script"] = args[0],
                        ["state"] = "HALT",
                        ["gasconsumed"] = fee.ToString(),
                        ["stack"] = new JArray { new JObject { ["type"] = "Integer", ["value"] = "1000000000" } }
                    });
                case "getblockcount":
                    return Task.FromResult<JToken>(10);
                case "calculatenetworkfee":
                    return Task.FromResult<JToken>(new JObject { ["networkfee"] = 1000 });
                case "sendrawtransaction":
                    Submitted = Convert.FromBase64String(args[0].AsString()).AsSerializable<Transaction>();
                    return Task.FromResult<JToken>(new JObject { ["hash"] = UInt256.Zero.ToString() });
                default:
                    throw new NotSupportedException(method);
            }
        }
    }

    [Fact]
    public void Dispose_disposes_the_owned_rpc_client()
    {
        var chain = new ExpressChain();
        var node = new ExpressConsensusNode { RpcPort = 65001 };
        var onlineNode = new OnlineNode(ProtocolSettings.Default, chain, node);

        onlineNode.Dispose();

        var rpcClient = (RpcClient)typeof(OnlineNode)
            .GetField("rpcClient", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(onlineNode)!;

        // A disposed RpcClient throws ObjectDisposedException on use; an
        // undisposed one would instead attempt a network call.
        var act = () => rpcClient.RpcSendAsync("getversion").GetAwaiter().GetResult();
        act.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public void Dispose_is_idempotent()
    {
        var chain = new ExpressChain();
        var node = new ExpressConsensusNode { RpcPort = 65002 };
        var onlineNode = new OnlineNode(ProtocolSettings.Default, chain, node);

        var act = () =>
        {
            onlineNode.Dispose();
            onlineNode.Dispose();
        };

        act.Should().NotThrow();
    }

    [Fact]
    public void BuildPersistStoragePayload_includes_a_force_the_server_accepts()
    {
        var state = new JObject();
        var payload = OnlineNode.BuildPersistStoragePayload(state, ("AQ==", "Ag=="));

        // The ExpressPersistStorage handler rejects the request unless "force"
        // is present and parses as an OverwriteForce; without it every online
        // storage update failed with "Invalid params: missing 'force'".
        var force = Enum.Parse<ContractCommand.OverwriteForce>(payload["force"]!.AsString());
        force.Should().Be(ContractCommand.OverwriteForce.None);

        payload["state"].Should().BeSameAs(state);
        payload["storage"]![0]!["key"]!.AsString().Should().Be("AQ==");
        payload["storage"]![0]!["value"]!.AsString().Should().Be("Ag==");
    }

    [Fact]
    public void ParseNftTokenIds_filters_by_asset_hash_and_returns_base64_token_ids()
    {
        var assetHash = UInt160.Parse("0xe94c5a1f5018fc34eabe84335f9690bd552780ba");
        var otherAssetHash = UInt160.Parse("0x0102030405060708090a0b0c0d0e0f1011121314");
        var tokens = new JArray
        {
            new JObject { ["tokenid"] = "31" },
            new JObject { ["tokenid"] = "0a0b" },
        };
        var otherTokens = new JArray
        {
            new JObject { ["tokenid"] = "ff" },
        };
        var balances = new JArray
        {
            new JObject { ["assethash"] = otherAssetHash.ToString(), ["tokens"] = otherTokens },
            new JObject { ["assethash"] = assetHash.ToString(), ["tokens"] = tokens },
        };
        var json = new JObject { ["balance"] = balances };

        var result = OnlineNode.ParseNftTokenIds(json, assetHash);

        result.Should().Equal(
            Convert.ToBase64String(new byte[] { 0x31 }),
            Convert.ToBase64String(new byte[] { 0x0a, 0x0b }));
    }

    [Fact]
    public void IsMissingApplicationLog_matches_unknown_transaction_rpc()
    {
        OnlineNode.IsMissingApplicationLog(new RpcException(-100, "Unknown transaction/blockhash"))
            .Should().BeTrue();
        OnlineNode.IsMissingApplicationLog(new RpcException(-500, "timeout"))
            .Should().BeFalse();
    }

    [Fact]
    public void CreatePolicyFailException_explains_default_max_block_system_fee_when_system_fee_is_high()
    {
        var rpcException = new RpcException(OnlineNode.RpcPolicyFailedCode, "Policy check failed");
        var tx = new Transaction
        {
            Signers = [],
            Attributes = [],
            Witnesses = [],
            SystemFee = OnlineNode.DefaultMaxBlockSystemFee + 1
        };

        var exception = OnlineNode.CreatePolicyFailException(rpcException, tx);

        exception.Message.Should().Contain("Transaction rejected by node policy (PolicyFail)");
        exception.Message.Should().Contain("System fee:");
        exception.Message.Should().Contain("default DBFT MaxBlockSystemFee");
        exception.Message.Should().Contain("20 GAS");
        exception.Message.Should().Contain("NEF and manifest size");
        exception.InnerException.Should().BeSameAs(rpcException);
    }

    [Fact]
    public void CreatePolicyFailException_keeps_policy_block_hint_when_system_fee_is_not_high()
    {
        var rpcException = new RpcException(OnlineNode.RpcPolicyFailedCode, "Policy check failed");
        var tx = new Transaction
        {
            Signers = [],
            Attributes = [],
            Witnesses = [],
            SystemFee = OnlineNode.DefaultMaxBlockSystemFee
        };

        var exception = OnlineNode.CreatePolicyFailException(rpcException, tx);

        exception.Message.Should().Contain("does not exceed the default DBFT MaxBlockSystemFee");
        exception.Message.Should().Contain("blocked by Policy");
        exception.Message.Should().Contain("lower MaxBlockSystemFee");
    }

    [Fact]
    public void IsPolicyFail_matches_rpc_policy_error_code()
    {
        var rpcException = new RpcException(OnlineNode.RpcPolicyFailedCode, "Policy check failed");

        OnlineNode.IsPolicyFail(rpcException).Should().BeTrue();
    }
}
