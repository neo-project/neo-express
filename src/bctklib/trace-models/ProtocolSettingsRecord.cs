// Copyright (C) 2015-2026 The Neo Project.
//
// ProtocolSettingsRecord.cs file belongs to neo-express project and is free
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
    public class ProtocolSettingsRecord : ITraceDebugRecord
    {
        public const int RecordKey = 7;

        [Key(0)]
        public readonly uint Network;

        [Key(1)]
        public readonly byte AddressVersion;

        public ProtocolSettingsRecord(uint network, byte addressVersion)
        {
            Network = network;
            AddressVersion = addressVersion;
        }

        public static void Write(IBufferWriter<byte> writer, MessagePackSerializerOptions options, uint network, byte addressVersion)
        {
            var mpWriter = new MessagePackWriter();
            try
            {
                Write(ref mpWriter, options, network, addressVersion);
                mpWriter.WriteTo(writer);
            }
            finally { mpWriter.Dispose(); }
        }

        public static void Write(ref MessagePackWriter writer, MessagePackSerializerOptions options, uint network, byte addressVersion)
        {
            writer.WriteArrayHeader(2);
            writer.WriteInt32(RecordKey);
            writer.WriteArrayHeader(2);
            writer.WriteUInt32(network);
            writer.WriteInt32(addressVersion);
        }
    }
}
