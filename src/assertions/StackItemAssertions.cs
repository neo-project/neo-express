// Copyright (C) 2015-2026 The Neo Project.
//
// StackItemAssertions.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using FluentAssertions;
using FluentAssertions.Execution;
using FluentAssertions.Primitives;
using Neo.VM.Types;
using System.Numerics;

namespace Neo.Assertions
{
    public class StackItemAssertions : ReferenceTypeAssertions<StackItem, StackItemAssertions>
    {
        public StackItemAssertions(StackItem subject) : base(subject, AssertionChain.GetOrCreate())
        {
        }

        protected override string Identifier => nameof(StackItem);

        public AndConstraint<StackItemAssertions> BeEquivalentTo(object? expected, string because = "", params object[] becauseArgs)
        {
            if (expected == null)
            {
                CurrentAssertionChain
                    .BecauseOf(because, becauseArgs)
                    .ForCondition(Subject.IsNull)
                    .FailWith("Expected {context:StackItem} to be null{reason}, but IsNull returned {0}.", Subject.IsNull);

                return new AndConstraint<StackItemAssertions>(this);
            }
            else
            {
                return expected switch
                {
                    string expectedString => BeEquivalentTo(expectedString, because, becauseArgs),
                    BigInteger expectedInt => BeEquivalentTo(expectedInt, because, becauseArgs),
                    // Integral event/stack values arrive here boxed (e.g. an event interface
                    // declaring an int/long parameter), which defeats the implicit conversion
                    // to BigInteger; convert each integral type explicitly so they compare by
                    // numeric value instead of failing as an unknown type.
                    sbyte expectedSByte => BeEquivalentTo((BigInteger)expectedSByte, because, becauseArgs),
                    byte expectedByte => BeEquivalentTo((BigInteger)expectedByte, because, becauseArgs),
                    short expectedShort => BeEquivalentTo((BigInteger)expectedShort, because, becauseArgs),
                    ushort expectedUShort => BeEquivalentTo((BigInteger)expectedUShort, because, becauseArgs),
                    int expectedInt32 => BeEquivalentTo((BigInteger)expectedInt32, because, becauseArgs),
                    uint expectedUInt32 => BeEquivalentTo((BigInteger)expectedUInt32, because, becauseArgs),
                    long expectedInt64 => BeEquivalentTo((BigInteger)expectedInt64, because, becauseArgs),
                    ulong expectedUInt64 => BeEquivalentTo((BigInteger)expectedUInt64, because, becauseArgs),
                    char expectedChar => BeEquivalentTo((BigInteger)expectedChar, because, becauseArgs),
                    bool expectedBool => BeEquivalentTo(expectedBool, because, becauseArgs),
                    UInt160 expectedHash => BeEquivalentTo(expectedHash, because, becauseArgs),
                    UInt256 expectedHash => BeEquivalentTo(expectedHash, because, becauseArgs),
                    byte[] expectedByteArray => BeEquivalentTo(expectedByteArray.AsSpan(), because, becauseArgs),
                    ReadOnlyMemory<byte> expectedMemory => BeEquivalentTo(expectedMemory.Span, because, becauseArgs),
                    _ => UnsupportedType(expected)
                };
            }

            AndConstraint<StackItemAssertions> UnsupportedType(object expectedObject)
            {
                CurrentAssertionChain
                    .BecauseOf(because, becauseArgs)
                    .FailWith("Unknown {context:StackItem} type {0}.", expectedObject.GetType());

                return new AndConstraint<StackItemAssertions>(this);
            }
        }

        public AndConstraint<StackItemAssertions> BeEquivalentTo(string expected, string because = "", params object[] becauseArgs)
        {
            try
            {
                var subject = Subject.GetString();

                CurrentAssertionChain
                    .BecauseOf(because, becauseArgs)
                    .ForCondition(subject == expected)
                    .FailWith("Expected {context:StackItem} to be {0}{reason}, but found {1}.", expected, subject);
            }
            catch (Exception ex) when (CurrentAssertionChain.Succeeded)
            {
                CurrentAssertionChain
                    .BecauseOf(because, becauseArgs)
                    .FailWith("Expected {context:StackItem} to support GetString{reason}, but GetString failed with:{0}.", ex.Message);
            }

            return new AndConstraint<StackItemAssertions>(this);
        }

        public AndConstraint<StackItemAssertions> BeEquivalentTo(BigInteger expected, string because = "", params object[] becauseArgs)
        {
            try
            {
                var subject = Subject.GetInteger();

                CurrentAssertionChain
                    .BecauseOf(because, becauseArgs)
                    .ForCondition(subject == expected)
                    .FailWith("Expected {context:StackItem} to be {0}{reason}, but found {1}.", expected, subject);
            }
            catch (Exception ex) when (CurrentAssertionChain.Succeeded)
            {
                CurrentAssertionChain
                    .BecauseOf(because, becauseArgs)
                    .FailWith("Expected {context:StackItem} to support GetInteger{reason}, but GetInteger failed with:{0}.", ex.Message);
            }

            return new AndConstraint<StackItemAssertions>(this);
        }

        public AndConstraint<StackItemAssertions> BeEquivalentTo(bool expected, string because = "", params object[] becauseArgs)
        {
            try
            {
                var subject = Subject.GetBoolean();

                CurrentAssertionChain
                    .BecauseOf(because, becauseArgs)
                    .ForCondition(subject == expected)
                    .FailWith("Expected {context:StackItem} to be {0}{reason}, but found {1}.", expected, subject);
            }
            catch (Exception ex) when (CurrentAssertionChain.Succeeded)
            {
                CurrentAssertionChain
                    .BecauseOf(because, becauseArgs)
                    .FailWith("Expected {context:StackItem} to support GetBoolean{reason}, but GetBoolean failed with:{0}.", ex.Message);
            }

            return new AndConstraint<StackItemAssertions>(this);
        }

        public AndConstraint<StackItemAssertions> BeTrue(string because = "", params object[] becauseArgs)
            => BeEquivalentTo(true, because, becauseArgs);

        public AndConstraint<StackItemAssertions> BeFalse(string because = "", params object[] becauseArgs)
            => BeEquivalentTo(false, because, becauseArgs);


        public AndConstraint<StackItemAssertions> BeEquivalentTo(UInt160 expected, string because = "", params object[] becauseArgs)
        {
            try
            {
                var span = Subject.GetSpan();

                CurrentAssertionChain
                    .BecauseOf(because, becauseArgs)
                    .ForCondition(span.Length == 20)
                    .FailWith("Expected {context:StackItem} span to be {0}{reason}, but found {1}.", "20 bytes long", span.Length)
                    .Then
                    .Given(() => new UInt160(Subject.GetSpan()))
                    .ForCondition(hash => hash == expected)
                    .FailWith("Expected {context:StackItem} span to be {0}{reason}, but found {1}.", _ => expected, hash => hash);
            }
            catch (Exception ex) when (CurrentAssertionChain.Succeeded)
            {
                CurrentAssertionChain
                    .BecauseOf(because, becauseArgs)
                    .FailWith("Expected {context:StackItem} to support GetSpan{reason}, but GetSpan failed with:{0}.", ex.Message);
            }

            return new AndConstraint<StackItemAssertions>(this);
        }

        public AndConstraint<StackItemAssertions> BeEquivalentTo(UInt256 expected, string because = "", params object[] becauseArgs)
        {
            try
            {
                var span = Subject.GetSpan();

                CurrentAssertionChain
                    .BecauseOf(because, becauseArgs)
                    .ForCondition(span.Length == 32)
                    .FailWith("Expected {context:StackItem} span to be {0}{reason}, but found {1}.", "32 bytes long", span.Length)
                    .Then
                    .Given(() => new UInt256(Subject.GetSpan()))
                    .ForCondition(hash => hash == expected)
                    .FailWith("Expected {context:StackItem} to be {0}{reason}, but found {1}.", _ => expected, hash => hash);
            }
            catch (Exception ex) when (CurrentAssertionChain.Succeeded)
            {
                CurrentAssertionChain
                    .BecauseOf(because, becauseArgs)
                    .FailWith("Expected {context:StackItem} to support GetSpan{reason}, but GetSpan failed with:{0}.", ex.Message);
            }

            return new AndConstraint<StackItemAssertions>(this);
        }

        public AndConstraint<StackItemAssertions> BeEquivalentTo(ReadOnlySpan<byte> expected, string because = "", params object[] becauseArgs)
        {
            try
            {
                var span = Subject.GetSpan();

                CurrentAssertionChain
                    .BecauseOf(because, becauseArgs)
                    .ForCondition(span.SequenceEqual(expected))
                    .FailWith("Expected {context:StackItem} to be {0}{reason}, but found {1}.",
                        Convert.ToHexString(expected), Convert.ToHexString(span));
            }
            catch (Exception ex) when (CurrentAssertionChain.Succeeded)
            {
                CurrentAssertionChain
                    .BecauseOf(because, becauseArgs)
                    .FailWith("Expected {context:StackItem} to support GetString{reason}, but GetString failed with:{0}.", ex.Message);
            }

            return new AndConstraint<StackItemAssertions>(this);
        }

    }
}
