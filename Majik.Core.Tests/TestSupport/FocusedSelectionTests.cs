using System.Collections;
using System.Reflection;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Tests.TestSupport;

/// <summary>
/// A focused assembly (<c>tools/focus-build.sh</c>) holds part of its project.
/// <see cref="GuardClasses.WhyNotFocused"/> refuses a class that would then run
/// over less and still pass. The classes below are the shapes it must see; none
/// is a test class of its own.
/// </summary>
public sealed class FocusedSelectionTests
{
    [Theory]
    [InlineData(typeof(RowsOfAnotherClass))]
    [InlineData(typeof(RowsOfAClassData))]
    [InlineData(typeof(RowsOfADataAttribute))]
    [InlineData(typeof(SweepingClassFixture))]
    [InlineData(typeof(SweepingCollectionFixture))]
    [InlineData(typeof(CallsThroughAnInterface))]
    [InlineData(typeof(HandsItsAssemblyOn))]
    [InlineData(typeof(HandsItsOwnTypesAssemblyOn))]
    public void AClassThatSearchesItsAssembly_NeedsTheWholeBuild(Type type) =>
        Assert.NotNull(GuardClasses.WhyNotFocused(type));

    [Theory]
    [InlineData(typeof(ReadsItsOwnResources))]
    [InlineData(typeof(HandsTheEngineItsAssembly))]
    public void WhatReadsTheSameInPartOfTheProject_MayBeFocused(Type type) =>
        Assert.Null(GuardClasses.WhyNotFocused(type));
}

internal static class AssemblyRows
{
    public static IEnumerable<object[]> All() =>
        typeof(AssemblyRows).Assembly.GetTypes().Select(t => new object[] { t.Name });
}

#pragma warning disable xUnit1008 // Nothing runs these: the data attributes are what is read.
internal sealed class RowsOfAnotherClass
{
    [MemberData(nameof(AssemblyRows.All), MemberType = typeof(AssemblyRows))]
    public void Row(string name) => Assert.NotNull(name);
}

internal sealed class AssemblyRowData : IEnumerable<object[]>
{
    public IEnumerator<object[]> GetEnumerator() => AssemblyRows.All().GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal sealed class RowsOfAClassData
{
    [ClassData(typeof(AssemblyRowData))]
    public void Row(string name) => Assert.NotNull(name);
}

internal sealed class AssemblyRowsAttribute : DataAttribute
{
    public override IEnumerable<object[]> GetData(MethodInfo testMethod) => AssemblyRows.All();
}

internal sealed class RowsOfADataAttribute
{
    [AssemblyRows]
    public void Row(string name) => Assert.NotNull(name);
}
#pragma warning restore xUnit1008

internal sealed class SweepingFixture
{
    public int Count { get; } = AssemblyRows.All().Count();
}

internal sealed class SweepingClassFixture : IClassFixture<SweepingFixture>;

#pragma warning disable xUnit1027 // Read by the walk only; no test class joins it.
[CollectionDefinition("focused-selection-shape")]
internal sealed class SweepingCollection : ICollectionFixture<SweepingFixture>;
#pragma warning restore xUnit1027

[Collection("focused-selection-shape")]
internal sealed class SweepingCollectionFixture;

internal interface ICountsTypes
{
    int Count();
}

internal sealed class CountsTypes : ICountsTypes
{
    public int Count() => AssemblyRows.All().Count();
}

internal sealed class CallsThroughAnInterface
{
    public int Count()
    {
        ICountsTypes counts = new CountsTypes();
        return counts.Count();
    }
}

internal sealed class HandsItsAssemblyOn
{
    public int Count() => NodeFamilyRegistry.Discover(typeof(HandsItsAssemblyOn).Assembly).Count;
}

internal sealed class HandsItsOwnTypesAssemblyOn
{
    public int Count() => NodeFamilyRegistry.Discover(GetType().Assembly).Count;
}

internal sealed class ReadsItsOwnResources
{
    public bool Reads() =>
        typeof(ReadsItsOwnResources).Assembly.GetManifestResourceStream("none") is null
        && typeof(ReadsItsOwnResources).Assembly.GetName().Name is not null;
}

internal sealed class HandsTheEngineItsAssembly
{
    public int Count() => NodeFamilyRegistry.Discover(typeof(WholeLineFamily).Assembly).Count;
}
