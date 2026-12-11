// Copyright (C) 2015-2026 The Neo Project.
//
// TraceRecordFormatter.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo.BlockchainToolkit.TraceDebug;
using VMState = Neo.VM.VMState;

namespace MessagePack.Formatters.Neo.BlockchainToolkit.TraceDebug
{
    public sealed partial class TraceRecordFormatter<TWriteBuffer, TReadBuffer> : IMessagePackFormatter<TWriteBuffer, TReadBuffer, TraceRecord?>
    {
        private IMessagePackFormatter<TWriteBuffer, TReadBuffer, IReadOnlyList<TraceRecord.StackFrame>>? stackFramesFormatter;

        public void Initialize(MessagePackFormatterResolver resolver)
        {
            stackFramesFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, IReadOnlyList<TraceRecord.StackFrame>>();
        }

        public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref TraceRecord? value)
        {
            // Older trace records (N3 RC3 and before) did not have gas consumed value.
            // When parsing TraceRecords, if there are only two fields in the TraceRecord array, provide a dummy gasConsumed value.

            var fieldCount = buffer.ReadArrayHeader(ref state);
            if (fieldCount != 2 && fieldCount != 3)
                throw new MessagePackSerializationException($"Invalid TraceRecord Array Header {fieldCount}");

            var vmState = (VMState)buffer.ReadInt32();
            var gasConsumed = fieldCount == 3 ? buffer.ReadInt64() : 0;
            IReadOnlyList<TraceRecord.StackFrame>? stackFrames = null;
            state.Enter();
            try
            { stackFramesFormatter!.Deserialize(ref buffer, ref state, ref stackFrames); }
            finally { state.Exit(); }
            value = new TraceRecord(vmState, gasConsumed, stackFrames!);
        }

        public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, TraceRecord? value)
        {
            ArgumentNullException.ThrowIfNull(value);

            buffer.WriteArrayHeader(3);
            buffer.WriteInt32((int)value.State);
            buffer.WriteInt64(value.GasConsumed);
            state.Enter();
            try
            { stackFramesFormatter!.Serialize(ref buffer, ref state, value.StackFrames); }
            finally { state.Exit(); }
        }
    }
}
