// Copyright (C) 2015-2026 The Neo Project.
//
// ContractInvocationTests.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using FluentAssertions;
using McMaster.Extensions.CommandLineUtils;
using Microsoft.Extensions.DependencyInjection;
using Neo;
using Neo.Network.P2P.Payloads;
using Neo.Network.RPC.Models;
using Neo.SmartContract;
using Neo.VM;
using Neo.VM.Types;
using NeoExpress;
using NeoExpress.Commands;
using Newtonsoft.Json.Linq;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Numerics;
using System.Text;
using Xunit;
using static test.workflowvalidation.ExpressNodeExtensionsTests;

namespace test.workflowvalidation;

public class ContractInvocationTests
{
    readonly StubExpressNode node = new(ProtocolSettings.Default);
    readonly StringWriter output = new();
    readonly Script script = new byte[] { (byte)OpCode.RET };

    TransactionExecutor CreateExecutor(bool json = false)
    {
        var fs = new MockFileSystem();
        var manager = new ExpressChainManager(fs, ExpressChainManagerFactory.CreateChain(1, null));
        return new TransactionExecutor(fs, manager, node, json, output);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Invocation_delegates_fault_policy_without_separate_simulation(bool force)
    {
        using var executor = CreateExecutor();

        await executor.ContractInvokeAsync(script, "genesis", "", WitnessScope.Global, 1.25m, force);

        node.Invocations.Should().BeEmpty();
        var submission = node.Submissions.Should().ContainSingle().Which;
        node.CapturedScript.Should().BeSameAs(script);
        submission.Scope.Should().Be(WitnessScope.Global);
        submission.RejectOnFault.Should().Be(!force);
        node.CapturedAdditionalGas.Should().Be(1.25m);
        output.ToString().Should().Contain(UInt256.Zero.ToString());
    }

    [Fact]
    public async Task Results_reports_fault_without_submission()
    {
        using var executor = CreateExecutor();
        node.InvokeResult.State = VMState.FAULT;
        node.InvokeResult.Exception = "assertion failed";

        await executor.InvokeForResultsAsync(script, "genesis", WitnessScope.CalledByEntry);

        node.Invocations.Should().ContainSingle();
        node.Submissions.Should().BeEmpty();
        output.ToString().Should().Contain("FAULT").And.Contain("assertion failed");
    }

    [Fact]
    public async Task Wait_prints_halt_execution_results_and_transaction_hash()
    {
        var txHash = UInt256.Parse("0x0102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f20");
        node.SubmittedTxHash = txHash;
        node.TransactionLog = new RpcApplicationLog
        {
            TxId = txHash,
            Executions = new List<Execution>
            {
                new()
                {
                    Trigger = TriggerType.Application,
                    VMState = VMState.HALT,
                    GasConsumed = 123456,
                    Stack = new List<StackItem>
                    {
                        new Integer(new BigInteger(42)),
                        new ByteString(Encoding.UTF8.GetBytes("ok")),
                    },
                    Notifications = new List<RpcNotifyEventArgs>()
                }
            }
        };
        using var executor = CreateExecutor(json: false);

        await executor.ContractInvokeAsync(script, "genesis", "", WitnessScope.CalledByEntry, wait: true);

        node.Submissions.Should().ContainSingle().Which.RejectOnFault.Should().BeTrue();
        node.GetTransactionCalls.Should().Be(1);
        var text = output.ToString();
        text.Should().Contain("VM State:     HALT");
        text.Should().Contain("Gas Consumed: 123456");
        text.Should().Contain("Result Stack:");
        text.Should().Contain("  42");
        text.Should().Contain("  6f6b(ok)");
        text.Should().Contain($"Transaction: {txHash}");
    }

    [Fact]
    public async Task Wait_prints_persisted_interop_interface_and_pointer_stack_items()
    {
        var txHash = UInt256.Parse("0x4142434445464748494a4b4c4d4e4f505152535455565758595a5b5c5d5e5f60");
        var opaqueInterop = Neo.Network.RPC.Utility.StackItemFromJson(new Neo.Json.JObject
        {
            ["type"] = "InteropInterface"
        });
        var rpcIteratorJson = new Neo.Json.JObject
        {
            ["type"] = "InteropInterface",
            ["interface"] = "IIterator",
            ["id"] = "iter-1"
        };
        var rpcIteratorInterop = Neo.Network.RPC.Utility.StackItemFromJson(rpcIteratorJson);
        var customInterop = new InteropInterface("custom-interop");
        var persistedPointer = Neo.Network.RPC.Utility.StackItemFromJson(new Neo.Json.JObject
        {
            ["type"] = "Pointer",
            ["value"] = 42
        });

        node.SubmittedTxHash = txHash;
        node.TransactionLog = new RpcApplicationLog
        {
            TxId = txHash,
            Executions = new List<Execution>
            {
                new()
                {
                    Trigger = TriggerType.Application,
                    VMState = VMState.HALT,
                    GasConsumed = 123456,
                    Stack = new List<StackItem>
                    {
                        opaqueInterop,
                        rpcIteratorInterop,
                        customInterop,
                        persistedPointer,
                    },
                    Notifications = new List<RpcNotifyEventArgs>()
                }
            }
        };
        using var executor = CreateExecutor(json: false);

        await executor.ContractInvokeAsync(script, "genesis", "", WitnessScope.CalledByEntry, wait: true);

        var lines = output.ToString()
            .Replace("\r\n", "\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Should().Contain("  InteropInterface");
        lines.Should().Contain($"  InteropInterface: {rpcIteratorJson}");
        lines.Should().Contain("  InteropInterface: custom-interop");
        lines.Should().Contain("  Pointer: 42");
    }

    [Fact]
    public async Task Wait_with_json_outputs_tx_hash_and_execution_log_fields()
    {
        var txHash = UInt256.Parse("0x1112131415161718191a1b1c1d1e1f202122232425262728292a2b2c2d2e2f30");
        node.SubmittedTxHash = txHash;
        node.TransactionLog = new RpcApplicationLog
        {
            TxId = txHash,
            Executions = new List<Execution>
            {
                new()
                {
                    Trigger = TriggerType.Application,
                    VMState = VMState.HALT,
                    GasConsumed = 654321,
                    Stack = new List<StackItem> { new Integer(new BigInteger(7)) },
                    Notifications = new List<RpcNotifyEventArgs>()
                }
            }
        };
        using var executor = CreateExecutor(json: true);

        await executor.ContractInvokeAsync(script, "genesis", "", WitnessScope.CalledByEntry, wait: true);

        var parsed = JObject.Parse(output.ToString());
        parsed.Value<string>("tx-hash").Should().Be(txHash.ToString());
        parsed.Value<string>("trigger").Should().Be("Application");
        parsed.Value<string>("vmstate").Should().Be("HALT");
        parsed.Value<string>("gasconsumed").Should().Be("654321");
        parsed["exception"].Should().BeNull();
        parsed["stack"].Should().BeOfType<JArray>().Which.Should().ContainSingle();
        parsed["stack"]![0]!.Value<string>("type").Should().Be("Integer");
        parsed["stack"]![0]!.Value<string>("value").Should().Be("7");
        parsed["notifications"].Should().BeOfType<JArray>().Which.Should().BeEmpty();
    }

    [Fact]
    public async Task Wait_with_force_displays_fault_state_exception_gas_and_tx_hash()
    {
        var txHash = UInt256.Parse("0x2122232425262728292a2b2c2d2e2f303132333435363738393a3b3c3d3e3f40");
        node.SubmittedTxHash = txHash;
        node.TransactionLog = new RpcApplicationLog
        {
            TxId = txHash,
            Executions = new List<Execution>
            {
                new()
                {
                    Trigger = TriggerType.Application,
                    VMState = VMState.FAULT,
                    GasConsumed = 1111470,
                    ExceptionMessage = "Index was outside the bounds of the array.",
                    Stack = new List<StackItem>(),
                    Notifications = new List<RpcNotifyEventArgs>()
                }
            }
        };
        using var executor = CreateExecutor(json: false);

        await executor.ContractInvokeAsync(script, "genesis", "", WitnessScope.CalledByEntry, force: true, wait: true);

        node.Submissions.Should().ContainSingle().Which.RejectOnFault.Should().BeFalse();
        var text = output.ToString();
        text.Should().Contain("VM State:     FAULT");
        text.Should().Contain("Gas Consumed: 1111470");
        text.Should().Contain("Exception:   Index was outside the bounds of the array.");
        text.Should().Contain($"Transaction: {txHash}");
    }

    [Fact]
    public async Task Wait_with_force_and_json_includes_fault_exception_and_tx_hash()
    {
        var txHash = UInt256.Parse("0x3132333435363738393a3b3c3d3e3f404142434445464748494a4b4c4d4e4f50");
        node.SubmittedTxHash = txHash;
        node.TransactionLog = new RpcApplicationLog
        {
            TxId = txHash,
            Executions = new List<Execution>
            {
                new()
                {
                    Trigger = TriggerType.Application,
                    VMState = VMState.FAULT,
                    GasConsumed = 1111470,
                    ExceptionMessage = "Index was outside the bounds of the array.",
                    Stack = new List<StackItem>(),
                    Notifications = new List<RpcNotifyEventArgs>()
                }
            }
        };
        using var executor = CreateExecutor(json: true);

        await executor.ContractInvokeAsync(script, "genesis", "", WitnessScope.CalledByEntry, force: true, wait: true);

        var parsed = JObject.Parse(output.ToString());
        parsed.Value<string>("tx-hash").Should().Be(txHash.ToString());
        parsed.Value<string>("vmstate").Should().Be("FAULT");
        parsed.Value<string>("gasconsumed").Should().Be("1111470");
        parsed.Value<string>("exception").Should().Be("Index was outside the bounds of the array.");
    }

    [Theory]
    [InlineData("genesis")]
    [InlineData("")]
    public void ContractRun_rejects_wait_combined_with_results(string account)
    {
        var act = () => ContractCommand.Run.ValidateOptions(account, results: true, wait: true);

        act.Should().Throw<Exception>().WithMessage("*--wait*--results*");
    }

    [Fact]
    public void ContractRun_rejects_wait_without_account()
    {
        var act = () => ContractCommand.Run.ValidateOptions(string.Empty, results: false, wait: true);

        act.Should().Throw<Exception>().WithMessage("*--wait*--account*");
    }

    [Fact]
    public void ContractRun_allows_account_with_results_dry_run_and_account_with_wait()
    {
        var dryRun = () => ContractCommand.Run.ValidateOptions("genesis", results: true, wait: false);
        var waitRun = () => ContractCommand.Run.ValidateOptions("genesis", results: false, wait: true);

        dryRun.Should().NotThrow();
        waitRun.Should().NotThrow();
    }

    [Fact]
    public void ContractRun_command_parses_wait_and_witness_scope_without_conflict()
    {
        var services = new ServiceCollection()
            .AddSingleton<ExpressChainManagerFactory>()
            .AddSingleton<TransactionExecutorFactory>()
            .AddSingleton<IFileSystem>(new MockFileSystem())
            .AddSingleton<IConsole>(PhysicalConsole.Singleton)
            .BuildServiceProvider();

        var app = new CommandLineApplication<ContractCommand.Run>();
        app.Conventions
            .UseDefaultConventions()
            .UseConstructorInjection(services);

        app.Parse("gas", "symbol", "--account", "genesis", "--wait", "-w", "Global");

        app.Model.Contract.Should().Be("gas");
        app.Model.Method.Should().Be("symbol");
        app.Model.Account.Should().Be("genesis");
        app.Model.Wait.Should().BeTrue();
        app.Model.Results.Should().BeFalse();
        app.Model.WitnessScope.Should().Be(WitnessScope.Global);
    }

    [Fact]
    public void Batch_contract_run_parses_wait_and_witness_scope_without_conflict()
    {
        var app = new CommandLineApplication<BatchCommand.BatchFileCommands>();
        app.Conventions.UseDefaultConventions();

        var parsed = app.Parse("contract", "run", "gas", "symbol", "--account", "genesis", "--wait", "-w", "Global");
        var cmd = parsed.SelectedCommand.Should().BeOfType<CommandLineApplication<BatchCommand.BatchFileCommands.Contract.Run>>().Subject;

        cmd.Model.Contract.Should().Be("gas");
        cmd.Model.Method.Should().Be("symbol");
        cmd.Model.Account.Should().Be("genesis");
        cmd.Model.Wait.Should().BeTrue();
        cmd.Model.Results.Should().BeFalse();
        cmd.Model.WitnessScope.Should().Be(WitnessScope.Global);
    }
}
