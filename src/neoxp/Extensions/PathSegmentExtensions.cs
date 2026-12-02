// Copyright (C) 2015-2026 The Neo Project.
//
// PathSegmentExtensions.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using System;
using System.IO;
using System.Linq;

namespace NeoExpress
{
    internal static class PathSegmentExtensions
    {
        // A chain file may supply this value. Keep it to one path component on
        // every supported platform, regardless of the platform parsing it.
        internal static bool IsSafePathSegment(this string? value)
        {
            return !string.IsNullOrWhiteSpace(value)
                && value is not ("." or "..")
                && value[^1] is not ('.' or ' ')
                && value.IndexOfAny(new[] { '/', '\\', ':', '<', '>', '"', '|', '?', '*' }) < 0
                && value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                && !value.Any(char.IsControl);
        }
    }
}
