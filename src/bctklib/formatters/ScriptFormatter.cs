// Copyright (C) 2015-2026 The Neo Project.
//
// ScriptFormatter.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo.BlockchainToolkit;
using Neo.VM;

namespace MessagePack.Formatters.Neo.BlockchainToolkit
{
    public sealed partial class ScriptFormatter<TWriteBuffer, TReadBuffer> : IMessagePackFormatter<TWriteBuffer, TReadBuffer, Script?>
    {
        public void Initialize(MessagePackFormatterResolver resolver) { }

        public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref Script? value)
        {
            value = new Script(buffer.ReadBinary());
        }

        public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, Script? value)
        {
            ArgumentNullException.ThrowIfNull(value);
            buffer.WriteBinary(value.AsSpan());
        }
    }
}
