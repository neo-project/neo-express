// Copyright (C) 2015-2026 The Neo Project.
//
// NeoxpAdvancedIntegrationTests.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using FluentAssertions;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace test.workflowvalidation;

/// <summary>
/// Advanced integration tests for neoxp tool functionality including online tests
/// These tests validate the more complex neoxp commands from test.yml
/// </summary>
[Collection("PackExclusive")]
[Trait("Category", "Integration")]
public class NeoxpAdvancedIntegrationTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _tempDirectory;
    private string ChainPath => Path.Combine(_tempDirectory, "test.neo-express");
    private readonly string _solutionPath;
    private readonly string _neoxpProjectPath;
    private readonly string _configuration = "Release";
    private readonly string _outDirectory;
    private readonly string _toolDirectory;
    private bool _toolInstalled = false;
    private bool _projectCreated = false;
    private readonly RunCommand _runCommand;

    public NeoxpAdvancedIntegrationTests(ITestOutputHelper output)
    {
        _output = output;
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"neo-express-advanced-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDirectory);

        // Get the solution path relative to the test project
        var currentDir = Directory.GetCurrentDirectory();
        var solutionDir = FindSolutionDirectory(currentDir);
        _solutionPath = Path.Combine(solutionDir, "neo-express.sln");
        _neoxpProjectPath = Path.Combine(solutionDir, "src", "neoxp", "neoxp.csproj");
        _outDirectory = Path.Combine(_tempDirectory, "out");
        _toolDirectory = Path.Combine(_tempDirectory, "tools");
        Directory.CreateDirectory(_outDirectory);
        Directory.CreateDirectory(_toolDirectory);
        _runCommand = new RunCommand(_output, _solutionPath, _tempDirectory, ChainPath);

        _output.WriteLine($"Test temp directory: {_tempDirectory}");
        _output.WriteLine($"Solution path: {_solutionPath}");
        _output.WriteLine($"Tool directory: {_toolDirectory}");
        _output.WriteLine($"Neoxp project path: {_neoxpProjectPath}");
    }

    private static string FindSolutionDirectory(string startPath)
    {
        // First try the standard approach - walk up the directory tree
        var current = new DirectoryInfo(startPath);
        while (current != null)
        {
            if (current.GetFiles("neo-express.sln").Length != 0)
                return current.FullName;
            current = current.Parent;
        }

        // If running from a temp directory (like when dotnet test runs), try to find the solution
        // by looking for common development paths
        var alternatives = new[]
        {
            // Try relative paths from start path
            Path.Combine(startPath, "..", "..", ".."),
            Path.Combine(startPath, "..", "..", "..", ".."),
            Path.Combine(startPath, "..", "..", "..", "..", ".."),

            // Try from current directory
            Environment.CurrentDirectory,
            Path.Combine(Environment.CurrentDirectory, "..", ".."),
            Path.Combine(Environment.CurrentDirectory, "..", "..", ".."),

            // Try common development paths
            @"C:\Users\liaoj\git\neo-express",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "git", "neo-express"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "source", "neo-express"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "repos", "neo-express"),

            // Try to find any neo-express.sln on the system by searching common locations
            @"C:\git\neo-express",
            @"C:\source\neo-express",
            @"C:\repos\neo-express"
        };

        foreach (var alt in alternatives)
        {
            try
            {
                var fullPath = Path.GetFullPath(alt);
                if (File.Exists(Path.Combine(fullPath, "neo-express.sln")))
                    return fullPath;
            }
            catch
            {
                // Ignore path errors
            }
        }

        // Last resort: search for neo-express.sln in common drive locations
        var drives = new[] { "C:", "D:", "E:" };
        var commonPaths = new[] { "git", "source", "repos", "dev", "projects" };

        foreach (var drive in drives)
        {
            foreach (var commonPath in commonPaths)
            {
                try
                {
                    var searchPath = Path.Combine(drive, commonPath, "neo-express");
                    if (Directory.Exists(searchPath) && File.Exists(Path.Combine(searchPath, "neo-express.sln")))
                        return searchPath;
                }
                catch
                {
                    // Ignore path errors
                }
            }
        }

        throw new InvalidOperationException($"Could not find neo-express.sln starting from {startPath}. Current directory: {Environment.CurrentDirectory}");
    }

    private static string GetNeoxpPath(string toolDirectory)
    {
        var toolName = OperatingSystem.IsWindows() ? "neoxp.exe" : "neoxp";
        return Path.Combine(toolDirectory, toolName);
    }

    /// <summary>
    /// Test 1: Policy commands (equivalent to policy get and sync in test.yml)
    /// </summary>
    [Fact]
    public async Task Test01_PolicyCommands()
    {
        await EnsureSetup();

        _output.WriteLine("=== Testing neoxp policy commands ===");

        var originalDir = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(_tempDirectory);

            // Equivalent to: neoxp policy get --rpc-uri mainnet --json > mainnet-policy.json
            // Use a timeout to avoid hanging indefinitely if the RPC endpoint is slow/unreachable.
            (int policyGetExitCode, string policyGetOutput, string _) = (-1, string.Empty, string.Empty);
            try
            {
                (policyGetExitCode, policyGetOutput, _) = await _runCommand.RunNeoxpCommandWithTimeout(
                    TimeSpan.FromSeconds(30),
                    "policy",
                    "get",
                    "--rpc-uri",
                    "mainnet",
                    "--json");
            }
            catch (TimeoutException)
            {
                _output.WriteLine("⚠️ Policy get timed out (likely due to network), skipping policy sync test");
                return;
            }

            // Note: This might fail if mainnet is not accessible, so we'll be more lenient
            if (policyGetExitCode == 0)
            {
                // Save output to file as the original command does
                var policyFile = Path.Combine(_tempDirectory, "mainnet-policy.json");
                await File.WriteAllTextAsync(policyFile, policyGetOutput, TestContext.Current.CancellationToken);

                // Verify it's valid JSON
                var policyContent = await File.ReadAllTextAsync(policyFile, TestContext.Current.CancellationToken);
                var policy = JsonDocument.Parse(policyContent);
                policy.Should().NotBeNull("policy should be valid JSON");

                // Equivalent to: neoxp policy sync mainnet-policy --account genesis
                await _runCommand.RunNeoxpCommandWithTimeout(
                    TimeSpan.FromSeconds(30),
                    "policy",
                    "sync",
                    "mainnet-policy",
                    "--account",
                    "genesis");
                // This might fail if genesis account doesn't exist yet, which is expected

                _output.WriteLine("✅ neoxp policy commands completed");
            }
            else
            {
                _output.WriteLine("⚠️ Policy get failed (likely due to network), skipping policy sync test");
                // This is acceptable as network connectivity may not be available in test environment
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(originalDir);
        }
    }

    /// <summary>
    /// Test 2: Transfer commands offline (equivalent to offline transfer in test.yml)
    /// </summary>
    [Fact]
    public async Task Test02_TransferCommandsOffline()
    {
        await EnsureSetup();
        await EnsureWalletsCreated();

        _output.WriteLine("=== Testing neoxp transfer commands (offline) ===");

        var originalDir = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(_tempDirectory);

            // Equivalent to: neoxp transfer 10000 gas genesis node1
            var (transferExitCode1, _, _) = await _runCommand.RunNeoxpCommand("transfer", "10000", "gas", "genesis", "node1");
            transferExitCode1.Should().Be(0, "offline genesis transfer should succeed");

            // Equivalent to: neoxp transfer 10000 gas genesis bob
            var (transferExitCode2, _, _) = await _runCommand.RunNeoxpCommand("transfer", "10000", "gas", "genesis", "bob");
            transferExitCode2.Should().Be(0, "offline genesis transfer should succeed");

            _output.WriteLine("✅ neoxp transfer commands (offline) passed");
        }
        finally
        {
            Directory.SetCurrentDirectory(originalDir);
        }
    }

    /// <summary>
    /// Test 3: Run command with timeout (equivalent to run command in test.yml)
    /// </summary>
    [Fact]
    public async Task Test03_RunCommandWithTimeout()
    {
        await EnsureSetup();
        await EnsureWalletsCreated();

        _output.WriteLine("=== Testing neoxp run command with timeout ===");

        var originalDir = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(_tempDirectory);

            // Equivalent to: neoxp run --seconds-per-block 3 --discard &
            // We'll run this with a timeout to simulate the GitHub Actions timeout-minutes: 1
            var runTask = _runCommand.RunNeoxpCommandWithTimeout(TimeSpan.FromMinutes(1), "run", "--seconds-per-block", "3", "--discard");

            // Probe RPC directly: show state can open offline storage while run is
            // initializing it, and the node mutex does not prove RPC is listening.
            using var config = JsonDocument.Parse(await File.ReadAllTextAsync(ChainPath, TestContext.Current.CancellationToken));
            var rpcPort = config.RootElement.GetProperty("consensus-nodes")[0].GetProperty("rpc-port").GetInt32();
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
            var timer = Stopwatch.StartNew();
            var ready = false;
            while (timer.Elapsed < TimeSpan.FromSeconds(30) && !ready)
            {
                if (runTask.IsCompleted)
                {
                    var (exitCode, output, error) = await runTask;
                    Assert.Fail($"Node exited before RPC was ready ({exitCode}): {output} {error}");
                }
                try
                {
                    using var request = new StringContent(
                        """{"jsonrpc":"2.0","id":1,"method":"getversion","params":[]}""",
                        Encoding.UTF8, "application/json");
                    using var response = await http.PostAsync($"http://127.0.0.1:{rpcPort}", request, TestContext.Current.CancellationToken);
                    if (response.IsSuccessStatusCode)
                    {
                        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
                        ready = json.RootElement.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Object;
                    }
                }
                catch (HttpRequestException) { }
                catch (TaskCanceledException) when (!TestContext.Current.CancellationToken.IsCancellationRequested) { }
                if (!ready)
                    await Task.Delay(200, TestContext.Current.CancellationToken);
            }
            ready.Should().BeTrue("RPC should respond within 30 seconds of neoxp run");

            // The script pushes 1; the signer exercises transaction construction in the RPC handler.
            // RPC may answer getversion before the node is ready to execute scripts.
            string invocationBody = string.Empty;
            timer.Restart();
            while (timer.Elapsed < TimeSpan.FromSeconds(15))
            {
                using var invocation = new StringContent(
                    """
                    {"jsonrpc":"2.0","id":2,"method":"invokescript","params":["EQ==",[{"account":"0x0101010101010101010101010101010101010101","scopes":"CalledByEntry"}]]}
                    """,
                    Encoding.UTF8, "application/json");
                using var invocationResponse = await http.PostAsync(
                    $"http://127.0.0.1:{rpcPort}", invocation, TestContext.Current.CancellationToken);
                invocationBody = await invocationResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                using var attempt = JsonDocument.Parse(invocationBody);
                if (attempt.RootElement.TryGetProperty("result", out _) || runTask.IsCompleted)
                    break;
                await Task.Delay(200, TestContext.Current.CancellationToken);
            }
            using var invocationJson = JsonDocument.Parse(invocationBody);
            Assert.True(invocationJson.RootElement.TryGetProperty("result", out var invocationResult), invocationBody);
            Assert.Equal("HALT", invocationResult.GetProperty("state").GetString());
            var stackItem = Assert.Single(invocationResult.GetProperty("stack").EnumerateArray());
            Assert.Equal("Integer", stackItem.GetProperty("type").GetString());
            Assert.Equal("1", stackItem.GetProperty("value").GetString());

            var (transferExitCode1, _, transferError1) = await _runCommand.RunNeoxpCommand("transfer", "10000", "gas", "genesis", "node1");
            transferExitCode1.Should().Be(0, transferError1);
            var (transferExitCode2, _, transferError2) = await _runCommand.RunNeoxpCommand("transfer", "10000", "gas", "genesis", "bob");
            transferExitCode2.Should().Be(0, transferError2);

            // Equivalent to: neoxp stop --all
            var (stopExitCode, _, stopError) = await _runCommand.RunNeoxpCommand("stop", "--all");
            stopExitCode.Should().Be(0, stopError);

            // Wait for the run task to complete
            var (runExitCode, _, runError) = await runTask;
            runExitCode.Should().Be(0, runError);
            runError.Should().NotContain("Collection was modified");

            _output.WriteLine("✅ neoxp run command with timeout test completed");
        }
        finally
        {
            Directory.SetCurrentDirectory(originalDir);

            // Ensure we stop any running instances
            try
            {
                await _runCommand.RunNeoxpCommand("stop", "--all");
            }
            catch
            {
                // Ignore errors during cleanup
            }
        }
    }

    private async Task EnsureSetup()
    {
        _output.WriteLine("EnsureSetup: starting");
        if (!_toolInstalled)
        {
            _output.WriteLine("EnsureSetup: build/install tool");
            await BuildAndInstallTool();
        }

        if (!_projectCreated)
        {
            _output.WriteLine("EnsureSetup: create project");
            await CreateProject();
        }
        _output.WriteLine("EnsureSetup: complete");
    }

    private async Task BuildAndInstallTool()
    {
        // Pack neoxp tool (build happens during test project build)
        _output.WriteLine("BuildAndInstallTool: pack");
        var (packExitCode, _, packError) = await _runCommand.RunDotNetCommand("pack", _neoxpProjectPath, "--configuration", _configuration, "--output", _outDirectory, "--no-build");
        packExitCode.Should().Be(0, packError);
        var package = Directory.GetFiles(_outDirectory, "Neo.Express.*.nupkg").Single();
        var toolVersion = Path.GetFileNameWithoutExtension(package)["Neo.Express.".Length..];

        // Uninstall existing tool first (ignore errors if not installed)
        // Try to install the tool, if it fails try to update instead
        _output.WriteLine("BuildAndInstallTool: install");
        var (toolInstallExitCode, _, toolInstallError) = await _runCommand.RunDotNetCommand("tool", "install", "--add-source", _outDirectory, "--verbosity", "normal", "--tool-path", _toolDirectory, "--version", toolVersion, "neo.express");
        if (toolInstallExitCode != 0)
        {
            // If install failed, try update instead
            _output.WriteLine("BuildAndInstallTool: update");
            var (toolUpdateExitCode, _, toolUpdateError) = await _runCommand.RunDotNetCommand("tool", "update", "--add-source", _outDirectory, "--verbosity", "normal", "--tool-path", _toolDirectory, "--version", toolVersion, "neo.express");
            if (toolUpdateExitCode != 0)
            {
                throw new InvalidOperationException($"Failed to install or update neo.express tool. Install error: {toolInstallError}. Update error: {toolUpdateError}");
            }
        }

        _toolInstalled = true;
        _runCommand.SetNeoxpPath(GetNeoxpPath(_toolDirectory));
        _output.WriteLine("BuildAndInstallTool: complete");
    }

    private async Task CreateProject()
    {
        var originalDir = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(_tempDirectory);
            _output.WriteLine("CreateProject: neoxp create --force");
            var (exitCode, _, error) = await _runCommand.RunNeoxpCommand("create", "--force");
            exitCode.Should().Be(0, error);
            // Let the OS select available, distinct ports while both reservations are held.
            using var rpc = new TcpListener(IPAddress.Loopback, 0);
            using var tcp = new TcpListener(IPAddress.Loopback, 0);
            rpc.Start();
            tcp.Start();
            var config = JsonNode.Parse(await File.ReadAllTextAsync(ChainPath, TestContext.Current.CancellationToken))!;
            var node = config["consensus-nodes"]![0]!;
            node["rpc-port"] = ((IPEndPoint)rpc.LocalEndpoint).Port;
            node["tcp-port"] = ((IPEndPoint)tcp.LocalEndpoint).Port;
            await File.WriteAllTextAsync(ChainPath, config.ToJsonString(), TestContext.Current.CancellationToken);
            _projectCreated = true;
        }
        finally
        {
            Directory.SetCurrentDirectory(originalDir);
        }
    }

    private async Task EnsureWalletsCreated()
    {
        var (exitCode, _, error) = await _runCommand.RunNeoxpCommand("wallet", "create", "bob", "--force");
        exitCode.Should().Be(0, error);
    }

    public void Dispose()
    {
        // Only stop and reset this fixture's chain, never the user's default chain.
        try
        {
            if (File.Exists(ChainPath))
            {
                _runCommand.RunNeoxpCommandWithTimeout(TimeSpan.FromSeconds(10), "stop", "--all").GetAwaiter().GetResult();
                _runCommand.RunNeoxpCommandWithTimeout(TimeSpan.FromSeconds(10), "reset", "--all", "--force").GetAwaiter().GetResult();
            }
        }
        catch (Exception ex)
        {
            _output.WriteLine($"Warning: Could not clean up fixture chain: {ex.Message}");
        }
        _runCommand.Dispose();

        // Clean up temp directory
        try
        {
            if (Directory.Exists(_tempDirectory))
                Directory.Delete(_tempDirectory, true);
        }
        catch (Exception ex)
        {
            _output.WriteLine($"Error cleaning up temp directory: {ex.Message}");
        }
    }
}
