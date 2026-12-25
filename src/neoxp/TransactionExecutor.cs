// Copyright (C) 2015-2026 The Neo Project.
//
// TransactionExecutor.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo;
using Neo.BlockchainToolkit;
using Neo.Cryptography.ECC;
using Neo.Extensions;
using Neo.Network.P2P.Payloads;
using Neo.Network.RPC;
using Neo.Network.RPC.Models;
using Neo.SmartContract;
using Neo.SmartContract.Iterators;
using Neo.SmartContract.Native;
using Neo.VM;
using NeoExpress.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OneOf;
using OneOf.Types;
using System.IO.Abstractions;
using System.Numerics;
using static Neo.BlockchainToolkit.Constants;
using static Neo.BlockchainToolkit.Utility;

namespace NeoExpress
{
    using All = OneOf.Types.All;

    class TransactionExecutor : IDisposable
    {
        internal const long MaxOracleResponseFileBytes = 4 * 1024 * 1024;

        internal readonly record struct CandidateInfo(string PublicKey, BigInteger Votes);

        readonly ExpressChainManager chainManager;
        readonly IExpressNode expressNode;
        readonly IFileSystem fileSystem;
        readonly bool json;
        readonly System.IO.TextWriter writer;

        public TransactionExecutor(IFileSystem fileSystem, ExpressChainManager chainManager, bool trace, bool json, TextWriter writer)
            : this(fileSystem, chainManager, chainManager.GetExpressNode(trace), json, writer)
        {
        }

        internal TransactionExecutor(IFileSystem fileSystem, ExpressChainManager chainManager, IExpressNode expressNode, bool json, TextWriter writer)
        {
            this.chainManager = chainManager;
            this.expressNode = expressNode;
            this.fileSystem = fileSystem;
            this.json = json;
            this.writer = writer;
        }

        public void Dispose()
        {
            expressNode.Dispose();
        }

        public IExpressNode ExpressNode => expressNode;

        public async Task ContractUpdateAsync(string contract, string nefFilePath, string accountName, string password, WitnessScope witnessScope, object? data = null, decimal additionalGas = 0m)
        {
            if (!chainManager.TryGetSigningAccount(accountName, password, out var wallet, out var accountHash))
            {
                throw new Exception($"{accountName} account not found.");
            }

            var parser = await expressNode.GetContractParameterParserAsync(chainManager.Chain).ConfigureAwait(false);
            var scriptHash = parser.TryLoadScriptHash(contract, out var value)
                ? value
                : UInt160.TryParse(contract, out var uint160)
                    ? uint160
                    : throw new InvalidOperationException($"contract \"{contract}\" not found");

            var originalManifest = await expressNode.GetContractAsync(scriptHash).ConfigureAwait(false);
            var updateMethod1 = originalManifest.Abi.GetMethod("update", 2);
            var updateMethod2 = originalManifest.Abi.GetMethod("update", 3);
            if (updateMethod1 == null && updateMethod2 == null)
            {
                throw new Exception($"update method on {contract} contract not found.");
            }
            if ((updateMethod1?.Parameters[0].Type != ContractParameterType.ByteArray || updateMethod1?.Parameters[1].Type != ContractParameterType.String) &&
                (updateMethod2?.Parameters[0].Type != ContractParameterType.ByteArray || updateMethod2?.Parameters[1].Type != ContractParameterType.String))
            {
                throw new Exception($"update method on {contract} contract has unexpected signature.");
            }

            var (nefFile, manifest) = await fileSystem.LoadContractAsync(nefFilePath).ConfigureAwait(false);
            var txHash = await expressNode
                .UpdateAsync(scriptHash, nefFile, manifest, wallet, accountHash, witnessScope, data, additionalGas)
                .ConfigureAwait(false);
            await expressNode.EnsureTransactionSucceededAsync(txHash).ConfigureAwait(false);
            await writer.WriteTxHashAsync(txHash, "Update", json, confirmed: true).ConfigureAwait(false);
        }

        public async Task ContractDeployAsync(string contract, string accountName, string password, WitnessScope witnessScope, string data, bool force, decimal additionalGas = 0m)
        {
            if (!chainManager.TryGetSigningAccount(accountName, password, out var wallet, out var accountHash))
            {
                throw new Exception($"{accountName} account not found.");
            }

            var (nefFile, manifest) = await fileSystem.LoadContractAsync(contract).ConfigureAwait(false);
            var contractHash = Neo.SmartContract.Helper.GetContractHash(accountHash, nefFile.CheckSum, manifest.Name);
            var existing = await expressNode.ListContractsAsync(manifest.Name).ConfigureAwait(false);
            if (existing.Any(candidate => candidate.hash == contractHash))
            {
                var onChainManifest = existing.First(candidate => candidate.hash == contractHash).manifest;
                if (!ExpressNodeExtensions.HasUpdateMethod(onChainManifest))
                {
                    throw new Exception(
                        $"Contract {manifest.Name} ({contractHash}) is already deployed and has no update method. " +
                        "Restore a checkpoint or reset the chain to remove it, then deploy again.");
                }
                if (!force)
                {
                    throw new Exception($"Contract named {manifest.Name} already deployed. Use --force to update the existing contract.");
                }

                var updateTxHash = await expressNode
                    .UpdateAsync(contractHash, nefFile, manifest, wallet, accountHash, witnessScope,
                        string.IsNullOrEmpty(data) ? null : data, additionalGas)
                    .ConfigureAwait(false);
                await expressNode.EnsureTransactionSucceededAsync(updateTxHash).ConfigureAwait(false);
                await WriteDeployResultAsync(manifest.Name, contractHash, updateTxHash, "Update").ConfigureAwait(false);
                return;
            }

            if (!force)
            {
                if (existing.Count > 0)
                {
                    throw new Exception($"Contract named {manifest.Name} already deployed. Use --force to deploy contract with conflicting name.");
                }

                if (manifest.SupportedStandards.Contains("NEP-11") && manifest.SupportedStandards.Contains("NEP-17"))
                {
                    throw new Exception($"{manifest.Name} Contract declares support for both NEP-11 and NEP-17 standards. Use --force to deploy contract with invalid supported standards declarations.");
                }

                if (manifest.SupportedStandards.Contains("NEP-17"))
                {
                    var nep17CompliantErrors = manifest.Nep17CompliantErrors();
                    if (nep17CompliantErrors.Count > 0)
                    {
                        foreach (var error in nep17CompliantErrors)
                        {
                            Console.WriteLine(error);
                        }
                        throw new Exception($"{manifest.Name} Contract declares support for NEP-17 standards. However is not NEP-17 compliant. Invalid methods/events.");
                    }
                }

                if (manifest.SupportedStandards.Contains("NEP-11"))
                {
                    var nep11CompliantErrors = manifest.Nep11CompliantErrors();
                    if (nep11CompliantErrors.Count() > 0)
                    {
                        foreach (var error in nep11CompliantErrors)
                        {
                            Console.WriteLine(error);
                        }
                        throw new Exception($"{manifest.Name} Contract declares support for NEP-11 standards. However is not NEP-11 compliant. Invalid methods/events.");
                    }
                }

                if (manifest.SupportedStandards.Contains("NEP-24"))
                {
                    var nep24CompliantErrors = manifest.Nep24CompliantErrors();
                    if (nep24CompliantErrors.Count() > 0)
                    {
                        foreach (var error in nep24CompliantErrors)
                        {
                            Console.WriteLine(error);
                        }
                        throw new Exception($"{manifest.Name} Contract declares support for NEP-24 standards. However is not NEP-24 compliant. Invalid methods/events.");
                    }
                }

                if (manifest.SupportedStandards.Contains("NEP-26"))
                {
                    var nep26CompliantErrors = manifest.Nep26CompliantErrors();
                    if (nep26CompliantErrors.Count() > 0)
                    {
                        foreach (var error in nep26CompliantErrors)
                        {
                            Console.WriteLine(error);
                        }
                        throw new Exception($"{manifest.Name} Contract declares support for NEP-26 standards. However is not NEP-26 compliant. Invalid methods/events.");
                    }
                }

                if (manifest.SupportedStandards.Contains("NEP-27"))
                {
                    var nep27CompliantErrors = manifest.Nep27CompliantErrors();
                    if (nep27CompliantErrors.Count() > 0)
                    {
                        foreach (var error in nep27CompliantErrors)
                        {
                            Console.WriteLine(error);
                        }
                        throw new Exception($"{manifest.Name} Contract declares support for NEP-27 standards. However is not NEP-27 compliant. Invalid methods/events.");
                    }
                }
            }

            ContractParameter dataParam;
            if (string.IsNullOrEmpty(data))
            {
                dataParam = new ContractParameter(ContractParameterType.Any);
            }
            else
            {
                var parser = await expressNode.GetContractParameterParserAsync(chainManager.Chain).ConfigureAwait(false);
                dataParam = parser.ParseParameter(data);
            }

            var txHash = await expressNode
                .DeployAsync(nefFile, manifest, wallet, accountHash, witnessScope, dataParam, additionalGas)
                .ConfigureAwait(false);
            await expressNode.EnsureTransactionSucceededAsync(txHash).ConfigureAwait(false);
            await WriteDeployResultAsync(manifest.Name, contractHash, txHash, "Deployment").ConfigureAwait(false);
        }

        private async Task WriteDeployResultAsync(string name, UInt160 contractHash, UInt256 txHash, string action)
        {
            if (json)
            {
                using var jsonWriter = new JsonTextWriter(writer) { Formatting = Formatting.Indented };
                await jsonWriter.WriteStartObjectAsync().ConfigureAwait(false);
                await jsonWriter.WritePropertyNameAsync("contract-name").ConfigureAwait(false);
                await jsonWriter.WriteValueAsync(name).ConfigureAwait(false);
                await jsonWriter.WritePropertyNameAsync("contract-hash").ConfigureAwait(false);
                await jsonWriter.WriteValueAsync($"{contractHash}").ConfigureAwait(false);
                await jsonWriter.WritePropertyNameAsync("tx-hash").ConfigureAwait(false);
                await jsonWriter.WriteValueAsync($"{txHash}").ConfigureAwait(false);
                await jsonWriter.WritePropertyNameAsync("action").ConfigureAwait(false);
                await jsonWriter.WriteValueAsync(action).ConfigureAwait(false);
                await jsonWriter.WriteEndObjectAsync().ConfigureAwait(false);
            }
            else
            {
                await writer.WriteLineAsync($"{action} of {name} ({contractHash}) Transaction {txHash} confirmed").ConfigureAwait(false);
            }
        }

        public async Task<Script> LoadInvocationScriptAsync(string invocationFile)
        {
            if (!fileSystem.File.Exists(invocationFile))
            {
                throw new Exception($"Invocation file {invocationFile} couldn't be found");
            }

            var parser = await expressNode.GetContractParameterParserAsync(chainManager.Chain).ConfigureAwait(false);
            return await parser.LoadInvocationScriptAsync(invocationFile).ConfigureAwait(false);
        }

        public ContractParameter ContractParameterParser(string parameterJson)
        {
            var parser = new ContractParameterParser(expressNode.ProtocolSettings, chainManager.Chain.TryGetAccountHash);
            return parser.ParseParameter(parameterJson);
        }

        public async Task<Script> BuildInvocationScriptAsync(string contract, string operation, IReadOnlyList<string>? arguments = null)
        {
            if (string.IsNullOrEmpty(operation))
                throw new InvalidOperationException($"invalid contract operation \"{operation}\"");

            var parser = await expressNode.GetContractParameterParserAsync(chainManager.Chain).ConfigureAwait(false);
            var scriptHash = parser.TryLoadScriptHash(contract, out var value)
                ? value
                : UInt160.TryParse(contract, out var uint160)
                    ? uint160
                    : throw new InvalidOperationException($"contract \"{contract}\" not found");

            arguments ??= Array.Empty<string>();
            var @params = new ContractParameter[arguments.Count];
            for (int i = 0; i < arguments.Count; i++)
            {
                @params[i] = ConvertArg(arguments[i], parser);
            }

            using var scriptBuilder = new ScriptBuilder();
            scriptBuilder.EmitDynamicCall(scriptHash, operation, @params);
            return scriptBuilder.ToArray();
        }

        internal static ContractParameter ConvertArg(string arg, ContractParameterParser parser)
        {
            if (bool.TryParse(arg, out var boolArg))
            {
                return new ContractParameter()
                {
                    Type = ContractParameterType.Boolean,
                    Value = boolArg
                };
            }

            if (long.TryParse(arg, out var longArg))
            {
                return new ContractParameter()
                {
                    Type = ContractParameterType.Integer,
                    Value = new BigInteger(longArg)
                };
            }

            // Newtonsoft reads a bare 0x-prefixed value as a hex integer literal, so a hex
            // argument would become an Integer instead of a ByteArray. Leave those to the
            // string parser, which treats 0x-prefixed hex as bytes.
            if (!arg.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    return parser.ParseParameter(JToken.Parse(arg));
                }
                catch { }
            }

            return parser.ParseParameter(arg);
        }

        public async Task ContractInvokeAsync(Script script, string accountName, string password, WitnessScope witnessScope, decimal additionalGas = 0m, bool force = false, bool wait = false)
        {
            if (!chainManager.TryGetSigningAccount(accountName, password, out var wallet, out var accountHash))
            {
                throw new Exception($"{accountName} account not found.");
            }

            var txHash = await expressNode.ExecuteAsync(wallet, accountHash, witnessScope, script, additionalGas,
                rejectOnFault: !force).ConfigureAwait(false);
            if (wait)
            {
                var log = await expressNode.WaitForApplicationLogAsync(txHash).ConfigureAwait(false);
                await WriteApplicationLogResultAsync(txHash, log).ConfigureAwait(false);
            }
            else
            {
                await writer.WriteTxHashAsync(txHash, "Invocation", json).ConfigureAwait(false);
            }
        }

        async Task WriteApplicationLogResultAsync(UInt256 txHash, RpcApplicationLog log)
        {
            var execution = log.Executions.FirstOrDefault(e => e.Trigger == TriggerType.Application)
                ?? log.Executions[0];

            if (json)
            {
                var jsonObject = new Neo.Json.JObject
                {
                    ["tx-hash"] = txHash.ToString(),
                    ["trigger"] = execution.Trigger,
                    ["vmstate"] = execution.VMState,
                    ["gasconsumed"] = execution.GasConsumed.ToString(),
                };
                if (!string.IsNullOrEmpty(execution.ExceptionMessage))
                {
                    jsonObject["exception"] = execution.ExceptionMessage;
                }
                try
                {
                    var stack = execution.Stack ?? new List<Neo.VM.Types.StackItem>();
                    jsonObject["stack"] = new Neo.Json.JArray(stack.Select(item => item.ToJson()));
                }
                catch (InvalidOperationException)
                {
                    jsonObject["stack"] = "error: recursive reference";
                }
                var notifications = execution.Notifications ?? new List<RpcNotifyEventArgs>();
                jsonObject["notifications"] = new Neo.Json.JArray(notifications.Select(n => n.ToJson()));

                await writer.WriteLineAsync(jsonObject.ToString(true)).ConfigureAwait(false);
            }
            else
            {
                await WriteExecutionResultAsync(
                    writer,
                    execution.VMState,
                    execution.GasConsumed,
                    execution.ExceptionMessage,
                    execution.Stack,
                    txHash).ConfigureAwait(false);
            }
        }

        public async Task InvokeForResultsAsync(Script script, string accountName, WitnessScope witnessScope)
        {
            Signer? signer = chainManager.TryGetSigningAccount(accountName, string.Empty, out _, out var accountHash)
                ? new Signer
                {
                    Account = accountHash,
                    Scopes = witnessScope,
                    AllowedContracts = Array.Empty<UInt160>(),
                    AllowedGroups = Array.Empty<ECPoint>()
                }
                : null;

            var result = await expressNode.InvokeAsync(script, signer).ConfigureAwait(false);
            if (json)
            {
                await writer.WriteLineAsync(result.ToJson().ToString(true)).ConfigureAwait(false);
            }
            else
            {
                await WriteExecutionResultAsync(
                    writer,
                    result.State,
                    result.GasConsumed,
                    result.Exception,
                    result.Stack).ConfigureAwait(false);
            }
        }

        static async Task WriteExecutionResultAsync(
            System.IO.TextWriter writer,
            VMState state,
            long gasConsumed,
            string? exception,
            IReadOnlyList<Neo.VM.Types.StackItem>? stack,
            UInt256? txHash = null)
        {
            await writer.WriteLineAsync($"VM State:     {state}").ConfigureAwait(false);
            await writer.WriteLineAsync($"Gas Consumed: {gasConsumed}").ConfigureAwait(false);
            if (!string.IsNullOrEmpty(exception))
            {
                await writer.WriteLineAsync($"Exception:   {exception}").ConfigureAwait(false);
            }
            if (stack is { Count: > 0 })
            {
                await writer.WriteLineAsync("Result Stack:").ConfigureAwait(false);
                for (int i = 0; i < stack.Count; i++)
                {
                    await WriteStackItemAsync(writer, stack[i]).ConfigureAwait(false);
                }
            }
            if (txHash is not null)
            {
                await writer.WriteLineAsync($"Transaction: {txHash}").ConfigureAwait(false);
            }

            static async Task WriteStackItemAsync(System.IO.TextWriter writer, Neo.VM.Types.StackItem item, int indent = 1, string prefix = "")
            {
                switch (item)
                {
                    case Neo.VM.Types.Boolean _:
                        await WriteLineAsync(item.GetBoolean() ? "true" : "false").ConfigureAwait(false);
                        break;
                    case Neo.VM.Types.Integer @int:
                        await WriteLineAsync(@int.GetInteger().ToString()).ConfigureAwait(false);
                        break;
                    case Neo.VM.Types.Buffer buffer:
                        await WriteLineAsync(buffer.GetSpan().ToHexString()).ConfigureAwait(false);
                        break;
                    case Neo.VM.Types.ByteString byteString:
                        if (byteString.GetSpan().TryGetUtf8String(out var text))
                        {
                            await WriteLineAsync($"{byteString.GetSpan().ToHexString()}({text.EscapeString()})").ConfigureAwait(false);
                        }
                        else
                        {
                            await WriteLineAsync(byteString.GetSpan().ToHexString()).ConfigureAwait(false);
                        }
                        break;
                    case Neo.VM.Types.Null _:
                        await WriteLineAsync("<null>").ConfigureAwait(false);
                        break;
                    case Neo.VM.Types.Array array:
                        if (item is Neo.VM.Types.Struct)
                            await WriteLineAsync($"Struct: ({array.Count})").ConfigureAwait(false);
                        else
                            await WriteLineAsync($"Array: ({array.Count})").ConfigureAwait(false);
                        for (int i = 0; i < array.Count; i++)
                        {
                            await WriteStackItemAsync(writer, array[i], indent + 1).ConfigureAwait(false);
                        }
                        break;
                    case Neo.VM.Types.Map map:
                        await WriteLineAsync($"Map: ({map.Count})").ConfigureAwait(false);
                        foreach (var m in map)
                        {
                            await WriteStackItemAsync(writer, m.Key, indent + 1, "key:   ").ConfigureAwait(false);
                            await WriteStackItemAsync(writer, m.Value, indent + 1, "value: ").ConfigureAwait(false);
                        }
                        break;
                    case Neo.VM.Types.Pointer pointer:
                        await WriteLineAsync($"{pointer.Type}: {pointer.Position}").ConfigureAwait(false);
                        break;
                    case Neo.VM.Types.InteropInterface iop:
                        switch (iop.GetInterface<object>())
                        {
                            case IIterator iter:
                                await WriteLineAsync($"{iop.Type}: ({iter.GetType().Name})").ConfigureAwait(false);
                                while (iter.Next())
                                    await WriteStackItemAsync(writer, iter.Value(out _), indent + 1).ConfigureAwait(false);
                                break;
                            case Neo.Json.JObject json when json.Properties.Count == 0
                                || (json.Properties.Count == 1 && json.ContainsProperty("type")):
                                await WriteLineAsync($"{iop.Type}").ConfigureAwait(false);
                                break;
                            case Neo.Json.JObject json:
                                await WriteLineAsync($"{iop.Type}: {json}").ConfigureAwait(false);
                                break;
                            case { } value:
                                var formatted = value.ToString();
                                await WriteLineAsync(string.IsNullOrEmpty(formatted) ? $"{iop.Type}" : $"{iop.Type}: {formatted}").ConfigureAwait(false);
                                break;
                            default:
                                await WriteLineAsync($"{iop.Type}").ConfigureAwait(false);
                                break;
                        }
                        break;
                }

                async Task WriteLineAsync(string value)
                {
                    for (var i = 0; i < indent; i++)
                    {
                        await writer.WriteAsync("  ").ConfigureAwait(false);
                    }

                    if (!string.IsNullOrEmpty(prefix))
                    {
                        await writer.WriteAsync(prefix).ConfigureAwait(false);
                    }

                    await writer.WriteLineAsync(value).ConfigureAwait(false);
                }
            }
        }

        public async Task OracleEnableAsync(string accountName, string password)
        {
            if (!chainManager.TryGetSigningAccount(accountName, password, out var wallet, out var accountHash))
            {
                throw new Exception($"{accountName} account not found.");
            }

            var oracles = chainManager.Chain.ConsensusNodes
                .Select(n => DevWalletAccount.FromExpressWalletAccount(chainManager.ProtocolSettings, n.Wallet.DefaultAccount ?? throw new Exception()))
                .Select(a => a.GetKey()?.PublicKey ?? throw new Exception());
            var txHash = await expressNode.DesignateOracleRolesAsync(wallet, accountHash, oracles).ConfigureAwait(false);
            await writer.WriteTxHashAsync(txHash, "Oracle Enable", json).ConfigureAwait(false);
        }

        public async Task OracleResponseAsync(string url, string responsePath, ulong? requestId = null)
        {
            var responseJson = await LoadOracleResponseJsonAsync(fileSystem, responsePath).ConfigureAwait(false);

            var txHashes = await expressNode.SubmitOracleResponseAsync(url, OracleResponseCode.Success, responseJson, requestId).ConfigureAwait(false);

            if (json)
            {
                using var jsonWriter = new Newtonsoft.Json.JsonTextWriter(writer);
                await jsonWriter.WriteStartArrayAsync().ConfigureAwait(false);
                for (int i = 0; i < txHashes.Count; i++)
                {
                    await jsonWriter.WriteValueAsync(txHashes[i].ToString()).ConfigureAwait(false);
                }
                await jsonWriter.WriteEndArrayAsync().ConfigureAwait(false);
            }
            else
            {
                if (txHashes.Count == 0)
                {
                    await writer.WriteLineAsync("No oracle response transactions submitted").ConfigureAwait(false);
                }
                else
                {
                    await writer.WriteLineAsync("Oracle response transactions submitted:").ConfigureAwait(false);
                    for (int i = 0; i < txHashes.Count; i++)
                    {
                        await writer.WriteLineAsync($"    {txHashes[i]}").ConfigureAwait(false);
                    }
                }
            }
        }

        internal static async Task<JObject> LoadOracleResponseJsonAsync(IFileSystem fileSystem, string responsePath, CancellationToken token = default)
        {
            if (!fileSystem.File.Exists(responsePath))
                throw new Exception($"Response File {responsePath} couldn't be found");

            var fileInfo = fileSystem.FileInfo.New(responsePath);
            if ((fileInfo.Attributes & FileAttributes.Directory) == FileAttributes.Directory)
                throw new Exception($"Oracle response file {responsePath} is invalid: path is a directory");

            if (fileInfo.Length > MaxOracleResponseFileBytes)
                throw new Exception($"Oracle response file {responsePath} is invalid: file is larger than {MaxOracleResponseFileBytes} bytes");

            try
            {
                using var stream = fileSystem.File.OpenRead(responsePath);
                using var memory = new MemoryStream();

                await stream.CopyToAsync(memory, 81920, token).ConfigureAwait(false);
                memory.Position = 0;
                using var reader = new StreamReader(memory);
                using var jsonReader = new JsonTextReader(reader);
                return await JObject.LoadAsync(jsonReader, token).ConfigureAwait(false);
            }
            catch (JsonException ex)
            {
                throw new Exception($"Oracle response file {responsePath} is invalid JSON: {ex.Message}");
            }
            catch (IOException ex)
            {
                throw new Exception($"Oracle response file {responsePath} is invalid: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new Exception($"Oracle response file {responsePath} is invalid: {ex.Message}");
            }
            catch (NotSupportedException ex)
            {
                throw new Exception($"Oracle response file {responsePath} is invalid: {ex.Message}");
            }
        }

        public async Task TransferAsync(string quantity, string asset, string sender, string password, string receiver, string data)
        {
            if (!chainManager.TryGetSigningAccount(sender, password, out var senderWallet, out var senderAccountHash))
            {
                throw new Exception($"{sender} sender not found.");
            }

            var getHashResult = await expressNode.TryGetAccountHashAsync(chainManager.Chain, receiver).ConfigureAwait(false);
            if (getHashResult.TryPickT1(out _, out var receiverHash))
            {
                throw new Exception($"{receiver} account not found.");
            }

            ContractParameter? dataParam = null;
            if (!string.IsNullOrEmpty(data))
            {
                var parser = await expressNode.GetContractParameterParserAsync(chainManager.Chain).ConfigureAwait(false);
                dataParam = parser.ParseParameter(data);
            }

            var assetHash = await expressNode.ParseAssetAsync(asset).ConfigureAwait(false);
            var txHash = await expressNode.TransferAsync(assetHash, ParseQuantity(quantity), senderWallet, senderAccountHash, receiverHash, dataParam);
            await writer.WriteTxHashAsync(txHash, "Transfer", json).ConfigureAwait(false);
        }

        // Quantities are always expressed with '.' as the decimal separator, so parse
        // with the invariant culture rather than the host culture (which would, for
        // example, read "1.5" as 15 where '.' is a thousands separator).
        internal static OneOf<decimal, All> ParseQuantity(string quantity)
        {
            if ("all".Equals(quantity, StringComparison.OrdinalIgnoreCase))
            {
                return new All();
            }

            // A token amount is a non-negative decimal: allow only a decimal point and
            // surrounding whitespace. The default (NumberStyles.Number) would otherwise
            // accept a leading sign (so "-5" became a negative transfer) and thousands
            // separators (so a mistyped "1,5" silently parsed as 15).
            const System.Globalization.NumberStyles styles =
                System.Globalization.NumberStyles.AllowDecimalPoint
                | System.Globalization.NumberStyles.AllowLeadingWhite
                | System.Globalization.NumberStyles.AllowTrailingWhite;

            if (decimal.TryParse(quantity, styles, System.Globalization.CultureInfo.InvariantCulture, out var amount)
                && amount >= 0)
            {
                return amount;
            }

            throw new Exception($"Invalid quantity value {quantity}");
        }

        public async Task TransferNFTAsync(string contract, string tokenId, string sender, string password, string receiver, string data)
        {
            if (!chainManager.TryGetSigningAccount(sender, password, out var senderWallet, out var senderAccountHash))
            {
                throw new Exception($"{sender} sender not found.");
            }

            if (!UInt160.TryParse(receiver, out var receiverHash)) //script hash
            {
                if (!chainManager.Chain.TryParseScriptHash(receiver, out receiverHash)) //address
                {
                    var getHashResult = await expressNode.TryGetAccountHashAsync(chainManager.Chain, receiver).ConfigureAwait(false); //wallet name
                    if (getHashResult.TryPickT1(out _, out receiverHash))
                    {
                        throw new Exception($"{receiver} account not found.");
                    }
                }
            }

            ContractParameter? dataParam = null;
            if (!string.IsNullOrEmpty(data))
            {
                var parser = await expressNode.GetContractParameterParserAsync(chainManager.Chain).ConfigureAwait(false);
                dataParam = parser.ParseParameter(data);
            }
            var parser2 = await expressNode.GetContractParameterParserAsync(chainManager.Chain).ConfigureAwait(false);
            var assetHash = parser2.TryLoadScriptHash(contract, out var value)
                ? value
                : UInt160.TryParse(contract, out var uint160)
                    ? uint160
                    : throw new InvalidOperationException($"contract \"{contract}\" not found");
            var tokenBytes = TokenIdParser.Parse(tokenId);
            var txHash = await expressNode.TransferNFTAsync(assetHash, tokenBytes, senderWallet, senderAccountHash, receiverHash, dataParam);
            await writer.WriteTxHashAsync(txHash, "TransferNFT", json).ConfigureAwait(false);
        }

        public async Task RegisterCandidateAsync(string account, string password)
        {
            if (!chainManager.TryGetSigningAccount(account, password, out var wallet, out var accountHash))
            {
                throw new Exception($"{account} account not found.");
            }
            var publicKey = wallet.GetAccount(accountHash).GetKey()?.PublicKey;
            using var builder = new ScriptBuilder();
            builder.EmitDynamicCall(NativeContract.NEO.Hash, "registerCandidate", publicKey);

            var txHash = await expressNode.ExecuteAsync(wallet, accountHash, WitnessScope.CalledByEntry, builder.ToArray()).ConfigureAwait(false);
            await writer.WriteTxHashAsync(txHash, $"Register Candidate", json).ConfigureAwait(false);
        }

        public async Task UnregisterCandidateAsync(string account, string password)
        {
            if (!chainManager.TryGetSigningAccount(account, password, out var wallet, out var accountHash))
            {
                throw new Exception($"{account} account not found.");
            }
            var publicKey = wallet.GetAccount(accountHash).GetKey()?.PublicKey;
            using var builder = new ScriptBuilder();
            builder.EmitDynamicCall(NativeContract.NEO.Hash, "unregisterCandidate", publicKey);

            var txHash = await expressNode.ExecuteAsync(wallet, accountHash, WitnessScope.CalledByEntry, builder.ToArray()).ConfigureAwait(false);
            await writer.WriteTxHashAsync(txHash, $"Unregister Candidate", json).ConfigureAwait(false);
        }

        public async Task VoteAsync(string account, string? publicKey, string password)
        {
            if (!chainManager.TryGetSigningAccount(account, password, out var wallet, out var accountHash))
            {
                throw new Exception($"{account} account not found.");
            }

            using var builder = new ScriptBuilder();
            if (!string.IsNullOrEmpty(publicKey))
            {
                if (!ECPoint.TryParse(publicKey, ECCurve.Secp256r1, out var point))
                {
                    throw new Exception($"PublicKey is not valid.");
                }
                builder.EmitDynamicCall(NativeContract.NEO.Hash, "vote", accountHash, point);
            }
            else
            {
                builder.EmitDynamicCall(NativeContract.NEO.Hash, "vote", accountHash, null);
            }

            var txHash = await expressNode.ExecuteAsync(wallet, accountHash, WitnessScope.CalledByEntry, builder.ToArray()).ConfigureAwait(false);
            await writer.WriteTxHashAsync(txHash, $"Vote/Unvote", json).ConfigureAwait(false);
        }

        public async Task<List<CandidateInfo>> ListCandidatesAsync()
        {
            using var builder = new ScriptBuilder();
            builder.EmitDynamicCall(NativeContract.NEO.Hash, "getCandidates");

            var result = await expressNode.InvokeAsync(builder.ToArray()).ConfigureAwait(false);
            var list = new List<CandidateInfo>();
            try
            {
                if (result.State != VMState.FAULT
                        && result.Stack.Length >= 1
                        && result.Stack[0] is Neo.VM.Types.Array array)
                {
                    for (var i = 0; i < array.Count; i++)
                    {
                        var value = (Neo.VM.Types.Array)array[i];
                        var publicKey = ((Neo.VM.Types.ByteString?)value?[0])?.GetSpan().ToHexString()
                            ?? throw new InvalidOperationException();
                        var votes = ((Neo.VM.Types.Integer?)value?[1])?.GetInteger()
                            ?? throw new InvalidOperationException();
                        list.Add(new CandidateInfo(publicKey, votes));
                    }
                }
            }
            catch (Exception)
            {
                throw new Exception("invalid script results");
            }
            return list;
        }

        public async Task<OneOf<PolicyValues, None>> TryGetRemoteNetworkPolicyAsync(string rpcUri)
        {
            if (TryParseRpcUri(rpcUri, out var uri))
            {
                using var rpcClient = new RpcClient(uri);
                return await rpcClient.GetPolicyAsync().ConfigureAwait(false);
            }

            return default(None);
        }

        public async Task<OneOf<PolicyValues, None>> TryLoadPolicyFromFileSystemAsync(string filename)
        {
            filename = fileSystem.ResolveFileName(filename, JSON_EXTENSION, () => DEFAULT_POLICY_FILENAME);
            if (fileSystem.File.Exists(filename))
            {
                using var stream = fileSystem.File.OpenRead(filename);
                using var reader = new StreamReader(stream);
                var text = await reader.ReadToEndAsync().ConfigureAwait(false);
                try
                {
                    // Parse inside the try so malformed JSON is reported below rather than
                    // throwing an unhandled exception and crashing the command.
                    var json = (Neo.Json.JObject)Neo.Json.JObject.Parse(text)!;
                    return PolicyValues.FromJson(json!);
                }
                catch (Exception ex) when (ex is FormatException or InvalidCastException)
                {
                    // The file exists but its contents are not a valid policy (malformed JSON,
                    // wrong root type, or a missing/invalid value). Report why instead of
                    // swallowing the cause and surfacing a generic "could not load" message.
                    throw new Exception($"Policy file {filename} is invalid: {ex.Message}");
                }
            }

            return new None();
        }

        private async Task<bool> IsFaunHardforkEnabledForNextTxAsync()
        {
            var latest = await expressNode.GetLatestBlockAsync().ConfigureAwait(false);
            var nextBlockIndex = latest.Index + 1;
            return expressNode.ProtocolSettings.IsHardforkEnabled(Hardfork.HF_Faun, nextBlockIndex);
        }

        public async Task SetPolicyAsync(PolicyValues policyValues, string account, string password)
        {
            if (!chainManager.TryGetSigningAccount(account, password, out var wallet, out var accountHash))
            {
                throw new Exception($"{account} account not found.");
            }

            ValidatePolicyValues(policyValues);

            var faunExecFeeScale = await IsFaunHardforkEnabledForNextTxAsync().ConfigureAwait(false);

            using var builder = new ScriptBuilder();
            builder.EmitDynamicCall(NativeContract.NEO.Hash, "setGasPerBlock", policyValues.GasPerBlock.Value);
            builder.EmitDynamicCall(NativeContract.ContractManagement.Hash, "setMinimumDeploymentFee", policyValues.MinimumDeploymentFee.Value);
            builder.EmitDynamicCall(NativeContract.NEO.Hash, "setRegisterPrice", policyValues.CandidateRegistrationFee.Value);
            builder.EmitDynamicCall(NativeContract.Oracle.Hash, "setPrice", policyValues.OracleRequestFee.Value);
            builder.EmitDynamicCall(NativeContract.Policy.Hash, "setFeePerByte", policyValues.NetworkFeePerByte.Value);
            builder.EmitDynamicCall(NativeContract.Policy.Hash, "setStoragePrice", policyValues.StorageFeeFactor);
            builder.EmitDynamicCall(NativeContract.Policy.Hash, "setExecFeeFactor", policyValues.GetScaledExecFeeFactorArgument(faunExecFeeScale));

            var txHash = await expressNode.ExecuteAsync(wallet, accountHash, WitnessScope.CalledByEntry, builder.ToArray()).ConfigureAwait(false);
            await expressNode.EnsureTransactionSucceededAsync(txHash).ConfigureAwait(false);
            await writer.WriteTxHashAsync(txHash, $"Policies Set", json).ConfigureAwait(false);
        }

        // Bounds enforced by the native policy setters, mirrored here so that invalid
        // values fail fast instead of producing a transaction that faults on-chain.
        // Gas-denominated policies are validated in datoshi after decimal scaling.
        internal static void ValidatePolicyValues(PolicyValues policyValues)
        {
            if (policyValues.GasPerBlock.Value < 0 || policyValues.GasPerBlock.Value > 10 * NativeContract.GAS.Factor)
                throw new InvalidOperationException($"GasPerBlock policy requires a value between 0 and 10 GAS");
            if (policyValues.MinimumDeploymentFee.Value < 0)
                throw new InvalidOperationException($"MinimumDeploymentFee policy requires a non-negative value");
            if (policyValues.CandidateRegistrationFee.Value <= 0)
                throw new InvalidOperationException($"CandidateRegistrationFee policy requires a positive value");
            if (policyValues.OracleRequestFee.Value <= 0)
                throw new InvalidOperationException($"OracleRequestFee policy requires a positive value");
            if (policyValues.NetworkFeePerByte.Value < 0 || policyValues.NetworkFeePerByte.Value > MaxFeePerByte)
                throw new InvalidOperationException($"NetworkFeePerByte policy requires a value between 0 and {MaxFeePerByte}");
            ValidateStoragePrice(policyValues.StorageFeeFactor);
            ValidateExecFeeFactor(policyValues.ExecutionFeeFactor);
        }

        // Policy.SetFeePerByte accepts [0, 100000000]
        internal const long MaxFeePerByte = 100_000_000;

        internal static void ValidateStoragePrice(uint value)
        {
            if (value < 1 || value > PolicyContract.MaxStoragePrice)
                throw new InvalidOperationException($"StorageFeeFactor policy requires a value between 1 and {PolicyContract.MaxStoragePrice}");
        }

        internal static void ValidateExecFeeFactor(uint value)
        {
            if (value < 1 || value > PolicyContract.MaxExecFeeFactor)
                throw new InvalidOperationException($"ExecutionFeeFactor policy requires a value between 1 and {PolicyContract.MaxExecFeeFactor}");
        }

        public async Task SetPolicyAsync(PolicySettings policy, decimal value, string account, string password)
        {
            if (!chainManager.TryGetSigningAccount(account, password, out var wallet, out var accountHash))
            {
                throw new Exception($"{account} account not found.");
            }

            var (hash, operation) = policy switch
            {
                PolicySettings.GasPerBlock => (NativeContract.NEO.Hash, "setGasPerBlock"),
                PolicySettings.MinimumDeploymentFee => (NativeContract.ContractManagement.Hash, "setMinimumDeploymentFee"),
                PolicySettings.CandidateRegistrationFee => (NativeContract.NEO.Hash, "setRegisterPrice"),
                PolicySettings.OracleRequestFee => (NativeContract.Oracle.Hash, "setPrice"),
                PolicySettings.NetworkFeePerByte => (NativeContract.Policy.Hash, "setFeePerByte"),
                PolicySettings.StorageFeeFactor => (NativeContract.Policy.Hash, "setStoragePrice"),
                PolicySettings.ExecutionFeeFactor => (NativeContract.Policy.Hash, "setExecFeeFactor"),
                _ => throw new InvalidOperationException($"Unknown policy {policy}"),
            };


            // Calculate decimal count : https://stackoverflow.com/a/13493771/1179731
            int decimalCount = BitConverter.GetBytes(decimal.GetBits(value)[3])[2];
            var decimalValue = new BigDecimal(value, (byte)decimalCount);
            using var builder = new ScriptBuilder();
            if (GasPolicySetting(policy))
            {
                if (decimalValue.Decimals > NativeContract.GAS.Decimals)
                    throw new InvalidOperationException($"{policy} policy requires a value with no more than eight decimal places");
                decimalValue = decimalValue.ChangeDecimals(NativeContract.GAS.Decimals);
                ValidateGasPolicySetting(policy, decimalValue.Value);
                builder.EmitDynamicCall(hash, operation, decimalValue.Value);
            }
            else
            {
                if (decimalCount != 0)
                    throw new InvalidOperationException($"{policy} policy requires a whole number value");
                if (decimalValue.Value < 0 || decimalValue.Value > uint.MaxValue)
                    throw new InvalidOperationException($"{policy} policy requires a value between 0 and {uint.MaxValue}");
                var whole = (uint)decimalValue.Value;
                var faunExecFeeScale = policy == PolicySettings.ExecutionFeeFactor
                    && await IsFaunHardforkEnabledForNextTxAsync().ConfigureAwait(false);
                if (policy == PolicySettings.StorageFeeFactor)
                    ValidateStoragePrice(whole);
                if (policy == PolicySettings.ExecutionFeeFactor)
                    ValidateExecFeeFactor(whole);
                builder.EmitDynamicCall(hash, operation, PolicyExecutionFeeExtensions.GetScaledExecFeeFactorArgument(whole, faunExecFeeScale));
            }

            var txHash = await expressNode.ExecuteAsync(wallet, accountHash, WitnessScope.CalledByEntry, builder.ToArray()).ConfigureAwait(false);
            await expressNode.EnsureTransactionSucceededAsync(txHash).ConfigureAwait(false);
            await writer.WriteTxHashAsync(txHash, $"{policy} Policy Set", json).ConfigureAwait(false);

            static bool GasPolicySetting(PolicySettings policy)
            {
                switch (policy)
                {
                    case PolicySettings.GasPerBlock:
                    case PolicySettings.MinimumDeploymentFee:
                    case PolicySettings.CandidateRegistrationFee:
                    case PolicySettings.OracleRequestFee:
                    case PolicySettings.NetworkFeePerByte:
                        return true;
                    default:
                        return false;
                }
            }
        }

        internal static void ValidateGasPolicySetting(PolicySettings policy, BigInteger datoshi)
        {
            switch (policy)
            {
                case PolicySettings.GasPerBlock:
                    if (datoshi < 0 || datoshi > 10 * NativeContract.GAS.Factor)
                        throw new InvalidOperationException($"{policy} policy requires a value between 0 and 10 GAS");
                    break;
                case PolicySettings.MinimumDeploymentFee:
                    if (datoshi < 0)
                        throw new InvalidOperationException($"{policy} policy requires a non-negative value");
                    break;
                case PolicySettings.CandidateRegistrationFee:
                case PolicySettings.OracleRequestFee:
                    if (datoshi <= 0)
                        throw new InvalidOperationException($"{policy} policy requires a positive value");
                    break;
                case PolicySettings.NetworkFeePerByte:
                    if (datoshi < 0 || datoshi > MaxFeePerByte)
                        throw new InvalidOperationException($"{policy} policy requires a value between 0 and {MaxFeePerByte}");
                    break;
            }
        }

        public async Task BlockAsync(string scriptHash, string account, string password)
        {
            if (!chainManager.TryGetSigningAccount(account, password, out var wallet, out var accountHash))
            {
                throw new Exception($"{account} account not found.");
            }

            var _scriptHash = await expressNode.ParseScriptHashToBlockAsync(chainManager.Chain, scriptHash).ConfigureAwait(false);
            if (_scriptHash.IsT1)
            {
                throw new Exception($"{scriptHash} script hash not found or not supported");
            }

            var txHash = await expressNode.BlockAccountAsync(wallet, accountHash, _scriptHash.AsT0).ConfigureAwait(false);
            await writer.WriteTxHashAsync(txHash, $"{scriptHash} blocked", json).ConfigureAwait(false);
        }

        public async Task UnblockAsync(string scriptHash, string account, string password)
        {
            if (!chainManager.TryGetSigningAccount(account, password, out var wallet, out var accountHash))
            {
                throw new Exception($"{account} account not found.");
            }

            var _scriptHash = await expressNode.ParseScriptHashToBlockAsync(chainManager.Chain, scriptHash).ConfigureAwait(false);
            if (_scriptHash.IsT1)
            {
                throw new Exception($"{scriptHash} script hash not found or not supported");
            }

            var txHash = await expressNode.UnblockAccountAsync(wallet, accountHash, _scriptHash.AsT0).ConfigureAwait(false);
            await writer.WriteTxHashAsync(txHash, $"{scriptHash} unblocked", json).ConfigureAwait(false);
        }
    }
}
