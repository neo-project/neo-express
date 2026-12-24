// Copyright (C) 2015-2026 The Neo Project.
//
// NotifyEventArgsAssertions.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using FluentAssertions;
using FluentAssertions.Execution;
using FluentAssertions.Primitives;
using Neo.SmartContract;
using System.Linq.Expressions;

namespace Neo.Assertions
{
    public class NotifyEventArgsAssertions : ReferenceTypeAssertions<NotifyEventArgs, NotifyEventArgsAssertions>
    {
        public NotifyEventArgsAssertions(NotifyEventArgs subject) : base(subject, AssertionChain.GetOrCreate())
        {
        }

        protected override string Identifier => nameof(NotifyEventArgs);

        public AndConstraint<NotifyEventArgsAssertions> BeEquivalentTo<T>(Expression<Action<T>> expected, string because = "", params object[] becauseArgs)
        {
            var methodCall = (MethodCallExpression)expected.Body;

            CurrentAssertionChain
                .BecauseOf(because, becauseArgs)
                .ForCondition(Subject.EventName == methodCall.Method.Name)
                .FailWith("Expected {context:NotifyEventArgs} to have {0}{reason} event name, but found {1}.", methodCall.Method.Name, Subject.EventName)
                .Then
                .ForCondition(Subject.State.Count == methodCall.Arguments.Count)
                .FailWith("Expected {context:NotifyEventArgs} to have {0}{reason} state items, but found {1}.", methodCall.Arguments.Count, Subject.State.Count);

            if (!CurrentAssertionChain.Succeeded)
                return new AndConstraint<NotifyEventArgsAssertions>(this);

            for (var i = 0; i < methodCall.Arguments.Count; i++)
            {
                var obj = Expression.Lambda(methodCall.Arguments[i]).Compile().DynamicInvoke();
                Subject.State[i].Should().BeEquivalentTo(obj);
            }

            return new AndConstraint<NotifyEventArgsAssertions>(this);
        }

        public AndConstraint<NotifyEventArgsAssertions> BeSentBy(ContractState expected, string because = "", params object[] becauseArgs)
            => BeSentBy(expected.Hash, because, becauseArgs);

        public AndConstraint<NotifyEventArgsAssertions> BeSentBy(UInt160 expected, string because = "", params object[] becauseArgs)
        {
            CurrentAssertionChain
                .BecauseOf(because, becauseArgs)
                .ForCondition(Subject.ScriptHash == expected)
                .FailWith("Expected {context:NotifyEventArgs} to be sent by {0}{reason}, but found {1}.", expected, Subject.ScriptHash);

            return new AndConstraint<NotifyEventArgsAssertions>(this);
        }
    }
}
