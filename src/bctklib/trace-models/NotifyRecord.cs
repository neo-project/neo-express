// Copyright (C) 2015-2026 The Neo Project.
//
// NotifyRecord.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using MessagePack;
using System.Buffers;
using StackItem = Neo.VM.Types.StackItem;

namespace Neo.BlockchainToolkit.TraceDebug
{
    [MessagePackObject]
    public class NotifyRecord : ITraceDebugRecord
    {
        public const int RecordKey = 1;

        [Key(0)]
        public readonly UInt160 ScriptHash;
        [Key(1)]
        public readonly string ScriptName;
        [Key(2)]
        public readonly string EventName;
        [Key(3)]
        public readonly IReadOnlyList<StackItem> State;

        public NotifyRecord(UInt160 scriptHash, string scriptName, string eventName, IReadOnlyList<StackItem> state)
        {
            ScriptHash = scriptHash;
            ScriptName = scriptName;
            EventName = eventName;
            State = state;
        }

        public static void Write(IBufferWriter<byte> writer, MessagePackSerializerOptions options, UInt160 scriptHash, string scriptName, string eventName, IReadOnlyCollection<StackItem> state)
        {
            var mpWriter = new MessagePackWriter();
            try
            {
                Write(ref mpWriter, options, scriptHash, scriptName, eventName, state);
                mpWriter.WriteTo(writer);
            }
            finally { mpWriter.Dispose(); }
        }

        public static void Write(ref MessagePackWriter writer, MessagePackSerializerOptions options, UInt160 scriptHash, string scriptName, string eventName, IReadOnlyCollection<StackItem> state)
        {
            writer.WriteArrayHeader(2);
            writer.WriteInt32(RecordKey);
            writer.WriteArrayHeader(4);
            writer.Serialize<UInt160>(scriptHash, options);
            writer.WriteString(scriptName);
            writer.WriteString(eventName);
            writer.WriteArrayHeader(state.Count);
            foreach (var item in state)
            {
                writer.Serialize<StackItem>(item, options);
            }

        }
    }
}
