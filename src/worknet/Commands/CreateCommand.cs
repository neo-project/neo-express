// Copyright (C) 2015-2026 The Neo Project.
//
// CreateCommand.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using McMaster.Extensions.CommandLineUtils;
using Neo;
using Neo.BlockchainToolkit.Models;
using Neo.BlockchainToolkit.Persistence;
using Neo.Cryptography;
using Neo.Extensions;
using Neo.IO;
using Neo.Network.P2P.Payloads;
using Neo.Network.RPC;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using Neo.Wallets;
using Newtonsoft.Json;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions;
using System.Numerics;
using static Neo.BlockchainToolkit.Constants;
using static Neo.BlockchainToolkit.Utility;
using NeoArray = Neo.VM.Types.Array;
using NeoStruct = Neo.VM.Types.Struct;

namespace NeoWorkNet.Commands;

[Command("create", Description = "Create a Neo-Worknet branch")]
class CreateCommand
{
    readonly IFileSystem fs;

    public CreateCommand(IFileSystem fileSystem)
    {
        this.fs = fileSystem;
    }

    [Argument(0, Description = "URL of Neo JSON-RPC Node. Specify MainNet, TestNet or JSON-RPC URL")]
    [Required]
    internal string RpcUri { get; } = string.Empty;

    [Argument(1, Description = "Name of " + WORKNET_EXTENSION + " file to create (Default: ./" + DEFAULT_WORKNET_FILENAME + ")")]
    internal string Output { get; set; } = string.Empty;

    [Option(Description = "Block height to branch at")]
    internal uint Index { get; } = 0;

    [Option(Description = "Overwrite existing data")]
    internal bool Force { get; set; }

    [Option("--disable-log", Description = "Disable verbose data logging")]
    internal bool DisableLog { get; set; }

    internal const string GAS_HELP = "GAS per consensus account (default: 10,000; skipped if the committee cannot fund the default)";

    [Option("--gas", Description = GAS_HELP)]
    internal decimal? Gas { get; init; }

    internal async Task<int> OnExecuteAsync(CommandLineApplication app, IConsole console)
    {
        try
        {
            if (!DisableLog)
            {
                var stateServiceObserver = new KeyValuePairObserver(Utility.GetDiagnosticWriter(console));
                var diagnosticObserver = new DiagnosticObserver(StateServiceStore.LoggerCategory, stateServiceObserver);
                DiagnosticListener.AllListeners.Subscribe(diagnosticObserver);
            }

            ArgumentOutOfRangeException.ThrowIfNegative(Gas.GetValueOrDefault(), nameof(Gas));

            if (!TryParseRpcUri(RpcUri, out var uri))
            {
                throw new ArgumentException($"Invalid RpcUri value \"{RpcUri}\"");
            }

            var filename = fs.GetCanonicalWorknetFilePath(fs.ResolveWorkNetFileName(Output));
            if (fs.File.Exists(filename) && !Force)
                throw new Exception($"{filename} already exists");
            var dataDir = fs.GetWorknetDataDirectory(filename);
            if (fs.Directory.Exists(dataDir) && !Force)
                throw new Exception($"{dataDir} already exists");
            fs.EnsureLegacyDataNotShared(filename, dataDir);
            var leftovers = WorknetStorageCommit.FindLeftoverBackups(fs, filename, dataDir);
            if (leftovers.Count > 0)
                throw new Exception(WorknetStorageCommit.DescribeLeftoverBackups(leftovers, filename, dataDir));

            console.WriteLine($"Retrieving branch information from {RpcUri}");
            using var rpcClient = new RpcClient(uri);
            var index = Index;
            if (index == 0)
            {
                var stateApi = new StateAPI(rpcClient);
                var (localRootIndex, validatedRootIndex) = await stateApi.GetStateHeightAsync().ConfigureAwait(false);
                index = validatedRootIndex ?? localRootIndex ?? throw new Exception("No valid root index available");
            }
            var branchInfo = await StateServiceStore.GetBranchInfoAsync(rpcClient, index).ConfigureAwait(false);

            console.WriteLine($"Initializing local worknet");

            var consensusWallet = new ToolkitWallet("consensus", branchInfo.ProtocolSettings);
            var consensusAccount = consensusWallet.CreateAccount();
            consensusAccount.IsDefault = true;

            // Stage the new configuration and database next to the target, then swap them in.
            // Existing files are only moved aside (never deleted) until the swap has succeeded.
            // The swap involves several filesystem operations and is not truly atomic; on failure
            // the previous state is restored on a best-effort basis.
            var stagingId = Guid.NewGuid().ToString("N");
            var tempFile = $"{filename}.{stagingId}.tmp";
            var tempData = $"{dataDir}.{stagingId}.tmp";
            var backupFile = $"{filename}.{stagingId}.bak";
            var backupData = $"{dataDir}.{stagingId}.bak";
            var committed = false;
            try
            {
                fs.SaveWorknetFile(tempFile, uri, branchInfo, consensusWallet);
                fs.Directory.CreateDirectory(tempData);
                using (var db = RocksDbUtility.OpenDb(tempData))
                using (var stateStore = new StateServiceStore(uri, branchInfo, db))
                using (var trackStore = new PersistentTrackingStore(db, stateStore))
                {
                    InitializeStore(trackStore, Gas, new[] { consensusAccount }, branchInfo.ProtocolSettings, console.Error);
                }

                fs.WriteWorknetOwnerMarker(tempData, filename);
                WorknetStorageCommit.Commit(fs, Force, filename, dataDir, tempFile, tempData, backupFile, backupData);
                committed = true;
            }
            finally
            {
                if (!committed)
                {
                    TryDeleteFile(tempFile);
                    TryDeleteDirectory(tempData);
                }
            }

            if (!(TryDeleteFile(backupFile) & TryDeleteDirectory(backupData)))
                console.WriteLine($"Warning: could not delete the backup of the previous worknet ({backupFile}, {backupData}). Delete it manually.");

            console.WriteLine($"Created {filename}");
            console.WriteLine("    Note: The private keys for the accounts in this file are are *not* encrypted.");
            console.WriteLine("          Do not use these accounts on MainNet or in any other system where security is a concern.");
            return 0;
        }
        catch (Exception ex)
        {
            app.WriteException(ex);
            return 1;
        }
    }

    internal const decimal DEFAULT_GAS_SEED = 10_000m;

    bool TryDeleteFile(string path)
    {
        try
        {
            if (fs.File.Exists(path))
                fs.File.Delete(path);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    bool TryDeleteDirectory(string path)
    {
        try
        {
            if (fs.Directory.Exists(path))
                fs.Directory.Delete(path, true);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    internal static void InitializeStore(IStore store, params WalletAccount[] consensusAccounts)
        => InitializeStore(store, null, consensusAccounts, ProtocolSettings.Default);

    internal static void InitializeStore(IStore store, IEnumerable<WalletAccount> consensusAccounts)
        => InitializeStore(store, null, consensusAccounts, ProtocolSettings.Default);

    internal static void InitializeStore(IStore store, decimal? gasSeed, IEnumerable<WalletAccount> consensusAccounts)
        => InitializeStore(store, gasSeed, consensusAccounts, ProtocolSettings.Default);

    internal static void InitializeStore(IStore store, decimal? gasSeed, IEnumerable<WalletAccount> consensusAccounts, ProtocolSettings settings, TextWriter? error = null)
    {
        const byte Prefix_Block = 5;
        const byte Prefix_BlockHash = 9;
        const byte Prefix_Candidate = 33;
        const byte Prefix_Committee = 14;
        const byte Prefix_CurrentBlock = 12;

        var accounts = consensusAccounts as WalletAccount[] ?? consensusAccounts.ToArray();
        var keys = accounts
            .Select(a => a.GetKey()?.PublicKey ?? throw new InvalidOperationException("Consensus account is missing a private key"))
            .ToArray();
        var signerCount = (keys.Length * 2 / 3) + 1;
        var consensusContract = Contract.CreateMultiSigContract(signerCount, keys);

        using var snapshot = new StoreCache(store.GetSnapshot());
        var sourceAccount = NativeContract.NEO.GetCommitteeAddress(snapshot);

        // replace the Neo Committee with express consensus nodes
        // Prefix_Committee stores array of structs containing PublicKey / vote count
        var members = keys.Select(key => new NeoStruct { key.ToArray(), 0 });
        var committee = new NeoArray(members);
        var committeeKeyBuilder = new KeyBuilder(NativeContract.NEO.Id, Prefix_Committee);
        var committeeItem = snapshot.GetAndChange(committeeKeyBuilder)
            ?? throw new InvalidOperationException("Committee storage item is missing");
        committeeItem.Value = BinarySerializer.Serialize(committee, ExecutionEngineLimits.Default with { MaxItemSize = 1024 * 1024 });

        // remove existing candidates (Prefix_Candidate) to ensure that
        // worknet node account doesn't get outvoted
        var candidateKeyBuilder = new KeyBuilder(NativeContract.NEO.Id, Prefix_Candidate);
        foreach (var (key, value) in snapshot.Find(candidateKeyBuilder.ToArray()))
        {
            snapshot.Delete(key);
        }

        // Seed each consensus account with GAS so the branch can pay transaction fees
        // immediately (contract deploys and invokes) instead of being read-only until
        // committee emission slowly accrues. The GAS is transferred from the current
        // committee account, so total supply is unchanged.
        var gas = gasSeed ?? DEFAULT_GAS_SEED;
        if (gas > 0)
        {
            var seedAmount = (BigInteger)(gas * 100_000_000m); // GAS has 8 decimals
            if (gasSeed is null && NativeContract.GAS.BalanceOf(snapshot, sourceAccount) < seedAmount * accounts.Length)
            {
                (error ?? Console.Error).WriteLine("Warning: The committee has insufficient GAS. Skipping the default GAS seed.");
            }
            else
            {
                foreach (var account in accounts)
                {
                    TransferGas(snapshot, settings, sourceAccount, account.ScriptHash, seedAmount);
                }
            }
        }

        // create an *UNSIGNED* block that will be appended to the chain
        // with updated NextConsensus field.
        var prevHash = NativeContract.Ledger.CurrentHash(snapshot);
        var prevBlock = NativeContract.Ledger.GetHeader(snapshot, prevHash)
            ?? throw new InvalidOperationException($"Block header {prevHash} is missing");

        var trimmedBlock = new TrimmedBlock
        {
            Header = new Header
            {
                Version = 0,
                PrevHash = prevBlock.Hash,
                MerkleRoot = MerkleTree.ComputeRoot(Array.Empty<UInt256>()),
                Timestamp = Math.Max(DateTime.UtcNow.ToTimestampMS(), prevBlock.Timestamp + 1),
                Index = prevBlock.Index + 1,
                PrimaryIndex = 0,
                NextConsensus = consensusContract.ScriptHash,
                Witness = new Witness()
                {
                    InvocationScript = Array.Empty<byte>(),
                    VerificationScript = Array.Empty<byte>()
                }
            },
            Hashes = Array.Empty<UInt256>(),
        };

        // update Prefix_BlockHash (mapping index -> hash)
        var blockHashKey = new KeyBuilder(NativeContract.Ledger.Id, Prefix_BlockHash).AddBigEndian(trimmedBlock.Index);
        snapshot.Add(blockHashKey, new StorageItem(trimmedBlock.Hash.ToArray()));

        // update Prefix_Block (store block indexed by hash)
        var blockKey = new KeyBuilder(NativeContract.Ledger.Id, Prefix_Block).Add(trimmedBlock.Hash);
        snapshot.Add(blockKey, new StorageItem(trimmedBlock.ToArray()));

        // update Prefix_CurrentBlock (struct containing current block hash + index)
        var curBlockKey = new KeyBuilder(NativeContract.Ledger.Id, Prefix_CurrentBlock);
        var currentBlock = new Neo.VM.Types.Struct() { trimmedBlock.Hash.ToArray(), trimmedBlock.Index };
        var currentBlockItem = snapshot.GetAndChange(curBlockKey)
            ?? throw new InvalidOperationException("Current block storage item is missing");
        currentBlockItem.Value = BinarySerializer.Serialize(currentBlock, ExecutionEngineLimits.Default with { MaxItemSize = 1024 * 1024 });

        snapshot.Commit();
    }

    static void TransferGas(DataCache snapshot, ProtocolSettings settings, UInt160 from, UInt160 to, BigInteger amount)
    {
        using var scriptBuilder = new ScriptBuilder();
        scriptBuilder.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", from, to, amount, null!);

        using var engine = ApplicationEngine.Create(
            TriggerType.Application,
            new WitnessScopeContainer(from),
            snapshot,
            settings: settings);
        engine.LoadScript(scriptBuilder.ToArray());

        if (engine.Execute() != VMState.HALT)
            throw new InvalidOperationException("GAS seed transfer failed", engine.FaultException);

        if (!engine.ResultStack.Pop().GetBoolean())
            throw new InvalidOperationException($"GAS seed transfer from {from} to {to} failed");
    }

    sealed class WitnessScopeContainer : IVerifiable
    {
        readonly UInt160[] hashes;

        public WitnessScopeContainer(UInt160 hash)
        {
            hashes = new[] { hash };
        }

        public UInt160[] GetScriptHashesForVerifying(DataCache snapshot) => hashes;

        Witness[] IVerifiable.Witnesses
        {
            get => throw new NotImplementedException();
            set => throw new NotImplementedException();
        }

        int ISerializable.Size => throw new NotImplementedException();

        void ISerializable.Serialize(BinaryWriter writer) => throw new NotImplementedException();

        void IVerifiable.SerializeUnsigned(BinaryWriter writer) => throw new NotImplementedException();

        void ISerializable.Deserialize(ref MemoryReader reader) => throw new NotImplementedException();

        void IVerifiable.DeserializeUnsigned(ref MemoryReader reader) => throw new NotImplementedException();
    }
}
