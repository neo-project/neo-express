// Copyright (C) 2015-2026 The Neo Project.
//
// OnlineNode.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo;
using Neo.BlockchainToolkit;
using Neo.BlockchainToolkit.Models;
using Neo.BlockchainToolkit.Plugins;
using Neo.Cryptography.ECC;
using Neo.Extensions;
using Neo.IO;
using Neo.Json;
using Neo.Network.P2P.Payloads;
using Neo.Network.RPC;
using Neo.Network.RPC.Models;
using Neo.SmartContract;
using Neo.SmartContract.Manifest;
using Neo.SmartContract.Native;
using Neo.VM;
using Neo.Wallets;
using NeoExpress.Commands;
using NeoExpress.Models;
using System.Numerics;

namespace NeoExpress.Node
{
    class OnlineNode : IExpressNode
    {
        internal const int RpcPolicyFailedCode = -505;
        internal const long DefaultMaxBlockSystemFee = 20_00000000;

        readonly ExpressChain chain;
        readonly RpcClient rpcClient;
        readonly Lazy<KeyPair[]> consensusNodesKeys;
        readonly bool autoMine;
        bool disposedValue;

        public ProtocolSettings ProtocolSettings { get; }

        public OnlineNode(ProtocolSettings settings, ExpressChain chain, ExpressConsensusNode node)
            : this(settings, chain, new RpcClient(ExpressChainManager.GetRpcUri(chain, node), protocolSettings: settings))
        {
        }

        internal OnlineNode(ProtocolSettings settings, ExpressChain chain, RpcClient rpcClient)
        {
            this.ProtocolSettings = settings;
            this.chain = chain;
            this.rpcClient = rpcClient;
            consensusNodesKeys = new Lazy<KeyPair[]>(() => chain.GetConsensusNodeKeys());
            autoMine = ShouldAutoMine(chain);
        }

        public void Dispose()
        {
            if (!disposedValue)
            {
                disposedValue = true;
                rpcClient.Dispose();
            }
        }

        public async Task<IExpressNode.CheckpointMode> CreateCheckpointAsync(string checkPointPath)
        {
            await rpcClient.RpcSendAsync("expresscreatecheckpoint", checkPointPath).ConfigureAwait(false);
            return IExpressNode.CheckpointMode.Online;
        }

        public Task<RpcInvokeResult> InvokeAsync(Script script, Signer? signer = null)
        {
            return signer is null
                ? rpcClient.InvokeScriptAsync(script)
                : rpcClient.InvokeScriptAsync(script, signer);
        }

        public async Task FastForwardAsync(uint blockCount, TimeSpan timestampDelta)
        {
            var prevHash = await rpcClient.GetBestBlockHashAsync().ConfigureAwait(false);
            var prevHeaderHex = await rpcClient.GetBlockHeaderHexAsync($"{prevHash}").ConfigureAwait(false);
            var prevHeader = Convert.FromBase64String(prevHeaderHex).AsSerializable<Header>();

            await BlockProducer.FastForwardAsync(prevHeader,
                blockCount,
                timestampDelta,
                consensusNodesKeys.Value,
                ProtocolSettings.Network,
                block => rpcClient.SubmitBlockAsync(block.ToArray()));
        }

        public async Task<UInt256> ExecuteAsync(Wallet wallet, UInt160 accountHash, WitnessScope witnessScope, Script script, decimal additionalGas = 0, bool padInvokeEstimate = false, bool rejectOnFault = false)
        {
            var signers = new[] { new Signer { Account = accountHash, Scopes = witnessScope } };
            TransactionManager tm;
            if (rejectOnFault)
            {
                var result = await rpcClient.InvokeScriptAsync(script, signers).ConfigureAwait(false);
                if (result.State.HasFlag(VMState.FAULT))
                {
                    var detail = string.IsNullOrWhiteSpace(result.Exception) ? string.Empty : $": {result.Exception}";
                    throw new InvalidOperationException($"Invocation simulation returned FAULT; transaction not submitted{detail}");
                }

                tm = await TransactionManager.MakeTransactionAsync(rpcClient, script, result.GasConsumed, signers).ConfigureAwait(false);
            }
            else
            {
                tm = await TransactionManager.MakeTransactionAsync(rpcClient, script, signers).ConfigureAwait(false);
            }

            tm.Tx.SystemFee += NodeUtility.SystemFeeDelta(additionalGas, padInvokeEstimate);

            var account = wallet.GetAccount(accountHash)
                ?? throw new Exception($"Account {accountHash} not found in wallet {wallet.Name}");
            if (account.IsMultiSigContract())
            {
                var signatureCount = account.Contract.ParameterList.Length;
                var multiSigWallets = chain.GetMultiSigWallets(ProtocolSettings, accountHash);
                if (multiSigWallets.Count < signatureCount)
                    throw new InvalidOperationException($"Multi-sig account {accountHash} requires {signatureCount} signatures but only {multiSigWallets.Count} signing wallets are available");

                var publicKeys = multiSigWallets
                    .Select(w => (w.GetAccount(accountHash)?.GetKey()
                        ?? throw new Exception($"Wallet {w.Name} has no accessible private key for multi-sig account {accountHash}")).PublicKey)
                    .ToArray();

                for (var i = 0; i < signatureCount; i++)
                {
                    var key = multiSigWallets[i].GetAccount(accountHash)?.GetKey()
                        ?? throw new Exception($"Wallet {multiSigWallets[i].Name} has no accessible private key for multi-sig account {accountHash}");
                    tm.AddMultiSig(key, signatureCount, publicKeys);
                }
            }
            else
            {
                tm.AddSignature(account.GetKey()
                    ?? throw new Exception($"Account {accountHash} has no accessible private key"));
            }

            var tx = await tm.SignAsync().ConfigureAwait(false);

            if (autoMine)
            {
                return await SubmitAutoMinedBlockAsync(tx).ConfigureAwait(false);
            }

            return await SendRawTransactionAsync(tx).ConfigureAwait(false);
        }

        // Instant transaction confirmation is opt-in via the chain.AutoMine setting and only
        // supported on single-node chains, where the express process holds every consensus key.
        internal static bool ShouldAutoMine(ExpressChain chain)
            => chain.ConsensusNodes.Count == 1
                && chain.TryReadSetting<bool>("chain.AutoMine", bool.TryParse, out var autoMine)
                && autoMine;

        // Confirm the transaction immediately by wrapping it in a consensus-signed block and
        // submitting the block, the same way OfflineNode.SubmitTransactionAsync and
        // FastForwardAsync already do, instead of waiting out the dBFT block interval.
        // Submitting can race an in-flight dBFT proposal at the same height (the first block
        // at a height wins), so retry once on the new tip and fall back to the mempool if the
        // race is lost twice.
        async Task<UInt256> SubmitAutoMinedBlockAsync(Transaction tx)
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var prevHash = await rpcClient.GetBestBlockHashAsync().ConfigureAwait(false);
                var prevHeaderHex = await rpcClient.GetBlockHeaderHexAsync($"{prevHash}").ConfigureAwait(false);
                var prevHeader = Convert.FromBase64String(prevHeaderHex).AsSerializable<Header>();

                var block = BlockProducer.CreateSignedBlock(prevHeader,
                    consensusNodesKeys.Value,
                    ProtocolSettings.Network,
                    new[] { tx });
                try
                {
                    await rpcClient.SubmitBlockAsync(block.ToArray()).ConfigureAwait(false);
                    return tx.Hash;
                }
                catch (RpcException)
                {
                    // lost the race with a dBFT-proposed block at this height
                }
            }

            return await SendRawTransactionAsync(tx).ConfigureAwait(false);
        }

        public async Task<UInt256> SubmitOracleResponseAsync(OracleResponse response, IReadOnlyList<ECPoint> oracleNodes)
        {
            var jsonTx = await rpcClient.RpcSendAsync("expresscreateoracleresponsetx", response.ToJson()).ConfigureAwait(false);
            var tx = Convert.FromBase64String(jsonTx.AsString()).AsSerializable<Transaction>();
            NodeUtility.SignOracleResponseTransaction(ProtocolSettings, chain, tx, oracleNodes);

            return await SendRawTransactionAsync(tx).ConfigureAwait(false);
        }

        async Task<UInt256> SendRawTransactionAsync(Transaction tx)
        {
            try
            {
                return await rpcClient.SendRawTransactionAsync(tx).ConfigureAwait(false);
            }
            catch (RpcException ex) when (IsPolicyFail(ex))
            {
                throw CreatePolicyFailException(ex, tx);
            }
        }

        internal static bool IsPolicyFail(RpcException ex)
            => ex.HResult == RpcPolicyFailedCode
            || ex.Message.Contains("PolicyFail", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("Policy check failed", StringComparison.OrdinalIgnoreCase);

        internal static Exception CreatePolicyFailException(RpcException ex, Transaction tx)
        {
            var systemFee = FormatGas(tx.SystemFee);
            var maxBlockSystemFee = FormatGas(DefaultMaxBlockSystemFee);

            var hint = tx.SystemFee > DefaultMaxBlockSystemFee
                ? $" The transaction system fee exceeds the default DBFT MaxBlockSystemFee of {maxBlockSystemFee} GAS."
                : $" The transaction system fee does not exceed the default DBFT MaxBlockSystemFee of {maxBlockSystemFee} GAS; check whether any signer or target contract is blocked by Policy or whether the node uses a lower MaxBlockSystemFee setting.";

            return new Exception(
                $"Transaction rejected by node policy (PolicyFail). System fee: {systemFee} GAS.{hint} Contract deployment and update transactions include storage fees based on NEF and manifest size. Increase the DBFT MaxBlockSystemFee setting or reduce the transaction system fee. Original RPC error: {ex.Message}",
                ex);
        }

        internal static string FormatGas(long value)
            => $"{new BigDecimal((BigInteger)value, NativeContract.GAS.Decimals)}";

        public async Task<Block> GetBlockAsync(UInt256 blockHash)
        {
            var rpcBlock = await rpcClient.GetBlockAsync(blockHash.ToString()).ConfigureAwait(false);
            return rpcBlock.Block;
        }

        public async Task<Block> GetBlockAsync(uint blockIndex)
        {
            var rpcBlock = await rpcClient.GetBlockAsync(blockIndex.ToString()).ConfigureAwait(false);
            return rpcBlock.Block;
        }

        public async Task<ContractManifest> GetContractAsync(UInt160 scriptHash)
        {
            var contractState = await rpcClient.GetContractStateAsync(scriptHash.ToString()).ConfigureAwait(false);
            return contractState.Manifest;
        }

        public async Task<Block> GetLatestBlockAsync()
        {
            var hash = await rpcClient.GetBestBlockHashAsync().ConfigureAwait(false);
            return await GetBlockAsync(hash).ConfigureAwait(false);
        }

        public async Task<(Transaction tx, Neo.Network.RPC.Models.RpcApplicationLog? appLog)> GetTransactionAsync(UInt256 txHash)
        {
            var hash = txHash.ToString();
            var response = await rpcClient.GetRawTransactionAsync(hash).ConfigureAwait(false);
            RpcApplicationLog? log = null;
            try
            {
                log = await rpcClient.GetApplicationLogAsync(hash).ConfigureAwait(false);
            }
            catch (RpcException ex) when (IsMissingApplicationLog(ex))
            {
                // Mempool / unconfirmed txs have no application log yet.
            }

            return (response.Transaction, log);
        }

        internal static bool IsMissingApplicationLog(RpcException ex)
            => ex.HResult == -100;

        public Task<uint> GetTransactionHeightAsync(UInt256 txHash)
        {
            return rpcClient.GetTransactionHeightAsync(txHash.ToString());
        }

        public async Task<IReadOnlyList<(TokenContract contract, BigInteger balance)>> ListBalancesAsync(UInt160 address)
        {
            var rpcBalances = await rpcClient.GetNep17BalancesAsync(address.ToAddress(ProtocolSettings.AddressVersion))
                .ConfigureAwait(false);
            var balanceMap = rpcBalances.Balances.ToDictionary(b => b.AssetHash, b => b.Amount);
            var contracts = await ListTokenContractsAsync().ConfigureAwait(false);
            // ListTokenContractsAsync returns both NEP-11 and NEP-17 contracts; filter to
            // NEP-17 to match the offline node (OfflineNode.ListBalances) so this NEP-17
            // balance view does not list NEP-11 contracts as spurious zero-balance rows.
            return contracts
                .Where(c => c.Standard == TokenStandard.Nep17)
                .Select(c => (c, balanceMap.TryGetValue(c.ScriptHash, out var value) ? value : 0)).ToList();
        }

        public async Task<IReadOnlyList<(UInt160 hash, ContractManifest manifest)>> ListContractsAsync()
        {
            var json = await rpcClient.RpcSendAsync("expresslistcontracts").ConfigureAwait(false);

            if (json is not null && json is JArray array)
            {
                return array
                    .Select(j => (
                        UInt160.Parse(j!["hash"]!.AsString()),
                        ContractManifest.FromJson((JObject)j["manifest"]!)))
                    .ToList();
            }

            return Array.Empty<(UInt160 hash, ContractManifest manifest)>();
        }

        public async Task<IReadOnlyList<TokenContract>> ListTokenContractsAsync()
        {
            var json = await rpcClient.RpcSendAsync("expresslisttokencontracts").ConfigureAwait(false);

            if (json is not null && json is JArray array)
            {
                return array.Select(j => TokenContract.FromJson(j!)).ToList();
            }

            return Array.Empty<TokenContract>();
        }

        public async Task<IReadOnlyList<string>> ListNftTokenIdsAsync(UInt160 address, UInt160 assetHash)
        {
            var json = await rpcClient.RpcSendAsync("getnep11balances", address.ToAddress(ProtocolSettings.AddressVersion))
                .ConfigureAwait(false);

            return ParseNftTokenIds(json, assetHash);
        }

        internal static IReadOnlyList<string> ParseNftTokenIds(JToken? json, UInt160 assetHash)
        {
            if (json is JObject obj && obj["balance"] is JArray balances)
            {
                return balances
                    .OfType<JObject>()
                    .Where(balance => UInt160.Parse(balance["assethash"]!.AsString()) == assetHash)
                    .SelectMany(balance => ((JArray?)balance["tokens"])?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                    .Select(token => Convert.ToBase64String(token["tokenid"]!.AsString().HexToBytes()))
                    .ToList();
            }

            return Array.Empty<string>();
        }

        public async Task<IReadOnlyList<(ulong requestId, OracleRequest request)>> ListOracleRequestsAsync()
        {
            var json = await rpcClient.RpcSendAsync("expresslistoraclerequests").ConfigureAwait(false);

            if (json is not null && json is JArray array)
            {
                return array.Select(j => FromJson(j!)).ToList();
            }
            return Array.Empty<(ulong, OracleRequest)>();

            (ulong, OracleRequest) FromJson(JToken json)
            {
                var id = ulong.Parse(json["requestid"]!.AsString());
                var originalTxId = UInt256.Parse(json["originaltxid"]!.AsString());
                var gasForResponse = long.Parse(json["gasforresponse"]!.AsString());
                var url = json["url"]!.AsString();
                var filter = json["filter"]!.AsString();
                var callbackContract = UInt160.Parse(json["callbackcontract"]!.AsString());
                var callbackMethod = json["callbackmethod"]!.AsString();
                var userData = Convert.FromBase64String(json["userdata"]!.AsString());

                return (id, new OracleRequest
                {
                    OriginalTxid = originalTxId,
                    CallbackContract = callbackContract,
                    CallbackMethod = callbackMethod,
                    Filter = filter,
                    GasForResponse = gasForResponse,
                    Url = url,
                    UserData = userData,
                });
            }
        }

        public async Task<IReadOnlyList<(string key, string value)>> ListStoragesAsync(UInt160 scriptHash)
        {
            // Express storage listing must remain independent of findstorage's pagination format.
            var json = await rpcClient.RpcSendAsync("expressgetcontractstorage", scriptHash.ToString())
                .ConfigureAwait(false);

            if (json is null)
                return Array.Empty<(string, string)>();

            if (json is not JArray array)
                throw new InvalidOperationException("Unexpected expressgetcontractstorage response: expected an array.");

            return array
                .Select(s => (s!["key"]!.AsString(), s!["value"]!.AsString()))
                .ToList();
        }

        public async Task<int> PersistContractAsync(ContractState state, IReadOnlyList<(string key, string value)> storagePairs, ContractCommand.OverwriteForce force)
        {
            if (chain.ConsensusNodes.Count != 1)
            {
                throw new ArgumentException("Contract download is only supported for single-node consensus");
            }

            JObject o = new JObject();
            o["state"] = state.ToJson();

            JArray storage = new JArray();
            foreach (var pair in storagePairs)
            {
                JObject kv = new JObject();
                kv["key"] = pair.key;
                kv["value"] = pair.value;
                storage.Add(kv);
            }

            o["storage"] = storage;
            o["force"] = force;

            var response = await rpcClient.RpcSendAsync("expresspersistcontract", o).ConfigureAwait(false);
            return (int)response.AsNumber();
        }

        public async Task<int> PersistStorageKeyValueAsync(UInt160 scripthash, (string key, string value) storagePair)
        {
            if (chain.ConsensusNodes.Count != 1)
            {
                throw new ArgumentException("Contract storage update is only supported for single-node consensus");
            }

            var state = await rpcClient.GetContractStateAsync(scripthash.ToString()).ConfigureAwait(false);
            if (state is null)
            {
                throw new Exception(NodeUtility.ContractNotFoundMessage(scripthash));
            }

            var o = BuildPersistStoragePayload(state.ToJson(), storagePair);

            var response = await rpcClient.RpcSendAsync("expresspersiststorage", o).ConfigureAwait(false);
            return (int)response.AsNumber();
        }

        internal static JObject BuildPersistStoragePayload(JToken state, (string key, string value) storagePair)
        {
            var o = new JObject();
            o["state"] = state;

            var storage = new JArray();
            var kv = new JObject();
            kv["key"] = storagePair.key;
            kv["value"] = storagePair.value;
            storage.Add(kv);
            o["storage"] = storage;

            // The ExpressPersistStorage RPC handler requires a "force" property
            // (it does Enum.Parse<OverwriteForce> on it), and the offline path
            // always persists storage with OverwriteForce.None. Omitting it made
            // every storage update against a running node fail with the server
            // error "Invalid params: missing 'force'".
            o["force"] = ContractCommand.OverwriteForce.None;
            return o;
        }

        public async IAsyncEnumerable<(uint blockIndex, NotificationRecord notification)> EnumerateNotificationsAsync(IReadOnlySet<UInt160>? contractFilter, IReadOnlySet<string>? eventFilter)
        {
            var contractsArg = new JArray((contractFilter ?? Enumerable.Empty<UInt160>())
                .Select(c => new JString($"{c}")));
            var eventsArg = new JArray((eventFilter ?? Enumerable.Empty<string>())
                .Select(e => new JString(e)));

            var count = 0;
            while (true)
            {
                var json = await rpcClient.RpcSendAsync("expressenumnotifications", contractsArg, eventsArg, count, 3)
                    .ConfigureAwait(false);

                var truncated = json["truncated"]!.AsBoolean();
                var values = (JArray)json["notifications"]!;

                foreach (var v in values)
                {
                    var blockIndex = (uint)v!["block-index"]!.AsNumber();
                    var scriptHash = UInt160.Parse(v["script-hash"]!.AsString());
                    var eventName = v["event-name"]!.AsString();
                    var invType = (InventoryType)(byte)v["inventory-type"]!.AsNumber();
                    var invHash = UInt256.Parse(v["inventory-hash"]!.AsString());
                    var state = (Neo.VM.Types.Array)Neo.Network.RPC.Utility.StackItemFromJson((JObject)v["state"]!);
                    var notification = new NotificationRecord(scriptHash, eventName, state, invType, invHash);
                    yield return (blockIndex, notification);
                }

                if (!truncated)
                    break;

                count += values.Count;
            }
        }

        public async Task<bool> IsNep17CompliantAsync(UInt160 contractHash)
        {
            var json = await rpcClient.RpcSendAsync("expressisnep17compliant", contractHash.ToString()).ConfigureAwait(false);

            if (json != null && json is JBoolean)
                return json.AsBoolean();
            return false;
        }

        public async Task<bool> IsNep11CompliantAsync(UInt160 contractHash)
        {
            var json = await rpcClient.RpcSendAsync("expressisnep11compliant", contractHash.ToString()).ConfigureAwait(false);

            if (json != null && json is JBoolean)
                return json.AsBoolean();
            return false;
        }
    }
}
