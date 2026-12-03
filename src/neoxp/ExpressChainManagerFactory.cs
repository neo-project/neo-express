// Copyright (C) 2015-2026 The Neo Project.
//
// ExpressChainManagerFactory.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo;
using Neo.BlockchainToolkit;
using Neo.BlockchainToolkit.Models;
using Neo.Extensions;
using Neo.SmartContract;
using Neo.Wallets;
using NeoExpress.Models;
using System.IO.Abstractions;
using static Neo.BlockchainToolkit.Constants;

namespace NeoExpress
{
    internal class ExpressChainManagerFactory
    {
        readonly IFileSystem fileSystem;

        public ExpressChainManagerFactory(IFileSystem fileSystem)
        {
            this.fileSystem = fileSystem;
        }

        string ResolveChainFileName(string path) => fileSystem.ResolveFileName(path, EXPRESS_EXTENSION, () =>
        {

            var homeDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
            var folder = fileSystem.Path.Combine(homeDir, ".neo-express");

            if (!fileSystem.Path.Exists(folder))
                fileSystem.Directory.CreateDirectory(folder);

            var fileName = fileSystem.Path.Combine(folder, DEFAULT_EXPRESS_FILENAME);

            return fileName;
        });

        internal static ExpressChain CreateChain(int nodeCount, byte? addressVersion, byte[]? privateKey = null)
        {
            if (nodeCount != 1 && nodeCount != 4 && nodeCount != 7)
            {
                throw new ArgumentException("invalid blockchain node count", nameof(nodeCount));
            }

            var settings = ProtocolSettings.Default with
            {
                Network = ExpressChain.GenerateNetworkValue(),
                AddressVersion = addressVersion ?? ProtocolSettings.Default.AddressVersion
            };

            var wallets = new List<(DevWallet wallet, WalletAccount account)>(nodeCount);
            for (var i = 1; i <= nodeCount; i++)
            {
                var wallet = new DevWallet(settings, $"node{i}");
                var account = privateKey == null ? wallet.CreateAccount() : wallet.CreateAccount(privateKey!);
                account.IsDefault = true;
                wallets.Add((wallet, account));
            }

            var keys = wallets.Select(t => t.account.GetKey().PublicKey).ToArray();
            var contract = Contract.CreateMultiSigContract((keys.Length * 2 / 3) + 1, keys);

            foreach (var (wallet, account) in wallets)
            {
                var multiSigContractAccount = wallet.CreateAccount(contract, account.GetKey());
                multiSigContractAccount.Label = "Consensus MultiSigContract";
            }

            var nodes = wallets.Select((w, i) => new ExpressConsensusNode
            {
                TcpPort = GetPortNumber(i, 3),
                RpcPort = GetPortNumber(i, 2),
                Wallet = w.wallet.ToExpressWallet()
            });

            return new ExpressChain()
            {
                Network = settings.Network,
                AddressVersion = settings.AddressVersion,
                ConsensusNodes = nodes.ToList(),
            };

            // 49152 is the first port in the "Dynamic and/or Private" range as specified by IANA
            // http://www.iana.org/assignments/port-numbers
            static ushort GetPortNumber(int index, ushort portNumber) => (ushort)(50000 + ((index + 1) * 10) + portNumber);
        }

        public (ExpressChainManager manager, string path) CreateChain(int nodeCount, byte? addressVersion, string output, bool force, uint secondsPerBlock = 0, byte[]? privateKey = null)
        {
            output = ResolveChainFileName(output);
            if (fileSystem.File.Exists(output))
            {
                if (force)
                {
                    fileSystem.File.Delete(output);
                }
                else
                {
                    throw new Exception("You must specify --force to overwrite an existing file");
                }
            }

            if (fileSystem.File.Exists(output))
            {
                throw new ArgumentException($"{output} already exists", nameof(output));
            }

            var chain = CreateChain(nodeCount, addressVersion, privateKey);
            return (new ExpressChainManager(fileSystem, chain, secondsPerBlock), output);
        }

        public (ExpressChainManager manager, string path) LoadChain(string path, uint? secondsPerBlock = null)
        {
            path = ResolveChainFileName(path);
            if (!fileSystem.File.Exists(path))
            {
                throw new Exception($"{path} file doesn't exist");
            }

            var chain = fileSystem.LoadChain(path);

            // Newtonsoft.Json deserializes "consensus-nodes": null from a malformed
            // chain file into a null list (and "wallet": null into a null Wallet),
            // so guard before dereferencing to keep the file-validation errors below
            // instead of a raw NullReferenceException.
            if (chain.ConsensusNodes is null || chain.ConsensusNodes.Count == 0 || chain.ConsensusNodes[0] is null)
            {
                throw new Exception($"{path} is not a valid neo-express file: it has no consensus nodes");
            }

            if (chain.Wallets is null)
            {
                throw new Exception($"{path} is not a valid neo-express file: its wallets section is missing");
            }

            // validate neo-express file by ensuring stored node zero default account SignatureRedeemScript matches a generated script
            var account = chain.ConsensusNodes[0]?.Wallet?.DefaultAccount ?? throw new InvalidOperationException("consensus node 0 missing default account");
            var keyPair = new KeyPair(account.PrivateKey.HexToBytes());
            var contractScript = account.Contract?.Script.HexToBytes() ?? Array.Empty<byte>();

            if (!Contract.CreateSignatureRedeemScript(keyPair.PublicKey).AsSpan().SequenceEqual(contractScript))
            {
                throw new Exception("Invalid Signature Redeem Script. Was this neo-express file created before RC1?");
            }

            foreach (var node in chain.ConsensusNodes)
            {
                var nodeAccount = node?.Wallet?.DefaultAccount
                    ?? throw new FormatException("Consensus node missing default account");
                var script = nodeAccount.Contract?.Script.HexToBytes()
                    ?? throw new FormatException("Consensus node missing account contract");
                var expectedHash = script.ToScriptHash();
                if (nodeAccount.ScriptHash != expectedHash.ToAddress(chain.AddressVersion))
                    throw new FormatException("Consensus node has an invalid script hash");
            }

            return (new ExpressChainManager(fileSystem, chain, secondsPerBlock), path);
        }
    }
}
