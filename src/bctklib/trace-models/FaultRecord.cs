// Copyright (C) 2015-2026 The Neo Project.
//
// FaultRecord.cs file belongs to neo-express project and is free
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
    public class FaultRecord : ITraceDebugRecord
    {
        public const int RecordKey = 4;

        [Key(0)]
        public readonly string Exception;

        public FaultRecord(string exception)
        {
            Exception = exception;
        }

        public static void Write(IBufferWriter<byte> writer, MessagePackSerializerOptions options, string exception)
        {
            var mpWriter = new MessagePackWriter();
            try
            {
                Write(ref mpWriter, options, exception);
                mpWriter.WriteTo(writer);
            }
            finally { mpWriter.Dispose(); }
        }

        public static void Write(ref MessagePackWriter writer, MessagePackSerializerOptions options, string exception)
        {
            writer.WriteArrayHeader(2);
            writer.WriteInt32(RecordKey);
            writer.WriteArrayHeader(1);
            writer.Serialize<string>(exception, options);
        }
    }
}
