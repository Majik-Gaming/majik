using FluentAssertions;
using Majik.Core.Game;
using Majik.TestSupport;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #6414 — data the tests of a process share is built by whichever test touches
/// it first, and what that build reports is no test's. A fault a test causes
/// itself still fails it.
/// </summary>
public sealed class OutsideAnyTestTests
{
    private static void Report(string context) =>
        EngineDiagnostics.Report(new NotSupportedException(context), context);

    [Fact]
    public void AFaultOfSharedWork_ReachesNoCollectorOfTheCallingTest()
    {
        // On a flow of its own: this test reports a fault of its own below.
        OutsideAnyTest.Run(() =>
        {
            using var mine = EngineDiagnostics.Collect();
            var caller = Environment.CurrentManagedThreadId;

            OutsideAnyTest.Run(() =>
            {
                // The case Task.Run cannot rule out: the work is on the caller's own thread.
                Environment.CurrentManagedThreadId.Should().Be(caller);
                Report("of the shared work");
            });

            mine.Faults.Should().BeEmpty();
            Report("of the caller");
            mine.Faults.Select(f => f.Context).Should().Equal(["of the caller"],
                "the caller's flow is as it was once the work returns");
        });
    }

    [Fact]
    public void ATestThatCausesAContainedFault_StillFails()
    {
        // The assembly's own check, on a flow of its own so that this test is not the one it fails.
        OutsideAnyTest.Run(() =>
        {
            var check = new FailOnUnexpectedContainedFaultAttribute();
            var test = typeof(OutsideAnyTestTests).GetMethod(nameof(ATestThatCausesAContainedFault_StillFails))!;
            check.Before(test);
            OutsideAnyTest.Run(() => Report("shared"));
            Report("the test's own");

            var after = () => check.After(test);

            after.Should().Throw<XunitException>().WithMessage("*the test's own*")
                .Which.Message.Should().NotContain("shared");
        });
    }

    [Fact]
    public void WhatSharedWorkReturnsAndThrows_ReachesTheCaller()
    {
        OutsideAnyTest.Run(() => 6414).Should().Be(6414);
        var fail = () => OutsideAnyTest.Run(() => throw new InvalidOperationException("boom"));
        fail.Should().Throw<InvalidOperationException>().WithMessage("boom");
    }
}
