// Copyright (C) 2015-2026 The Neo Project.
//
// DiagnosticObserver.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using System.Diagnostics;

namespace NeoWorkNet;

using KvpObserver = IObserver<KeyValuePair<string, object?>>;

class DiagnosticObserver : IObserver<DiagnosticListener>, IDisposable
{
    readonly IReadOnlyDictionary<string, KvpObserver> observers;
    readonly List<IDisposable> subscriptions = new();
    bool disposed;

    public DiagnosticObserver(string name, KvpObserver observer)
    {
        observers = new Dictionary<string, KvpObserver>() { { name, observer } };
    }

    public void OnCompleted() { }

    public void OnError(Exception error) => throw new NotSupportedException();

    public void OnNext(DiagnosticListener value)
    {
        lock (subscriptions)
        {
            if (!disposed && observers.TryGetValue(value.Name, out var observer))
                subscriptions.Add(value.Subscribe(observer));
        }
    }

    public void Dispose()
    {
        lock (subscriptions)
        {
            disposed = true;
            foreach (var subscription in subscriptions)
                subscription.Dispose();
            subscriptions.Clear();
        }
    }
}
