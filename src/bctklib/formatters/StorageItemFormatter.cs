// Copyright (C) 2015-2026 The Neo Project.
//
// StorageItemFormatter.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo.SmartContract;

namespace MessagePack.Formatters.Neo.BlockchainToolkit
{
    public sealed partial class StorageItemFormatter<TWriteBuffer, TReadBuffer> : IMessagePackFormatter<TWriteBuffer, TReadBuffer, StorageItem?>
    {
        public void Initialize(MessagePackFormatterResolver resolver) { }

        public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref StorageItem? value)
        {
            if (buffer.TryPeek(out byte code) && ((code & 0xf0) == 0x90 || code is 0xdc or 0xdd))
            {
                var count = buffer.ReadArrayHeader(ref state);
                if (count != 1)
                    throw new MessagePackSerializationException($"Invalid StorageItem Array Header {count}");
            }

            value = new StorageItem(buffer.ReadBinary());
        }

        public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, StorageItem? value)
        {
            ArgumentNullException.ThrowIfNull(value);
            buffer.WriteBinary(value.Value.Span);
        }
    }
}
