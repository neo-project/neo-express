// Copyright (C) 2015-2026 The Neo Project.
//
// TraceRecord.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using MessagePack;
using Neo.VM;
using System.Buffers;
using ExecutionContext = Neo.VM.ExecutionContext;

namespace Neo.BlockchainToolkit.TraceDebug
{
    // The custom formatter also reads legacy records without a gas-consumed field.
    [MessagePackObject(SuppressSourceGeneration = true)]
    public partial class TraceRecord : ITraceDebugRecord
    {
        public const int RecordKey = 0;

        [Key(0)]
        public readonly VMState State;
        [Key(1)]
        public readonly long GasConsumed;
        [Key(2)]
        public readonly IReadOnlyList<StackFrame> StackFrames;

        public TraceRecord(VMState state, long gasConsumed, IReadOnlyList<StackFrame> stackFrames)
        {
            State = state;
            GasConsumed = gasConsumed;
            StackFrames = stackFrames;
        }

        public static void Write(IBufferWriter<byte> writer,
                                 MessagePackSerializerOptions options,
                                 VMState vmState,
                                 long gasConsumed,
                                 IReadOnlyCollection<ExecutionContext> contexts,
                                 Func<ExecutionContext, UInt160> getScriptIdentifier)
        {
            var mpWriter = new MessagePackWriter();
            try
            {
                Write(ref mpWriter, options, vmState, gasConsumed, contexts, getScriptIdentifier);
                mpWriter.WriteTo(writer);
            }
            finally { mpWriter.Dispose(); }
        }

        public static void Write(ref MessagePackWriter writer,
                                 MessagePackSerializerOptions options,
                                 VMState vmState,
                                 long gasConsumed,
                                 IReadOnlyCollection<ExecutionContext> contexts,
                                 Func<ExecutionContext, UInt160> getScriptIdentifier)
        {
            writer.WriteArrayHeader(2);
            writer.WriteInt32(RecordKey);
            writer.WriteArrayHeader(3);
            writer.Serialize<VMState>(vmState, options);
            writer.WriteInt64(gasConsumed);
            writer.WriteArrayHeader(contexts.Count);
            foreach (var context in contexts)
            {
                StackFrame.Write(ref writer, options, context, getScriptIdentifier(context));
            }
        }
    }
}
