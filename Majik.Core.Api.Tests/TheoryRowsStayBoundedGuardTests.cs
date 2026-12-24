using System.Reflection;
using FluentAssertions;
using Majik.TestSupport;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests;

/// <summary>
/// majik#6458 — no test case of this assembly grows without bound with the card
/// pool. A theory is one test case here, its rows together, so one with many rows
/// is a <see cref="SlicedTheoryAttribute"/> and a slice stays small.
/// </summary>
[Trait("Category", "Guard")]
public sealed class TheoryRowsStayBoundedGuardTests
{
    /// <summary>A plain theory with more rows than this is sliced.</summary>
    public const int MostRowsInAPlainTheory = 1_000;

    /// <summary>A sliced theory whose largest slice passes this takes more slices.
    /// The slowest rows per card take well under 0.2 s, so a slice stays far
    /// inside the 420 s of <c>--blame-hang</c>.</summary>
    public const int MostRowsInASlice = 600;

    [Fact]
    public void EveryTheory_IsASmallEnoughTestCase()
    {
        var theories = typeof(TheoryRowsStayBoundedGuardTests).Assembly.GetTypes()
            // What xunit discovers: visible classes, and their methods of any access.
            .Where(type => type is { IsClass: true, IsVisible: true, ContainsGenericParameters: false }
                && (!type.IsAbstract || type.IsSealed))
            .SelectMany(type => type.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            .Where(method => method.GetCustomAttribute<TheoryAttribute>() is not null)
            .ToList();

        // #6414: data this test is first to build is not charged to it.
        var tooBig = OutsideAnyTest.Run(() => theories
            .Select(method => (Method: method, Rows: method.GetCustomAttributes<DataAttribute>(inherit: false)
                .Sum(data => data.GetData(method).Count())))
            .Select(theory => Problem(theory.Method, theory.Rows))
            .OfType<string>()
            .ToList());

        theories.Should().NotBeEmpty();
        tooBig.Should().BeEmpty();
    }

    [Theory]
    [InlineData(1_000, 0, true)]
    [InlineData(1_001, 0, false)]
    [InlineData(32_000, 64, true)]
    [InlineData(38_400, 64, true)]
    [InlineData(38_401, 64, false)]
    public void TheBound_IsOnRowsPerTestCase(int rows, int slices, bool fits) =>
        (Problem(rows, slices) is null).Should().Be(fits);

    private static string? Problem(MethodInfo method, int rows) =>
        Problem(rows, method.GetCustomAttribute<SlicedTheoryAttribute>()?.Slices ?? 0) is { } problem
            ? $"{method.DeclaringType!.Name}.{method.Name}: {problem}"
            : null;

    private static string? Problem(int rows, int slices)
    {
        if (slices == 0)
            return rows > MostRowsInAPlainTheory
                ? $"{rows} rows in one test case: make it a [SlicedTheory] (at most {MostRowsInAPlainTheory} without)"
                : null;
        var largest = (rows + slices - 1) / slices;
        return largest > MostRowsInASlice
            ? $"{largest} rows in a slice: raise Slices (at most {MostRowsInASlice})"
            : null;
    }
}
