// Copyright (C) 2015-2026 The Neo Project.
//
// ExpressLogPluginTests.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using FluentAssertions;
using McMaster.Extensions.CommandLineUtils;
using Moq;
using Neo;
using Neo.BlockchainToolkit;
using Neo.Cryptography.ECC;
using Neo.Ledger;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.Persistence.Providers;
using Neo.SmartContract;
using Neo.VM;
using NeoCli;
using NeoExpress.Node;
using Serilog.Events;
using System;
using System.Reflection;
using System.Runtime.Loader;
using Xunit;

namespace test.workflowvalidation;

public class ExpressLogPluginTests
{
    [Fact]
    public void Neo_system_logs_preserve_levels_without_duplicating_runtime_logs()
    {
        // A separate load context gives Neo independent static logger caches.
        var path = typeof(ExpressLogPluginTests).Assembly.Location;
        var context = new LoggingLoadContext(path);
        try
        {
            var assembly = context.LoadFromAssemblyPath(path);
            var test = assembly.GetType(typeof(ExpressLogPluginTests).FullName!, throwOnError: true)!;
            var exercise = test.GetMethod(nameof(VerifyLogging), BindingFlags.Static | BindingFlags.NonPublic)!;
            exercise.CreateDelegate<Action>()();
        }
        finally
        {
            context.Unload();
        }
    }

    static void VerifyLogging()
    {
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var console = new Mock<IConsole>();
        console.SetupGet(c => c.Out).Returns(output);
        console.SetupGet(c => c.Error).Returns(errors);
        using var logging = NeoConsoleLogging.Start(output);
        var logger = Logs.RuntimeLogger;
        using var plugin = new ExpressLogPlugin(console.Object);

        logger.Debug("filtered Neo system event");
        logger.Information("Neo system event {Count}", 1);
        logger.Warning("Neo warning");
        logger.Error("Neo error");
        logger.Fatal("Neo fatal");

        using var script = new ScriptBuilder();
        script.EmitPush("contract runtime event");
        script.EmitSysCall(ApplicationEngine.System_Runtime_Log);
        var settings = ProtocolSettings.Default with
        {
            StandbyCommittee = [ECPoint.Parse("03b209fd4f53a7170ea4444e0cb0a6bb6a53c2bd016926989cf85f9b0fba17a70c", ECCurve.Secp256r1)],
            ValidatorsCount = 1,
        };
        using var store = new MemoryStore();
        store.EnsureLedgerInitialized(settings);
        using var snapshot = new StoreCache(store.GetSnapshot());
        using var engine = ApplicationEngine.Create(TriggerType.Application, null, snapshot, null, settings);
        engine.LoadScript(script.ToArray());
        Assert.Equal(VMState.HALT, engine.Execute());

        var tx = new Transaction
        {
            Signers = [],
            Attributes = [],
            Witnesses = [],
            Script = new byte[] { (byte)OpCode.ABORT },
        };
        using var faulted = ApplicationEngine.Create(TriggerType.Application, tx, snapshot, null, settings);
        faulted.LoadScript(tx.Script);
        Assert.Equal(VMState.FAULT, faulted.Execute());
        // Raise the same event as block persistence without starting a network node.
        var execution = (Blockchain.ApplicationExecuted)Activator.CreateInstance(typeof(Blockchain.ApplicationExecuted),
            BindingFlags.Instance | BindingFlags.NonPublic, null, [faulted], null)!;
        var committing = (CommittingHandler)typeof(Blockchain).GetField(nameof(Blockchain.Committing), BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var block = NeoSystem.CreateGenesisBlock(settings);
        committing(null!, block, snapshot, [execution]);
        var expectedFault = $"\x1b[31mTx FAULT: hash={tx.Hash} exception=\"{faulted.FaultException!.Message}\"\x1b[0m{Environment.NewLine}";
        Assert.Equal(expectedFault, errors.ToString());

        var lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Collection(lines,
            line => Assert.Matches(@"^\d{2}:\d{2}:\d{2}\.\d{2} Runtime Info Neo system event 1$", line),
            line => Assert.EndsWith(" Runtime Warning Neo warning", line),
            line => Assert.EndsWith(" Runtime Error Neo error", line),
            line => Assert.EndsWith(" Runtime Fatal Neo fatal", line),
            line => Assert.Contains("Log: \x1b[96m\"contract runtime event\"", line));
        Assert.False(logger.IsEnabled(LogEventLevel.Debug));

        plugin.Dispose();
        Assert.Null(typeof(Blockchain).GetField(nameof(Blockchain.Committing), BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null));
        using var afterDisposal = ApplicationEngine.Create(TriggerType.Application, null, snapshot, null, settings);
        afterDisposal.LoadScript(script.ToArray());
        Assert.Equal(VMState.HALT, afterDisposal.Execute());

        logging.Dispose();
        Assert.Same(logger, Logs.GetLogger("Runtime"));
        logger.Warning("not written by the disposed sink");
        Assert.Equal(lines, output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    sealed class LoggingLoadContext(string assemblyPath) : AssemblyLoadContext(isCollectible: true)
    {
        readonly AssemblyDependencyResolver resolver = new(assemblyPath);

        protected override Assembly? Load(AssemblyName assemblyName)
            => resolver.ResolveAssemblyToPath(assemblyName) is { } path ? LoadFromAssemblyPath(path) : null;
    }

    [Fact]
    public void FormatFaultLog_labels_a_fault_with_a_null_transaction_as_unknown()
    {
        // A fault without a transaction still needs a useful placeholder; do
        // not assume every null Transaction is necessarily a block execution.
        var message = ExpressLogPlugin.FormatFaultLog(VMState.FAULT, null, new Exception("boom"));

        message.Should().Be("Tx FAULT: hash=<unknown> exception=\"boom\"");
    }

    [Fact]
    public void FormatFaultLog_uses_the_transaction_hash_when_present()
    {
        var tx = new Transaction
        {
            Signers = Array.Empty<Signer>(),
            Attributes = Array.Empty<TransactionAttribute>(),
            Witnesses = Array.Empty<Witness>(),
            Script = Array.Empty<byte>(),
        };

        var message = ExpressLogPlugin.FormatFaultLog(VMState.FAULT, tx, null);

        message.Should().Be($"Tx FAULT: hash={tx.Hash}");
    }

    [Fact]
    public void FormatFaultLog_returns_null_for_a_non_fault_state()
    {
        ExpressLogPlugin.FormatFaultLog(VMState.HALT, null, null).Should().BeNull();
    }
}
