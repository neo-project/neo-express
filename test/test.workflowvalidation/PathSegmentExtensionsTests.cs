// Copyright (C) 2015-2026 The Neo Project.
//
// PathSegmentExtensionsTests.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using FluentAssertions;
using NeoExpress;
using Xunit;

namespace test.workflowvalidation;

public class PathSegmentExtensionsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(".. ")]
    [InlineData("...")]
    [InlineData("../outside")]
    [InlineData("..\\outside")]
    [InlineData("/tmp/outside")]
    [InlineData("C:\\outside")]
    [InlineData("C:outside")]
    [InlineData("node\nname")]
    [InlineData("node?name")]
    [InlineData("node.")]
    public void rejects_path_escape_and_invalid_file_names(string? value)
    {
        value.IsSafePathSegment().Should().BeFalse();
    }

    [Theory]
    [InlineData("node1")]
    [InlineData("node-1.wallet")]
    [InlineData("NQdj8phogx12")]
    public void accepts_single_file_name_components(string value)
    {
        value.IsSafePathSegment().Should().BeTrue();
    }
}
