// Copyright (C) 2015-2026 The Neo Project.
//
// INotificationsProvider.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo.Persistence;

namespace Neo.BlockchainToolkit.Plugins
{
    public readonly record struct NotificationInfo(
        uint BlockIndex,
        ushort TxIndex,
        ushort NotificationIndex,
        NotificationRecord Notification);

    public interface INotificationsProvider
    {
        IEnumerable<NotificationInfo> GetNotifications(
            SeekDirection direction = SeekDirection.Forward,
            IReadOnlySet<UInt160>? contracts = null,
            IReadOnlySet<string>? eventNames = null);
    }

    public static class NotificationFilter
    {
        public static bool Matches(
            NotificationRecord notification,
            IReadOnlySet<UInt160>? contracts,
            IReadOnlySet<string>? eventNames)
            => (contracts is null || contracts.Contains(notification.ScriptHash))
                && MatchesEventName(eventNames, notification.EventName);

        public static bool MatchesEventName(IReadOnlySet<string>? eventNames, string eventName)
        {
            if (eventNames is null)
                return true;

            if (eventNames is HashSet<string> set && set.Comparer == StringComparer.OrdinalIgnoreCase)
                return set.Contains(eventName);

            foreach (var name in eventNames)
            {
                if (string.Equals(name, eventName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }
}
