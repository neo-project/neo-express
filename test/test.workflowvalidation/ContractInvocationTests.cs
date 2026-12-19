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
using Neo;
using Neo.Network.P2P.Payloads;
using Neo.VM;
using NeoExpress;
using System.IO.Abstractions.TestingHelpers;
using Xunit;
using static test.workflowvalidation.ExpressNodeExtensionsTests;

namespace test.workflowvalidation;

public class ContractInvocationTests
{
    readonly StubExpressNode node = new(ProtocolSettings.Default);
    readonly StringWriter output = new();
    readonly Script script = new byte[] { (byte)OpCode.RET };

    TransactionExecutor CreateExecutor()
    {
        var fs = new MockFileSystem();
        var manager = new ExpressChainManager(fs, ExpressChainManagerFactory.CreateChain(1, null));
        return new TransactionExecutor(fs, manager, node, false, output);
    }

    [Theory]
    [InlineData("assertion failed")]
    [InlineData("")]
    public async Task Fault_prevents_submission(string message)
    {
        using var executor = CreateExecutor();
        node.InvokeResult.State = VMState.FAULT;
        node.InvokeResult.Exception = message;

        var act = () => executor.ContractInvokeAsync(script, "genesis", "", WitnessScope.CalledByEntry);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage($"*FAULT*not submitted*{message}*");
        node.Submissions.Should().BeEmpty();
        output.ToString().Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, 4_321_098_765L)]
    [InlineData(false, 0L)]
    public async Task Halt_submits_once_with_simulated_signer(bool value, long gasConsumed)
    {
        using var executor = CreateExecutor();
        node.InvokeResult.State = VMState.HALT;
        node.InvokeResult.GasConsumed = gasConsumed;
        node.InvokeResult.Stack = new Neo.VM.Types.StackItem[] { value };

        await executor.ContractInvokeAsync(script, "genesis", "", WitnessScope.Global, 1.25m);

        var simulation = node.Invocations.Should().ContainSingle().Which;
        var submission = node.Submissions.Should().ContainSingle().Which;
        simulation.Script.Should().BeSameAs(script);
        node.CapturedScript.Should().BeSameAs(script);
        simulation.Signer!.Account.Should().Be(submission.Account);
        simulation.Signer.Scopes.Should().Be(submission.Scope);
        submission.Scope.Should().Be(WitnessScope.Global);
        submission.EstimatedSystemFee.Should().Be(gasConsumed);
        node.CapturedAdditionalGas.Should().Be(1.25m);
        output.ToString().Should().Contain(UInt256.Zero.ToString());
    }

    [Fact]
    public async Task Force_skips_preflight_and_attempts_submission()
    {
        using var executor = CreateExecutor();
        node.InvokeResult.State = VMState.FAULT;

        await executor.ContractInvokeAsync(script, "genesis", "", WitnessScope.None, force: true);

        node.Invocations.Should().BeEmpty();
        node.Submissions.Should().ContainSingle().Which.EstimatedSystemFee.Should().BeNull();
        node.CapturedScript.Should().BeSameAs(script);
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
}
