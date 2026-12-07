// Copyright (C) 2015-2026 The Neo Project.
//
// ToolkitPersistencePluginAppLogTests.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using FluentAssertions;
using Neo;
using Neo.BlockchainToolkit;
using Neo.BlockchainToolkit.Persistence;
using Neo.BlockchainToolkit.Plugins;
using Neo.Cryptography;
using Neo.Json;
using Neo.Ledger;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.Persistence.Providers;
using Neo.SmartContract;
using Neo.VM;
using System;
using System.Linq;
using System.Reflection;
using Xunit;

namespace test.bctklib
{
    using static Utility;

    // The block application log must hold the block-level (OnPersist/PostPersist)
    // executions, as the ApplicationLogs plugin and ExpressPersistencePlugin do.
    // Transaction executions are logged under their own tx hash.
    public class ToolkitPersistencePluginAppLogTests
    {
        const int RocksDbTimeout = 30000;

        [Fact(Timeout = RocksDbTimeout)]
        public void Block_log_holds_the_block_level_executions()
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            using var path = new CleanupPath();
            using var db = RocksDbUtility.OpenDb(path);
            using var plugin = new ToolkitPersistencePlugin(db);

            var tx = MakeTx(1);
            var block = MakeBlock(5, tx);
            Commit(plugin, block,
                MakeAppExec(TriggerType.OnPersist, null),
                MakeAppExec(TriggerType.Application, tx),
                MakeAppExec(TriggerType.PostPersist, null));

            var blockLog = plugin.GetAppLog(block.Hash);
            blockLog.Should().NotBeNull();
            blockLog!["blockhash"]!.AsString().Should().Be(block.Hash.ToString());
            Triggers(blockLog).Should().Equal("OnPersist", "PostPersist");

            var txLog = plugin.GetAppLog(tx.Hash);
            txLog.Should().NotBeNull();
            Triggers(txLog!).Should().Equal("Application");
        }

        [Fact(Timeout = RocksDbTimeout)]
        public void Block_without_transactions_still_has_a_block_log()
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            using var path = new CleanupPath();
            using var db = RocksDbUtility.OpenDb(path);
            using var plugin = new ToolkitPersistencePlugin(db);

            var block = MakeBlock(6);
            Commit(plugin, block,
                MakeAppExec(TriggerType.OnPersist, null),
                MakeAppExec(TriggerType.PostPersist, null));

            var blockLog = plugin.GetAppLog(block.Hash);
            blockLog.Should().NotBeNull();
            Triggers(blockLog!).Should().Equal("OnPersist", "PostPersist");
        }

        static string[] Triggers(JObject log)
            => ((JArray)log["executions"]!).Select(e => e!["trigger"]!.AsString()).ToArray();

        static void Commit(ToolkitPersistencePlugin plugin, Block block, params Blockchain.ApplicationExecuted[] executions)
        {
            Invoke(plugin, "OnCommitting", null, block, null, executions);
            Invoke(plugin, "OnCommitted", null, block);
        }

        static void Invoke(ToolkitPersistencePlugin plugin, string name, params object?[] args)
            => (typeof(ToolkitPersistencePlugin).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException($"{name} not found")).Invoke(plugin, args);

        static Block MakeBlock(uint index, params Transaction[] transactions) => new()
        {
            Header = new Header
            {
                Index = index,
                PrevHash = UInt256.Zero,
                MerkleRoot = MerkleTree.ComputeRoot(transactions.Select(t => t.Hash).ToArray()),
                NextConsensus = UInt160.Zero,
                Witness = Witness.Empty,
            },
            Transactions = transactions,
        };

        static Transaction MakeTx(uint nonce) => new()
        {
            Nonce = nonce,
            ValidUntilBlock = 100,
            Signers = new[] { new Signer { Account = UInt160.Zero, Scopes = WitnessScope.None } },
            Attributes = Array.Empty<TransactionAttribute>(),
            Script = new byte[] { (byte)OpCode.RET },
            Witnesses = Array.Empty<Witness>(),
        };

        // ApplicationExecuted only has an internal ctor over a real engine.
        static Blockchain.ApplicationExecuted MakeAppExec(TriggerType trigger, Transaction? tx)
        {
            var settings = DeployedContractFixture.Default;
            using var store = new MemoryStore();
            store.EnsureLedgerInitialized(settings);
            using var snapshot = new StoreCache(store.GetSnapshot());
            using var engine = ApplicationEngine.Create(trigger, tx, snapshot, null, settings, 2_000_000_000L);
            engine.LoadScript(new[] { (byte)OpCode.RET });
            engine.Execute();
            engine.State.Should().Be(VMState.HALT);

            return (Blockchain.ApplicationExecuted)Activator.CreateInstance(
                typeof(Blockchain.ApplicationExecuted), BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object?[] { engine }, null)!;
        }
    }
}
