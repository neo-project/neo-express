// Copyright (C) 2015-2026 The Neo Project.
//
// ToolkitPersistencePluginTests.cs file belongs to neo-express project and is free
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
using Neo.Extensions;
using Neo.IO;
using Neo.Ledger;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.Persistence.Providers;
using Neo.SmartContract;
using Neo.VM;
using RocksDbSharp;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;
using NeoArray = Neo.VM.Types.Array;

namespace test.bctklib
{
    using static Utility;

    public class ToolkitPersistencePluginTests
    {
        const int RocksDbTimeout = 30000;

        static readonly UInt160 ContractA = UInt160.Parse("0x0101010101010101010101010101010101010101");
        static readonly UInt160 ContractB = UInt160.Parse("0x0202020202020202020202020202020202020202");

        static byte[] NotificationKey(uint block, ushort tx, ushort index)
        {
            var key = new byte[sizeof(uint) + (2 * sizeof(ushort))];
            BinaryPrimitives.WriteUInt32BigEndian(key.AsSpan(0, sizeof(uint)), block);
            BinaryPrimitives.WriteUInt16BigEndian(key.AsSpan(sizeof(uint), sizeof(ushort)), tx);
            BinaryPrimitives.WriteUInt16BigEndian(key.AsSpan(sizeof(uint) + sizeof(ushort), sizeof(ushort)), index);
            return key;
        }

        // Serialize a record in the exact layout NotificationRecord.Deserialize expects,
        // independent of NotificationRecord.Serialize (so this read-path test does not
        // depend on the write path).
        static byte[] SerializeRecord(UInt160 scriptHash, string eventName)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(scriptHash.ToArray());
            writer.Write(BinarySerializer.Serialize(new NeoArray(), ExecutionEngineLimits.Default));
            writer.WriteVarString(eventName);
            writer.Write(UInt256.Zero.ToArray());
            writer.Write((byte)InventoryType.TX);
            writer.Flush();
            return stream.ToArray();
        }

        static RocksDb SeedTwoTransfers(string path)
        {
            var db = RocksDbUtility.OpenDb(path);
            var cf = db.GetOrCreateColumnFamily(nameof(ToolkitPersistencePlugin) + ".notifications");
            db.Put(NotificationKey(0, 0, 0), SerializeRecord(ContractA, "Transfer"), cf);
            db.Put(NotificationKey(0, 0, 1), SerializeRecord(ContractB, "Transfer"), cf);
            return db;
        }

        // A contract+event filter must KEEP matching notifications and must terminate.
        // The pre-fix code inverted the filter and never advanced the iterator on a
        // filtered record, so this would return the wrong record or loop forever.
        [Fact(Timeout = RocksDbTimeout)]
        public void GetNotifications_returns_only_records_matching_the_filter()
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            using var path = new CleanupPath();
            using var db = SeedTwoTransfers(path);
            using var plugin = new ToolkitPersistencePlugin(db);

            var result = plugin.GetNotifications(
                SeekDirection.Forward,
                new HashSet<UInt160> { ContractA },
                new HashSet<string> { "Transfer" }).ToList();

            result.Should().ContainSingle();
            result[0].Notification.ScriptHash.Should().Be(ContractA);
        }

        [Fact(Timeout = RocksDbTimeout)]
        public void GetNotifications_returns_every_record_when_unfiltered()
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            using var path = new CleanupPath();
            using var db = SeedTwoTransfers(path);
            using var plugin = new ToolkitPersistencePlugin(db);

            var hashes = plugin.GetNotifications(SeekDirection.Forward)
                .Select(n => n.Notification.ScriptHash)
                .ToList();

            hashes.Should().BeEquivalentTo(new[] { ContractA, ContractB });
        }

        // The event-name filter is compared case-insensitively so a caller-supplied
        // "transfer" still matches a stored "Transfer", matching ExpressPersistencePlugin.
        [Fact(Timeout = RocksDbTimeout)]
        public void GetNotifications_matches_event_names_case_insensitively()
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            using var path = new CleanupPath();
            using var db = SeedTwoTransfers(path);
            using var plugin = new ToolkitPersistencePlugin(db);

            var result = plugin.GetNotifications(
                SeekDirection.Forward,
                null,
                new HashSet<string> { "transfer" }).ToList();

            result.Should().HaveCount(2);
        }

        [Fact]
        public void NotificationFilter_handles_null_default_and_ignore_case_sets()
        {
            var record = new NotificationRecord(ContractA, "Transfer", new NeoArray(), InventoryType.TX, UInt256.Zero);

            NotificationFilter.Matches(record, null, null).Should().BeTrue();
            NotificationFilter.Matches(record, new HashSet<UInt160> { ContractA }, new HashSet<string> { "transfer" }).Should().BeTrue();
            NotificationFilter.Matches(record, new HashSet<UInt160> { ContractA }, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "TRANSFER" }).Should().BeTrue();
            NotificationFilter.Matches(record, new HashSet<UInt160> { ContractB }, new HashSet<string> { "transfer" }).Should().BeFalse();
            NotificationFilter.Matches(record, new HashSet<UInt160> { ContractA }, new HashSet<string> { "Mint" }).Should().BeFalse();
        }

        // The backward direction walks the iterator with Prev() rather than Next();
        // pin that path so the reverse advance cannot regress.
        [Fact(Timeout = RocksDbTimeout)]
        public void GetNotifications_walks_records_in_reverse_when_backward()
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            using var path = new CleanupPath();
            using var db = SeedTwoTransfers(path);
            using var plugin = new ToolkitPersistencePlugin(db);

            var hashes = plugin.GetNotifications(SeekDirection.Backward)
                .Select(n => n.Notification.ScriptHash)
                .ToList();

            hashes.Should().Equal(new[] { ContractB, ContractA });
        }

        // OnCommitting must key notifications by the transaction's position in
        // block.Transactions, as ExpressPersistencePlugin does since #916/#971. The
        // executions list also holds the block-level (null-transaction) executions, so
        // its position is off by one; FAULT transactions still occupy a block position.
        [Fact(Timeout = RocksDbTimeout)]
        public void OnCommitting_stores_the_block_local_transaction_index()
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            using var path = new CleanupPath();
            using var db = RocksDbUtility.OpenDb(path);
            using var plugin = new ToolkitPersistencePlugin(db);

            var faultTx = MakeTx(1); // transaction #0 of the block
            var tx1 = MakeTx(2);     // transaction #1
            var tx2 = MakeTx(3);     // transaction #2
            var block = new Block
            {
                Header = new Header
                {
                    Index = 7,
                    PrevHash = UInt256.Zero,
                    MerkleRoot = MerkleTree.ComputeRoot(Array.Empty<UInt256>()),
                    NextConsensus = UInt160.Zero,
                    Witness = Witness.Empty,
                },
                Transactions = new[] { faultTx, tx1, tx2 },
            };
            var executions = new[]
            {
                MakeAppExec(null, fault: false, notifCount: 0), // OnPersist
                MakeAppExec(faultTx, fault: true, notifCount: 1),
                MakeAppExec(tx1, fault: false, notifCount: 1),
                MakeAppExec(tx2, fault: false, notifCount: 2),
                MakeAppExec(null, fault: false, notifCount: 0), // PostPersist
            };

            Invoke(plugin, "OnCommitting", null, block, null, executions);
            Invoke(plugin, "OnCommitted", null, block);

            var notifications = plugin.GetNotifications(SeekDirection.Forward).ToList();
            notifications.Select(n => (n.BlockIndex, n.TxIndex, n.NotificationIndex)).Should().Equal(
                (7u, (ushort)1, (ushort)0),
                (7u, (ushort)2, (ushort)0),
                (7u, (ushort)2, (ushort)1));
            notifications.Select(n => n.Notification.InventoryHash)
                .Should().Equal(tx1.Hash, tx2.Hash, tx2.Hash);
        }

        internal static void Invoke(ToolkitPersistencePlugin plugin, string name, params object?[] args)
            => (typeof(ToolkitPersistencePlugin).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException($"{name} not found")).Invoke(plugin, args);

        internal static Transaction MakeTx(uint nonce) => new()
        {
            Nonce = nonce,
            ValidUntilBlock = 100,
            Signers = new[] { new Signer { Account = UInt160.Zero, Scopes = WitnessScope.None } },
            Attributes = Array.Empty<TransactionAttribute>(),
            Script = new byte[] { (byte)OpCode.RET },
            Witnesses = Array.Empty<Witness>(),
        };

        // ApplicationExecuted only has an internal ctor over a real engine; run a
        // RET or THROW script and attach notifications through the engine's private list.
        static Blockchain.ApplicationExecuted MakeAppExec(Transaction? tx, bool fault, int notifCount)
            => MakeAppExec(tx, fault, Enumerable.Range(0, notifCount)
                .Select(_ => new NotifyEventArgs(tx, ContractA, "Transfer", new NeoArray()))
                .ToArray());

        internal static Blockchain.ApplicationExecuted MakeAppExec(Transaction? tx, bool fault, params NotifyEventArgs[] notifications)
        {
            var settings = DeployedContractFixture.Default;
            using var store = new MemoryStore();
            store.EnsureLedgerInitialized(settings);
            using var snapshot = new StoreCache(store.GetSnapshot());
            using var engine = ApplicationEngine.Create(TriggerType.Application, tx, snapshot, null, settings, 2_000_000_000L);
            engine.LoadScript(new[] { (byte)(fault ? OpCode.THROW : OpCode.RET) });
            engine.Execute();
            engine.State.Should().Be(fault ? VMState.FAULT : VMState.HALT);

            (typeof(ApplicationEngine).GetField("notifications", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("notifications field not found")).SetValue(engine, notifications.ToList());

            return (Blockchain.ApplicationExecuted)Activator.CreateInstance(
                typeof(Blockchain.ApplicationExecuted), BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object?[] { engine }, null)!;
        }
    }
}
