// Copyright (C) 2015-2026 The Neo Project.
//
// ResultsRecord.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using MessagePack;
using Neo.VM;
using System.Buffers;
using StackItem = Neo.VM.Types.StackItem;

namespace Neo.BlockchainToolkit.TraceDebug
{
    [MessagePackObject]
    public class ResultsRecord : ITraceDebugRecord
    {
        public const int RecordKey = 3;

        [Key(0)]
        public readonly VMState State;
        [Key(1)]
        public readonly long GasConsumed;
        [Key(2)]
        public readonly IReadOnlyList<StackItem> ResultStack;

        // MessagePack v4 binds constructor parameters to serialized members by name.
        public ResultsRecord(VMState state, long gasConsumed, IReadOnlyList<StackItem> resultStack)
        {
            State = state;
            GasConsumed = gasConsumed;
            ResultStack = resultStack;
        }

        public static void Write(IBufferWriter<byte> writer, MessagePackSerializerOptions options, VMState vmState, long gasConsumed, IReadOnlyCollection<StackItem> resultStack)
        {
            var mpWriter = new MessagePackWriter();
            try
            {
                Write(ref mpWriter, options, vmState, gasConsumed, resultStack);
                mpWriter.WriteTo(writer);
            }
            finally { mpWriter.Dispose(); }
        }

        public static void Write(ref MessagePackWriter writer, MessagePackSerializerOptions options, VMState vmState, long gasConsumed, IReadOnlyCollection<StackItem> resultStack)
        {
            writer.WriteArrayHeader(2);
            writer.WriteInt32(RecordKey);
            writer.WriteArrayHeader(3);
            writer.Serialize<VMState>(vmState, options);
            writer.WriteInt64(gasConsumed);
            writer.Serialize<IReadOnlyCollection<StackItem>>(resultStack, options);
        }
    }
}
