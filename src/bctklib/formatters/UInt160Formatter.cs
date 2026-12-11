// Copyright (C) 2015-2026 The Neo Project.
//
// UInt160Formatter.cs file belongs to neo-express project and is free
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
    public sealed partial class UInt160Formatter<TWriteBuffer, TReadBuffer> : IMessagePackFormatter<TWriteBuffer, TReadBuffer, UInt160?>
    {
        public void Initialize(MessagePackFormatterResolver resolver) { }

        public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref UInt160? value)
        {
            if (!buffer.TryPeek(out byte code))
                throw new MessagePackSerializationException("Unexpected end of UInt160 value");
            // post RC3 serialization format of UInt160
            if (code is 0xc4 or 0xc5 or 0xc6)
            {
                value = new UInt160(buffer.ReadBinary());
                return;
            }

            // pre RC3 serialization format of UInt160
            if (code <= 0x7f || code >= 0xe0 || code is >= 0xcc and <= 0xd3)
            {
                var bytes = new byte[UInt160.Length];
                for (int i = 0; i < bytes.Length; i++)
                    bytes[i] = buffer.ReadByte();
                value = new UInt160(bytes);
                return;
            }

            throw new MessagePackSerializationException($"Unexpected UInt160 MessagePack code {code}");
        }

        public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, UInt160? value)
        {
            ArgumentNullException.ThrowIfNull(value);

            var bytes = new byte[UInt160.Length];
            value.Serialize(bytes);
            buffer.WriteBinary(bytes);
        }
    }
}
