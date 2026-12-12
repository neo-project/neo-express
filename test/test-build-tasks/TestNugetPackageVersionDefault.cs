// Copyright (C) 2015-2026 The Neo Project.
//
// TestNugetPackageVersionDefault.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo.BuildTasks;
using Xunit;

namespace build_tasks
{
    public class TestNugetPackageVersionDefault
    {
        [Fact]
        public void default_version_can_be_converted_to_string()
        {
            var version = default(NugetPackageVersion);

            Assert.Equal("0.0.0", version.ToString());
        }

        [Fact]
        public void failed_parse_result_can_be_converted_to_string()
        {
            Assert.False(NugetPackageVersion.TryParse("invalid", out var version));

            Assert.Equal("0.0.0", version.ToString());
        }

        [Theory]
        [InlineData(0, 0, 0, "0.0.0")]
        [InlineData(1, 2, 3, "1.2.3")]
        public void version_without_suffix_can_be_converted_to_string(int major, int minor, int patch, string expected)
        {
            var version = new NugetPackageVersion(major, minor, patch);

            Assert.Equal(expected, version.ToString());
        }

        [Theory]
        [InlineData("rc1", "1.2.3-rc1")]
        [InlineData("", "1.2.3")]
        [InlineData(" ", "1.2.3")]
        public void version_with_explicit_suffix_can_be_converted_to_string(string suffix, string expected)
        {
            var version = new NugetPackageVersion(1, 2, 3, suffix);

            Assert.Equal(expected, version.ToString());
        }

        [Fact]
        public void default_versions_are_equal()
        {
            var first = default(NugetPackageVersion);
            var second = default(NugetPackageVersion);

            Assert.Equal(0, first.CompareTo(second));
            Assert.True(first == second);
            Assert.False(first != second);
            Assert.True(first.Equals(second));
            Assert.True(second.Equals(first));
            Assert.Equal(first.GetHashCode(), second.GetHashCode());
        }

        [Fact]
        public void default_version_equals_zero_version()
        {
            var def = default(NugetPackageVersion);
            var zero = new NugetPackageVersion(0, 0, 0, "");

            Assert.Equal(0, def.CompareTo(zero));
            Assert.Equal(0, zero.CompareTo(def));
            Assert.True(def == zero);
            Assert.True(zero == def);
            Assert.False(def != zero);
            Assert.False(zero != def);
            Assert.True(def.Equals(zero));
            Assert.True(zero.Equals(def));
            Assert.Equal(def.GetHashCode(), zero.GetHashCode());
        }

        [Fact]
        public void default_version_does_not_equal_nonzero_version()
        {
            var def = default(NugetPackageVersion);
            var one = new NugetPackageVersion(1, 0, 0);

            Assert.True(def.CompareTo(one) < 0);
            Assert.True(one.CompareTo(def) > 0);
            Assert.False(def == one);
            Assert.False(one == def);
            Assert.True(def != one);
            Assert.True(one != def);
            Assert.False(def.Equals(one));
            Assert.False(one.Equals(def));
        }

        [Fact]
        public void equals_and_gethashcode_ignore_suffix_case_like_compareto()
        {
            var upper = new NugetPackageVersion(1, 2, 3, "RC1");
            var lower = new NugetPackageVersion(1, 2, 3, "rc1");

            Assert.Equal(0, upper.CompareTo(lower));
            Assert.True(upper == lower);
            Assert.False(upper != lower);
            Assert.True(upper.Equals(lower));
            Assert.True(lower.Equals(upper));
            Assert.Equal(upper.GetHashCode(), lower.GetHashCode());
        }
    }
}
