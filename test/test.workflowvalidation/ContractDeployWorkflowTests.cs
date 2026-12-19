// Copyright (C) 2015-2026 The Neo Project.
//
// ContractDeployWorkflowTests.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using FluentAssertions;
using McMaster.Extensions.CommandLineUtils;
using Neo;
using Neo.BlockchainToolkit;
using Neo.BlockchainToolkit.Models;
using Neo.Extensions;
using Neo.IO;
using Neo.Network.P2P.Payloads;
using Neo.SmartContract;
using Neo.SmartContract.Manifest;
using Neo.SmartContract.Native;
using Neo.VM;
using Neo.Wallets;
using NeoExpress;
using NeoExpress.Commands;
using NeoExpress.Node;
using System.IO.Abstractions;
using System.Text;
using Xunit;

namespace test.workflowvalidation;

[Collection("OfflineNodeDispose")]
public class ContractDeployWorkflowTests
{
    [Fact]
    public void contract_deploy_and_update_default_to_zero_additional_gas()
    {
        new ContractCommand.Deploy(null!, null!).AdditionalGas.Should().Be(0m);
        new ContractCommand.Update(null!, null!).AdditionalGas.Should().Be(0m);
    }

    [Fact]
    public async Task default_deploy_and_update_cost_one_gas_less_than_explicit_one_gas()
    {
        var defaults = await RunBatchAsync(string.Empty);
        var extra = await RunBatchAsync(" --gas 1");

        (extra.deploy - defaults.deploy).Should().Be(100_000_000L);
        (extra.update - defaults.update).Should().Be(100_000_000L);

        static async Task<(long deploy, long update)> RunBatchAsync(string gasOption)
        {
            var nefPath = WriteContract();
            var (_, manager, batch, root, nodePath) = CreateBatchCommand(nefPath);
            try
            {
                var commands = new[]
                {
                    $"contract deploy {Path.GetFileName(nefPath)} genesis{gasOption}",
                    $"contract update \"DevHawk Registrar\" {Path.GetFileName(nefPath)} genesis{gasOption}"
                };
                await batch.ExecuteAsync(root, commands, TextWriter.Null, manager, chainFilename: string.Empty);

                using var node = manager.GetExpressNode();
                var deploy = await node.GetBlockAsync(1u);
                var update = await node.GetBlockAsync(2u);
                return (deploy.Transactions.Single().SystemFee, update.Transactions.Single().SystemFee);
            }
            finally
            {
                Cleanup(nodePath, Path.GetDirectoryName(nefPath)!);
            }
        }
    }

    [Fact]
    public async Task batch_deploy_forwards_additional_gas()
    {
        var nefPath = WriteContract();
        var (fileSystem, manager, batch, root, nodePath) = CreateBatchCommand(nefPath);
        try
        {
            var act = async () => await batch.ExecuteAsync(
                root,
                new[] { $"contract deploy {Path.GetFileName(nefPath)} genesis --gas 0.123456789" },
                TextWriter.Null,
                manager,
                chainFilename: string.Empty);

            await act.Should().ThrowAsync<Exception>()
                .WithMessage("*batch file line 1*decimal places*");
        }
        finally
        {
            Cleanup(nodePath, Path.GetDirectoryName(nefPath)!);
        }
    }

    [Fact]
    public async Task batch_update_forwards_additional_gas()
    {
        var nefPath = WriteContract();
        var (fileSystem, manager, batch, root, nodePath) = CreateBatchCommand(nefPath);
        try
        {
            using (var txExec = new TransactionExecutor(fileSystem, manager, false, false, TextWriter.Null))
            {
                await txExec.ContractDeployAsync(
                    nefPath,
                    "genesis",
                    password: string.Empty,
                    WitnessScope.CalledByEntry,
                    data: string.Empty,
                    force: false,
                    additionalGas: 1m);
            }

            var act = async () => await batch.ExecuteAsync(
                root,
                new[] { $"contract update \"DevHawk Registrar\" {Path.GetFileName(nefPath)} genesis --gas 0.123456789" },
                TextWriter.Null,
                manager,
                chainFilename: string.Empty);

            await act.Should().ThrowAsync<Exception>()
                .WithMessage("*batch file line 1*decimal places*");
        }
        finally
        {
            Cleanup(nodePath, Path.GetDirectoryName(nefPath)!);
        }
    }

    [Fact]
    public async Task padded_deploy_persists_contract_state()
    {
        using var workspace = Workspace.Create();
        var (nef, manifest) = LoadRegistrar();

        var padded = await ExpressNodeExtensions.DeployAsync(
            workspace.Node,
            nef,
            manifest,
            workspace.Wallet,
            workspace.AccountHash,
            WitnessScope.CalledByEntry,
            data: null,
            additionalGas: 1m);
        await workspace.Node.EnsureTransactionSucceededAsync(padded);

        var (_, log) = await workspace.Node.GetTransactionAsync(padded);
        log!.Executions.Should().Contain(e => e.VMState == VMState.HALT);

        var deployed = await workspace.Node.ListContractsAsync();
        deployed.Should().Contain(c => c.manifest.Name == manifest.Name);
    }

    [Fact]
    public async Task force_update_on_the_same_hash_persists()
    {
        var nefPath = WriteContract();
        var fileSystem = new FileSystem();
        var chain = ExpressChainManagerFactory.CreateChain(1, null);
        var manager = new ExpressChainManager(fileSystem, chain);
        var nodePath = fileSystem.GetNodePath(chain.ConsensusNodes[0]);
        using var writer = new StringWriter();
        try
        {
            using var txExec = new TransactionExecutor(fileSystem, manager, false, false, writer);

            await txExec.ContractDeployAsync(
                nefPath,
                "genesis",
                password: string.Empty,
                WitnessScope.CalledByEntry,
                data: string.Empty,
                force: false,
                additionalGas: 1m);

            await txExec.ContractDeployAsync(
                nefPath,
                "genesis",
                password: string.Empty,
                WitnessScope.CalledByEntry,
                data: string.Empty,
                force: true,
                additionalGas: 1m);

            var output = writer.ToString();
            output.Should().Contain("Deployment");
            output.Should().Contain("Update");
            output.Should().Contain("confirmed");
            output.Should().NotContain("submitted");

            var deployed = await txExec.ExpressNode.ListContractsAsync();
            deployed.Count(c => c.manifest.Name == "DevHawk Registrar").Should().Be(1);
        }
        finally
        {
            if (Directory.Exists(nodePath))
            {
                try
                { Directory.Delete(nodePath, true); }
                catch { }
            }
        }
    }

    [Fact]
    public async Task checkpoint_create_makes_missing_parent_directory()
    {
        using var workspace = Workspace.Create();
        var checkpointRoot = Path.Combine(
            Directory.GetCurrentDirectory(),
            $"neo-express-checkpoint-workflow-{Guid.NewGuid():N}");
        var checkpointPath = Path.Combine(
            checkpointRoot,
            "nested",
            "deployed.neoxp-checkpoint");

        try
        {
            var manager = new ExpressChainManager(new FileSystem(), workspace.Chain);
            var result = await manager.CreateCheckpointAsync(
                workspace.Node,
                checkpointPath,
                force: false);

            result.path.Should().Be(Path.GetFullPath(checkpointPath));
            File.Exists(result.path).Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(checkpointRoot))
            {
                Directory.Delete(checkpointRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Contract_run_returns_error_without_hash_for_faulting_native_call()
    {
        var fs = new FileSystem();
        var chain = ExpressChainManagerFactory.CreateChain(1, null);
        var dir = Directory.CreateTempSubdirectory("neo-express-invoke-");
        try
        {
            var path = Path.Combine(dir.FullName, "test.neo-express");
            fs.SaveChain(chain, path);
            using var output = new StringWriter();
            using var error = new StringWriter();
            var console = new CapturingConsole { Out = output };
            using var app = new CommandLineApplication { Error = error };
            app.Option<bool>("--stack-trace", "Show stack trace", CommandOptionType.NoValue);
            var run = new ContractCommand.Run(new ExpressChainManagerFactory(fs), new TransactionExecutorFactory(fs, console))
            {
                Input = path,
                Account = "genesis",
                Contract = NativeContract.GAS.Hash.ToString(),
                Method = "missingMethod"
            };

            var exitCode = await run.OnExecuteAsync(app, console);

            exitCode.Should().Be(1);
            error.ToString().Should().Contain("FAULT").And.Contain("not submitted");
            output.ToString().Should().BeEmpty();
        }
        finally
        {
            Cleanup(fs.GetNodePath(chain.ConsensusNodes[0]), dir.FullName);
        }
    }

    sealed class Workspace : IDisposable
    {
        public OfflineNode Node { get; }
        public ExpressChain Chain { get; }
        public Wallet Wallet { get; }
        public UInt160 AccountHash { get; }
        readonly string nodePath;

        Workspace(OfflineNode node, ExpressChain chain, Wallet wallet, UInt160 accountHash, string nodePath)
        {
            Node = node;
            Chain = chain;
            Wallet = wallet;
            AccountHash = accountHash;
            this.nodePath = nodePath;
        }

        public static Workspace Create()
        {
            var chain = ExpressChainManagerFactory.CreateChain(1, null);
            var settings = chain.GetProtocolSettings();
            var nodePath = Path.Combine(Path.GetTempPath(), $"neo-express-deploy-workflow-{Guid.NewGuid():N}");
            Directory.CreateDirectory(nodePath);
            var node = new OfflineNode(
                settings,
                new RocksDbExpressStorage(nodePath),
                chain.ConsensusNodes[0].Wallet,
                chain,
                enableTrace: false);
            var (wallet, accountHash) = chain.GetGenesisAccount(settings);
            return new Workspace(node, chain, wallet, accountHash, nodePath);
        }

        public void Dispose()
        {
            Node.Dispose();
            if (Directory.Exists(nodePath))
            {
                try
                { Directory.Delete(nodePath, true); }
                catch { }
            }
        }
    }

    static (NefFile nef, ContractManifest manifest) LoadRegistrar()
    {
        var root = FindRepositoryRoot(AppContext.BaseDirectory);
        var nefBytes = File.ReadAllBytes(Path.Combine(root, "test", "test.bctklib", "_testFiles", "registrar.nef"));
        var nef = nefBytes.AsSerializable<NefFile>();
        var manifest = ContractManifest.Parse(
            File.ReadAllText(Path.Combine(root, "test", "test.bctklib", "_testFiles", "registrar.manifest.json")));
        return (nef, manifest);
    }

    static string WriteContract()
    {
        var root = FindRepositoryRoot(AppContext.BaseDirectory);
        var dir = Path.Combine(Path.GetTempPath(), $"neo-express-contract-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var nefPath = Path.Combine(dir, "registrar.nef");
        File.Copy(Path.Combine(root, "test", "test.bctklib", "_testFiles", "registrar.nef"), nefPath);
        File.Copy(
            Path.Combine(root, "test", "test.bctklib", "_testFiles", "registrar.manifest.json"),
            Path.ChangeExtension(nefPath, ".manifest.json"));
        return nefPath;
    }

    static (FileSystem fileSystem, ExpressChainManager manager, BatchCommand batch, IDirectoryInfo root, string nodePath) CreateBatchCommand(string nefPath)
    {
        var fileSystem = new FileSystem();
        var chain = ExpressChainManagerFactory.CreateChain(1, null);
        var manager = new ExpressChainManager(fileSystem, chain);
        var console = new CapturingConsole();
        var batch = new BatchCommand(
            new ExpressChainManagerFactory(fileSystem),
            fileSystem,
            new TransactionExecutorFactory(fileSystem, console));
        var root = fileSystem.DirectoryInfo.New(Path.GetDirectoryName(nefPath)!);
        return (fileSystem, manager, batch, root, fileSystem.GetNodePath(chain.ConsensusNodes[0]));
    }

    static void Cleanup(params string[] paths)
    {
        foreach (var path in paths)
        {
            if (!Directory.Exists(path))
                continue;
            try
            { Directory.Delete(path, true); }
            catch { }
        }
    }

    sealed class CapturingConsole : IConsole
    {
        public TextWriter Out { get; init; } = TextWriter.Null;
        public TextWriter Error => TextWriter.Null;
        public TextReader In => TextReader.Null;
        public bool IsInputRedirected => true;
        public bool IsOutputRedirected => true;
        public bool IsErrorRedirected => true;
        public ConsoleColor ForegroundColor { get; set; }
        public ConsoleColor BackgroundColor { get; set; }

        public void ResetColor() { }

        public event ConsoleCancelEventHandler? CancelKeyPress { add { } remove { } }
    }

    static string FindRepositoryRoot(string startPath)
    {
        var directory = new DirectoryInfo(startPath);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "neo-express.sln")))
            {
                return directory.FullName;
            }
            directory = directory.Parent;
        }
        throw new InvalidOperationException($"Could not find neo-express.sln starting from {startPath}.");
    }
}
