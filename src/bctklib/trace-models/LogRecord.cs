// Copyright (C) 2015-2026 The Neo Project.
//
// LogRecord.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using MessagePack;
using System.Buffers;

namespace Neo.BlockchainToolkit.TraceDebug
{
    [MessagePackObject]
    public class LogRecord : ITraceDebugRecord
    {
        public const int RecordKey = 2;

        [Key(0)]
        public readonly UInt160 ScriptHash;
        [Key(1)]
        public readonly string ScriptName;
        [Key(2)]
        public readonly string Message;

        public LogRecord(UInt160 scriptHash, string scriptName, string message)
        {
            ScriptHash = scriptHash;
            ScriptName = scriptName;
            Message = message;
        }

        public static void Write(IBufferWriter<byte> writer, MessagePackSerializerOptions options, UInt160 scriptHash, string scriptName, string message)
        {
            var mpWriter = new MessagePackWriter();
            try
            {
                Write(ref mpWriter, options, scriptHash, scriptName, message);
                mpWriter.WriteTo(writer);
            }
            finally { mpWriter.Dispose(); }
        }

        public static void Write(ref MessagePackWriter writer, MessagePackSerializerOptions options, UInt160 scriptHash, string scriptName, string message)
        {
            writer.WriteArrayHeader(2);
            writer.WriteInt32(RecordKey);
            writer.WriteArrayHeader(3);
            writer.Serialize<Neo.UInt160>(scriptHash, options);
            writer.WriteString(scriptName);
            writer.WriteString(message);

        }
    }
}
