// Copyright (C) 2015-2026 The Neo Project.
//
// StackItemFormatter.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using System.Numerics;
using NeoArray = Neo.VM.Types.Array;
using NeoBoolean = Neo.VM.Types.Boolean;
using NeoBuffer = Neo.VM.Types.Buffer;
using NeoByteString = Neo.VM.Types.ByteString;
using NeoInteger = Neo.VM.Types.Integer;
using NeoInteropInterface = Neo.VM.Types.InteropInterface;
using NeoMap = Neo.VM.Types.Map;
using NeoNull = Neo.VM.Types.Null;
using NeoPointer = Neo.VM.Types.Pointer;
using NeoStruct = Neo.VM.Types.Struct;
using PrimitiveType = Neo.VM.Types.PrimitiveType;
using StackItem = Neo.VM.Types.StackItem;
using StackItemType = Neo.VM.Types.StackItemType;
using TraceInteropInterface = Neo.BlockchainToolkit.TraceDebug.TraceInteropInterface;

namespace MessagePack.Formatters.Neo.BlockchainToolkit
{
    // The interop interface type name is part of this formatter's wire format.
#pragma warning disable MsgPack104
    public sealed partial class StackItemFormatter<TWriteBuffer, TReadBuffer> : IMessagePackFormatter<TWriteBuffer, TReadBuffer, StackItem?>
    {
        private const int MaxDepth = 500;
        private IMessagePackFormatter<TWriteBuffer, TReadBuffer, BigInteger>? bigIntegerFormatter;

        public void Initialize(MessagePackFormatterResolver resolver)
        {
            bigIntegerFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, BigInteger>();
        }

        public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref StackItem? value)
        {
            value = DeserializeItem(ref buffer, ref state, 0);
        }

        private StackItem DeserializeItem(ref TReadBuffer buffer, ref DeserializeState state, int depth)
        {
            if (depth >= MaxDepth)
                throw new MessagePackSerializationException($"StackItem nesting exceeds the maximum supported depth of {MaxDepth}");
            var count = buffer.ReadArrayHeader(ref state);
            if (count != 2)
                throw new MessagePackSerializationException($"Invalid StackItem Array Header {count}");

            var type = (StackItemType)buffer.ReadInt32();
            switch (type)
            {
                case StackItemType.Any:
                    if (!buffer.TryReadNil())
                        throw new MessagePackSerializationException("Expected nil StackItem");
                    return StackItem.Null;
                case StackItemType.Boolean:
                    return buffer.ReadBoolean() ? StackItem.True : StackItem.False;
                case StackItemType.Buffer:
                    return new NeoBuffer(buffer.ReadBinary());
                case StackItemType.ByteString:
                    return new NeoByteString(buffer.ReadBinary());
                case StackItemType.Integer:
                    {
                        BigInteger integer = default;
                        state.Enter();
                        try
                        { bigIntegerFormatter!.Deserialize(ref buffer, ref state, ref integer); }
                        finally { state.Exit(); }
                        return new NeoInteger(integer);
                    }
                case StackItemType.InteropInterface:
                    return new TraceInteropInterface(buffer.ReadString() ?? "<unknown InteropInterface>");
                case StackItemType.Pointer:
                    if (!buffer.TryReadNil())
                        throw new MessagePackSerializationException("Expected nil Pointer");
                    return new NeoPointer(Array.Empty<byte>(), 0);
                case StackItemType.Map:
                    {
                        var map = new NeoMap();
                        var mapCount = buffer.ReadMapHeader(ref state);
                        for (int i = 0; i < mapCount; i++)
                        {
                            StackItem key, item;
                            state.Enter();
                            try
                            { key = DeserializeItem(ref buffer, ref state, depth + 1); }
                            finally { state.Exit(); }
                            if (key is not PrimitiveType primitiveKey)
                                throw new MessagePackSerializationException($"Invalid StackItem Map key type {key.Type}. Only primitive stack items can be used as map keys.");
                            state.Enter();
                            try
                            { item = DeserializeItem(ref buffer, ref state, depth + 1); }
                            finally { state.Exit(); }
                            map[primitiveKey] = item;
                        }
                        return map;
                    }
                case StackItemType.Array:
                case StackItemType.Struct:
                    {
                        NeoArray array = type == StackItemType.Array ? new NeoArray() : new NeoStruct();
                        var arrayCount = buffer.ReadArrayHeader(ref state);
                        for (int i = 0; i < arrayCount; i++)
                        {
                            state.Enter();
                            try
                            { array.Add(DeserializeItem(ref buffer, ref state, depth + 1)); }
                            finally { state.Exit(); }
                        }
                        return array;
                    }
                default:
                    throw new MessagePackSerializationException($"Invalid StackItem {type}");
            }
        }

        public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, StackItem? value)
        {
            SerializeItem(ref buffer, ref state, value, 0);
        }

        private void SerializeItem(ref TWriteBuffer buffer, ref SerializeState state, StackItem? value, int depth)
        {
            ArgumentNullException.ThrowIfNull(value);
            if (depth >= MaxDepth)
                throw new MessagePackSerializationException($"StackItem nesting exceeds the maximum supported depth of {MaxDepth}");

            buffer.WriteArrayHeader(2);
            switch (value)
            {
                case NeoBoolean:
                    buffer.WriteInt32((int)StackItemType.Boolean);
                    buffer.WriteBoolean(value.GetBoolean());
                    break;
                case NeoBuffer item:
                    buffer.WriteInt32((int)StackItemType.Buffer);
                    buffer.WriteBinary(item.InnerBuffer.Span);
                    break;
                case NeoByteString item:
                    buffer.WriteInt32((int)StackItemType.ByteString);
                    buffer.WriteBinary(item.GetSpan());
                    break;
                case NeoInteger item:
                    buffer.WriteInt32((int)StackItemType.Integer);
                    state.Enter();
                    try
                    { bigIntegerFormatter!.Serialize(ref buffer, ref state, item.GetInteger()); }
                    finally { state.Exit(); }
                    break;
                case NeoInteropInterface item:
                    buffer.WriteInt32((int)StackItemType.InteropInterface);
                    buffer.WriteString(item.GetInterface<object>().GetType().FullName ?? "<unknown InteropInterface>");
                    break;
                case NeoMap map:
                    buffer.WriteInt32((int)StackItemType.Map);
                    buffer.WriteMapHeader(map.Count);
                    foreach (var kvp in map)
                    {
                        state.Enter();
                        try
                        { SerializeItem(ref buffer, ref state, kvp.Key, depth + 1); }
                        finally { state.Exit(); }
                        state.Enter();
                        try
                        { SerializeItem(ref buffer, ref state, kvp.Value, depth + 1); }
                        finally { state.Exit(); }
                    }
                    break;
                case NeoNull:
                    buffer.WriteInt32((int)StackItemType.Any);
                    buffer.WriteNil();
                    break;
                case NeoPointer:
                    buffer.WriteInt32((int)StackItemType.Pointer);
                    buffer.WriteNil();
                    break;
                case NeoArray array:
                    buffer.WriteInt32((int)(array is NeoStruct ? StackItemType.Struct : StackItemType.Array));
                    buffer.WriteArrayHeader(array.Count);
                    foreach (var item in array)
                    {
                        state.Enter();
                        try
                        { SerializeItem(ref buffer, ref state, item, depth + 1); }
                        finally { state.Exit(); }
                    }
                    break;
                default:
                    throw new MessagePackSerializationException($"Invalid StackItem {value.GetType()}");
            }
        }
    }
#pragma warning restore MsgPack104
}
