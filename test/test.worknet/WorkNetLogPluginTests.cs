// Copyright (C) 2015-2026 The Neo Project.
//
// WorkNetLogPluginTests.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using McMaster.Extensions.CommandLineUtils;
using Neo.BlockchainToolkit.Persistence;
using NeoWorkNet.Commands;
using System.Collections.Generic;
using System.Diagnostics;
using Xunit;

namespace test.worknet;

public class WorkNetLogPluginTests
{
    [Fact]
    public void diagnostics_are_forwarded_only_while_the_plugin_is_active()
    {
        const string eventName = nameof(diagnostics_are_forwarded_only_while_the_plugin_is_active);
        using var listener = new DiagnosticListener(StateServiceStore.LoggerCategory);
        var received = new List<object?>();
        using (var plugin = new WorkNetLogPlugin(PhysicalConsole.Singleton, (name, value) =>
        {
            if (name == eventName)
                received.Add(value);
        }))
        {
            listener.Write(eventName, "during");
        }

        listener.Write(eventName, "after");
        using var laterListener = new DiagnosticListener(StateServiceStore.LoggerCategory);
        laterListener.Write(eventName, "later listener");
        Assert.Equal("during", Assert.Single(received));
    }
}
