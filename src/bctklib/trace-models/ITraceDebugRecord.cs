// Copyright (C) 2015-2026 The Neo Project.
//
// ITraceDebugRecord.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using MessagePack;

namespace Neo.BlockchainToolkit.TraceDebug
{
    [MessagePackObject]
    [UnionTag(typeof(TraceRecord), TraceRecord.RecordKey)]
    [UnionTag(typeof(NotifyRecord), NotifyRecord.RecordKey)]
    [UnionTag(typeof(LogRecord), LogRecord.RecordKey)]
    [UnionTag(typeof(ResultsRecord), ResultsRecord.RecordKey)]
    [UnionTag(typeof(FaultRecord), FaultRecord.RecordKey)]
    [UnionTag(typeof(ScriptRecord), ScriptRecord.RecordKey)]
    [UnionTag(typeof(StorageRecord), StorageRecord.RecordKey)]
    [UnionTag(typeof(ProtocolSettingsRecord), ProtocolSettingsRecord.RecordKey)]
    public interface ITraceDebugRecord
    {
    }
}
