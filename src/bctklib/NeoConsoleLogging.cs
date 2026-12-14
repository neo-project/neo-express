// Copyright (C) 2015-2026 The Neo Project.
//
// NeoConsoleLogging.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using System.Globalization;

namespace NeoCli;

public static class NeoConsoleLogging
{
    public static IDisposable Start(TextWriter output)
    {
        if (Logs.LoggerFactory is not null)
            throw new InvalidOperationException("Neo logging has already been configured.");

        var logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.Sink(new ConsoleSink(output))
            .CreateLogger();
        Logs.LoggerFactory = source => logger.ForContext(Constants.SourceContextPropertyName, source);
        return logger;
    }

    sealed class ConsoleSink(TextWriter output) : ILogEventSink, IDisposable
    {
        readonly object gate = new();
        TextWriter? writer = output;

        public void Emit(LogEvent logEvent)
        {
            var source = logEvent.Properties[Constants.SourceContextPropertyName] as ScalarValue;
            var level = logEvent.Level == LogEventLevel.Information ? "Info" : logEvent.Level.ToString();
            lock (gate)
            {
                writer?.WriteLine($"{logEvent.Timestamp:HH:mm:ss.ff} {source?.Value} {level} {logEvent.RenderMessage(CultureInfo.CurrentCulture)}");
                if (logEvent.Exception is not null)
                    writer?.WriteLine(logEvent.Exception);
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                // Neo keeps the category loggers it has already created, and they can still emit after this sink is disposed.
                writer = null;
            }
        }
    }
}
