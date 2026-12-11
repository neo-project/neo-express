// Copyright (C) 2015-2026 The Neo Project.
//
// UInt256Formatter.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo;
using Neo.IO;

namespace MessagePack.Formatters.Neo.BlockchainToolkit
{
    public sealed partial class UInt256Formatter<TWriteBuffer, TReadBuffer> : IMessagePackFormatter<TWriteBuffer, TReadBuffer, UInt256?>
    {
        public void Initialize(MessagePackFormatterResolver resolver) { }

        public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref UInt256? value)
        {
            value = new UInt256(buffer.ReadBinary());
        }

        public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, UInt256? value)
        {
            ArgumentNullException.ThrowIfNull(value);
            var bytes = new byte[UInt256.Length];
            value.Serialize(bytes);
            buffer.WriteBinary(bytes);
        }
    }
}
