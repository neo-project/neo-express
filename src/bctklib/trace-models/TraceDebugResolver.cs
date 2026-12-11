// Copyright (C) 2015-2026 The Neo Project.
//
// TraceDebugResolver.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using MessagePack.Formatters.Neo.BlockchainToolkit;
using MessagePack.Formatters.Neo.BlockchainToolkit.TraceDebug;
using Neo;
using Neo.BlockchainToolkit.TraceDebug;
using Neo.SmartContract;
using Neo.VM;
using StackItem = Neo.VM.Types.StackItem;

namespace MessagePack.Resolvers
{
    public static class TraceDebugResolver
    {
        public static readonly MessagePackFormatterResolver Instance = new(
            MessagePackFormatterFactory.Combine(new TraceDebugFormatterFactory(), MessagePackFormatterFactory.Default));
    }

    public sealed partial class TraceDebugFormatterFactory : MessagePackFormatterFactory
    {
        public override object? CreateFormatter<TWriteBuffer, TReadBuffer>(Type type)
        {
            if (type == typeof(Script))
                return new ScriptFormatter<TWriteBuffer, TReadBuffer>();
            if (type == typeof(StackItem))
                return new StackItemFormatter<TWriteBuffer, TReadBuffer>();
            if (type == typeof(StorageItem))
                return new StorageItemFormatter<TWriteBuffer, TReadBuffer>();
            if (type == typeof(TraceRecord))
                return new TraceRecordFormatter<TWriteBuffer, TReadBuffer>();
            if (type == typeof(UInt160))
                return new UInt160Formatter<TWriteBuffer, TReadBuffer>();
            if (type == typeof(UInt256))
                return new UInt256Formatter<TWriteBuffer, TReadBuffer>();
            return null;
        }
    }
}
