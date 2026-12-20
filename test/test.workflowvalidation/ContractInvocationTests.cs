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
}
