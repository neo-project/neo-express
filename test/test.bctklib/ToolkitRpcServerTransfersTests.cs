// Copyright (C) 2015-2026 The Neo Project.
//
// ToolkitRpcServerTransfersTests.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using FluentAssertions;
using Neo;
using Neo.BlockchainToolkit.Persistence;
using Neo.BlockchainToolkit.Plugins;
using Neo.Cryptography;
using Neo.Cryptography.ECC;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.Persistence.Providers;
using Neo.SmartContract;
using Neo.SmartContract.Manifest;
using Neo.SmartContract.Native;
using Neo.VM;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using NeoArray = Neo.VM.Types.Array;

namespace test.bctklib
{
    using static ToolkitPersistencePluginTests;
    using static Utility;

    public class ToolkitRpcServerTransfersTests : IDisposable
    {
        static readonly ProtocolSettings Settings = new()
        {
            Network = 0x334F454Eu,
            AddressVersion = ProtocolSettings.Default.AddressVersion,
            StandbyCommittee =
            [
                ECPoint.Parse("03b209fd4f53a7170ea4444e0cb0a6bb6a53c2bd016926989cf85f9b0fba17a70c", ECCurve.Secp256r1),
            ],
            ValidatorsCount = 1,
            SeedList = [],
            MillisecondsPerBlock = ProtocolSettings.Default.MillisecondsPerBlock,
            MaxTransactionsPerBlock = ProtocolSettings.Default.MaxTransactionsPerBlock,
            MemoryPoolMaxTransactions = ProtocolSettings.Default.MemoryPoolMaxTransactions,
            MaxTraceableBlocks = ProtocolSettings.Default.MaxTraceableBlocks,
            InitialGasDistribution = ProtocolSettings.Default.InitialGasDistribution,
            Hardforks = ProtocolSettings.Default.Hardforks,
        };

        readonly MemoryStore store = new();

        public ToolkitRpcServerTransfersTests()
        {
            var block = NeoSystem.CreateGenesisBlock(Settings);
            using var snapshot = new StoreCache(store.GetSnapshot());
            Persist(snapshot, block, TriggerType.OnPersist, ApplicationEngine.System_Contract_NativeOnPersist);
            Persist(snapshot, block, TriggerType.PostPersist, ApplicationEngine.System_Contract_NativePostPersist);
            snapshot.Commit();

            static void Persist(StoreCache snapshot, Neo.Network.P2P.Payloads.Block block, TriggerType trigger, uint syscall)
            {
                using var engine = ApplicationEngine.Create(trigger, null, snapshot, block, Settings, 0L);
                using var sb = new ScriptBuilder();
                sb.EmitSysCall(syscall);
                engine.LoadScript(sb.ToArray());
                if (engine.Execute() != VMState.HALT)
                    throw new InvalidOperationException("genesis persist failed", engine.FaultException);
            }
        }

        public void Dispose() => store.Dispose();

        // A contract-emitted Transfer event with fewer than from/to/amount items must not
        // abort getnep17transfers by throwing on the State[2] indexer.
        [Fact]
        public void GetNep17Transfers_skips_a_malformed_transfer_notification()
        {
            using var snapshot = new StoreCache(store.GetSnapshot());

            var malformed = new NotificationRecord(
                NativeContract.NEO.Hash, "Transfer", new NeoArray(), Neo.Network.P2P.Payloads.InventoryType.TX, UInt256.Zero);
            var provider = new StubNotificationsProvider(new NotificationInfo(0, 0, 0, malformed));

            var act = () => ToolkitRpcServer
                .GetNep17Transfers(snapshot, provider, UInt160.Zero, 0, ulong.MaxValue)
                .ToList();

            act.Should().NotThrow().Subject.Should().BeEmpty();
        }

        // transfernotifyindex is the transaction's position in the block, as in
        // ExpressPersistencePlugin/ExpressRpcServerPlugin (#971), not the notification's
        // position within its transaction.
        [Fact]
        public void GetNep17Transfers_reports_the_transaction_index_as_transfer_notify_index()
        {
            using var snapshot = new StoreCache(store.GetSnapshot());

            var fromBytes = Enumerable.Range(1, UInt160.Length).Select(i => (byte)i).ToArray();
            var toBytes = fromBytes.Reverse().ToArray();
            var from = new UInt160(fromBytes);
            var transfer = new NotificationRecord(
                NativeContract.NEO.Hash,
                "Transfer",
                new NeoArray { fromBytes, toBytes, 1 },
                Neo.Network.P2P.Payloads.InventoryType.TX,
                UInt256.Zero);
            var provider = new StubNotificationsProvider(
                new NotificationInfo(0, 2, 0, transfer),
                new NotificationInfo(0, 3, 1, transfer));

            var transfers = ToolkitRpcServer
                .GetNep17Transfers(snapshot, provider, from, 0, ulong.MaxValue)
                .ToList();

            transfers.Select(t => t.TransferNotifyIndex).Should().Equal((ushort)2, (ushort)3);
        }

        // Two Transfer events in one transaction, preceded by a non-Transfer event: the
        // notification index is 0/1/2 within the transaction, but both transfers report
        // the transaction's block position.
        [Fact]
        public void GetNep17Transfers_reports_the_same_transaction_index_for_two_transfers_in_one_transaction()
        {
            using var snapshot = new StoreCache(store.GetSnapshot());

            var fromBytes = Enumerable.Range(1, UInt160.Length).Select(i => (byte)i).ToArray();
            var toBytes = fromBytes.Reverse().ToArray();
            var from = new UInt160(fromBytes);
            NotificationRecord Notification(string eventName, int amount) => new(
                NativeContract.NEO.Hash,
                eventName,
                new NeoArray { fromBytes, toBytes, amount },
                Neo.Network.P2P.Payloads.InventoryType.TX,
                UInt256.Zero);
            var provider = new StubNotificationsProvider(
                new NotificationInfo(0, 1, 0, Notification("Approval", 9)),
                new NotificationInfo(0, 1, 1, Notification("Transfer", 1)),
                new NotificationInfo(0, 1, 2, Notification("Transfer", 2)),
                new NotificationInfo(0, 2, 0, Notification("Transfer", 3)));

            var transfers = ToolkitRpcServer
                .GetNep17Transfers(snapshot, provider, from, 0, ulong.MaxValue)
                .ToList();

            transfers.Select(t => (int)t.Amount).Should().Equal(1, 2, 3);
            transfers.Select(t => t.TransferNotifyIndex).Should().Equal((ushort)1, (ushort)1, (ushort)2);
        }

        // End to end through the stored keys: ToolkitPersistencePlugin.OnCommitting persists a
        // block whose transaction #0 FAULTs (its Transfer is not stored) and whose transaction
        // #1 HALTs with two Transfer events, and GetTransfers reads them back through the real
        // GetNotifications path. Each returned TransferNotifyIndex must equal the TxIndex of
        // the stored (blockIndex, txIndex, notificationIndex) key, for NEP-17 and NEP-11 alike.
        [Theory(Timeout = 30000)]
        [InlineData(false)]
        [InlineData(true)]
        public void GetTransfers_reports_the_persisted_transaction_index_as_transfer_notify_index(bool nep11)
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            using var snapshot = new StoreCache(store.GetSnapshot());
            var asset = nep11 ? AddNep11Contract(snapshot) : NativeContract.NEO.Hash;

            var fromBytes = Enumerable.Range(1, UInt160.Length).Select(i => (byte)i).ToArray();
            var toBytes = fromBytes.Reverse().ToArray();
            var from = new UInt160(fromBytes);
            var faultTx = MakeTx(1); // transaction #0 of the block
            var haltTx = MakeTx(2);  // transaction #1
            NotifyEventArgs Transfer(Transaction tx, int amount) => new(tx, asset, "Transfer", nep11
                ? new NeoArray { fromBytes, toBytes, amount, new byte[] { (byte)amount } }
                : new NeoArray { fromBytes, toBytes, amount });

            // index 0 matches the genesis header that GetTransfers looks up in the ledger
            var block = new Block
            {
                Header = new Header
                {
                    Index = 0,
                    PrevHash = UInt256.Zero,
                    MerkleRoot = MerkleTree.ComputeRoot(Array.Empty<UInt256>()),
                    NextConsensus = UInt160.Zero,
                    Witness = Witness.Empty,
                },
                Transactions = new[] { faultTx, haltTx },
            };
            var executions = new[]
            {
                MakeAppExec(null, fault: false), // OnPersist
                MakeAppExec(faultTx, fault: true, Transfer(faultTx, 9)),
                MakeAppExec(haltTx, fault: false, Transfer(haltTx, 1), Transfer(haltTx, 2)),
                MakeAppExec(null, fault: false), // PostPersist
            };

            using var path = new CleanupPath();
            using var db = RocksDbUtility.OpenDb(path);
            using var plugin = new ToolkitPersistencePlugin(db);
            Invoke(plugin, "OnCommitting", null, block, null, executions);
            Invoke(plugin, "OnCommitted", null, block);

            var stored = plugin.GetNotifications(SeekDirection.Forward).ToList();
            stored.Select(n => (n.BlockIndex, n.TxIndex, n.NotificationIndex)).Should().Equal(
                (0u, (ushort)1, (ushort)0),
                (0u, (ushort)1, (ushort)1));

            var transfers = (nep11
                ? ToolkitRpcServer.GetNep11Transfers(snapshot, plugin, from, 0, ulong.MaxValue)
                : ToolkitRpcServer.GetNep17Transfers(snapshot, plugin, from, 0, ulong.MaxValue))
                .ToList();

            transfers.Select(t => (int)t.Amount).Should().Equal(1, 2);
            transfers.Select(t => (t.BlockIndex, t.TransferNotifyIndex, t.TxHash)).Should().Equal(
                stored.Select(n => (n.BlockIndex, n.TxIndex, n.Notification.InventoryHash)));
            transfers.Select(t => t.TransferNotifyIndex).Should().Equal((ushort)1, (ushort)1);
            if (nep11)
                transfers.Select(t => t.TokenId.ToArray()).Should().BeEquivalentTo(
                    new[] { new byte[] { 1 }, new byte[] { 2 } }, o => o.WithStrictOrdering());
        }

        // GetNep11Transfers only reads contracts whose manifest lists NEP-11; register one
        // the way DeployedContractFixture.Deploy does, without running _deploy.
        static UInt160 AddNep11Contract(DataCache snapshot)
        {
            const byte Prefix_Contract = 8;

            var nef = new NefFile
            {
                Compiler = "test",
                Source = string.Empty,
                Tokens = Array.Empty<MethodToken>(),
                Script = new[] { (byte)OpCode.RET },
            };
            nef.CheckSum = NefFile.ComputeChecksum(nef);
            var manifest = ContractManifest.Parse(@"{""name"":""nep11"",""groups"":[],""features"":{},
                ""supportedstandards"":[""NEP-11""],
                ""abi"":{""methods"":[{""name"":""symbol"",""parameters"":[],""returntype"":""String"",""offset"":0,""safe"":true}],""events"":[]},
                ""permissions"":[],""trusts"":[],""extra"":null}");
            var hash = Neo.SmartContract.Helper.GetContractHash(UInt160.Zero, nef.CheckSum, manifest.Name);
            var contract = new ContractState { Id = 1, Hash = hash, Nef = nef, Manifest = manifest, UpdateCounter = 0 };
            snapshot.Add(new KeyBuilder(NativeContract.ContractManagement.Id, Prefix_Contract).Add(hash), new StorageItem(contract));
            return hash;
        }

        sealed class StubNotificationsProvider : INotificationsProvider
        {
            readonly NotificationInfo[] notifications;

            public StubNotificationsProvider(params NotificationInfo[] notifications) => this.notifications = notifications;

            // filters by event name like ToolkitPersistencePlugin.GetNotifications
            public IEnumerable<NotificationInfo> GetNotifications(
                SeekDirection direction = SeekDirection.Forward,
                IReadOnlySet<UInt160>? contracts = null,
                IReadOnlySet<string>? eventNames = null) => notifications.Where(n => eventNames is null
                    || eventNames.Any(name => name.Equals(n.Notification.EventName, StringComparison.OrdinalIgnoreCase)));
        }
    }
}
