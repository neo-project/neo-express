// Copyright (C) 2015-2026 The Neo Project.
//
// ScriptRecord.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using MessagePack;
using Neo.VM;
using System.Buffers;

namespace Neo.BlockchainToolkit.TraceDebug
{
    [MessagePackObject]
    public class ScriptRecord : ITraceDebugRecord
    {
        public const int RecordKey = 5;

        [Key(0)]
        public readonly UInt160 ScriptHash;

        [Key(1)]
        public readonly Script Script;

        public ScriptRecord(UInt160 scriptHash, Script script)
        {
            ScriptHash = scriptHash;
            Script = script;
        }

        public static void Write(IBufferWriter<byte> writer, MessagePackSerializerOptions options, Script script)
        {
            var mpWriter = new MessagePackWriter();
            try
            {
                Write(ref mpWriter, options, script);
                mpWriter.WriteTo(writer);
            }
            finally { mpWriter.Dispose(); }
        }

        public static void Write(ref MessagePackWriter writer, MessagePackSerializerOptions options, Script script)
        {
            var scriptHash = script.CalculateScriptHash();

            writer.WriteArrayHeader(2);
            writer.WriteInt32(RecordKey);
            writer.WriteArrayHeader(2);
            writer.Serialize<UInt160>(scriptHash, options);
            writer.Serialize<Script>(script, options);

        }
    }
}
