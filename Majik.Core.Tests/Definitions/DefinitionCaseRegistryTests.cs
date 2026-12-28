using System.Reflection;
using FluentAssertions;
using Majik.Core.Definitions;
using Majik.Core.Tests.Definitions.Cases;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>
/// #6085 — every record of a definition has exactly one example (<see cref="RecordCase"/>), found by reflection. The failures are
/// proved on planted cases, which are private types nested here: the scan of <see cref="DefinitionCases.Discover"/> leaves this
/// class out, so a planted case never reaches the real registry.
/// </summary>
[Trait("Category", "Guard")]
public sealed class DefinitionCaseRegistryTests
{
    private static readonly Assembly Engine = typeof(CardDefinition).Assembly;

    // ---- the real registry ----

    [Fact]
    [Trait("ReleaseCohort", "check")]
    public void EveryRecordOfADefinition_HasExactlyOneExample()
    {
        var cases = DefinitionCases.All; // fails with every record two cases claim

        DefinitionCases.Missing(DefinitionCases.Inventory(Engine), cases).Should().BeEmpty(
            "each record needs an example, and nothing else: the equality of a record is proved from it");
    }

    [Fact]
    public void TheInventory_IsEveryConcreteTypeOfDefinitionData_WhateverItsBase()
    {
        var names = DefinitionCases.Inventory(Engine).Select(t => t.Name).ToList();

        names.Should().Contain(["Draw", "MeldPair", "SelectedFaces", "PredefinedToken"],
            "four types hang under no base the earlier guard listed");
        names.Should().Contain(["GoadDesignation", "VentureLimit"], "a private type is a record of a definition too");
        names.Should().NotContain(["EffectDef", "FrameDef"], "an abstract base is not a record");
    }

    [Fact]
    public void VisibleAbstractDefinitionBases_HaveNoExternallyAccessibleNonCopyConstructor()
    {
        var open = Engine.GetTypes().Where(t => t.IsAbstract && typeof(IDefinitionData).IsAssignableFrom(t) && !t.IsInterface)
            .Where(HasExternalNonCopyConstructor).Select(t => t.FullName).ToList();

        open.Should().BeEmpty("the inventory reads the engine only, so ordinary construction through a definition base stays within the engine and its friends");
    }

    [Fact]
    public void AnExternallyAccessibleNonCopyConstructor_IsFound()
    {
        HasExternalNonCopyConstructor(typeof(PlantedOpenBase)).Should().BeTrue();
        HasExternalNonCopyConstructor(typeof(PlantedClosedBase)).Should().BeFalse();
    }

    // ---- planted failures ----

    [Fact]
    public void ARecordWithNoExample_IsReported_AndSoIsAPrivateOne()
    {
        var found = DefinitionCases.Missing([typeof(PlantedRecord), typeof(PlantedPrivateRecord)], new Dictionary<Type, RecordCase>());

        found.Should().HaveCount(2);
        found.Should().Contain(line => line.Contains("PlantedRecord has no example") && line.Contains("RecordCase<"));
        found.Should().Contain(line => line.Contains("PlantedPrivateRecord has no example"));
    }

    [Fact]
    public void AnExampleOfATypeThatIsNotDefinitionData_IsReported()
    {
        var cases = DefinitionCases.Resolve([new PlantedOnly()]);

        DefinitionCases.Missing([], cases).Should().ContainSingle(line => line.Contains(nameof(PlantedOnly)) && line.Contains("delete the case"));
    }

    [Fact]
    public void TwoCasesForOneRecord_Fail_NamingBothClasses_InEitherOrder()
    {
        string Message(params RecordCase[] cases) => ((Func<object>)(() => DefinitionCases.Resolve(cases))).Should().Throw<InvalidOperationException>().Which.Message;

        var forward = Message(new PlantedOnly(), new PlantedSecond());
        var backward = Message(new PlantedSecond(), new PlantedOnly());

        forward.Should().Be(backward, "the order the classes are found in changes nothing");
        forward.Should().Contain(typeof(PlantedRecord).FullName!).And.Contain(typeof(PlantedOnly).FullName!).And.Contain(typeof(PlantedSecond).FullName!);
        forward.IndexOf(typeof(PlantedOnly).FullName!, StringComparison.Ordinal)
            .Should().BeLessThan(forward.IndexOf(typeof(PlantedSecond).FullName!, StringComparison.Ordinal), "named in ordinal order");
    }

    [Fact]
    public void ACaseThatCannotBeUsed_FailsByName()
    {
        Message(() => DefinitionCases.Instantiate<RecordCase>([typeof(PlantedNeedsAnArgument)])).Should().Contain(typeof(PlantedNeedsAnArgument).FullName!);
        Message(() => DefinitionCases.Instantiate<RecordCase>([typeof(PlantedOpenGeneric<>)])).Should().Contain("PlantedOpenGeneric");
        Message(() => DefinitionCases.Instantiate<RecordCase>([typeof(PlantedThrowingConstructor)])).Should().Contain(typeof(PlantedThrowingConstructor).FullName!);
        Message(() => DefinitionCases.Resolve([new PlantedWrongType()])).Should()
            .Contain(typeof(PlantedWrongType).FullName!).And.Contain(typeof(PlantedDerived).FullName!);
        DefinitionCases.Instantiate<RecordCase>([typeof(PlantedOnly), typeof(PlantedSecond)]).Should().HaveCount(2);

        static string Message(Action action) => action.Should().Throw<InvalidOperationException>().Which.Message;
    }

    [Fact]
    public void ACaseOfAnAbstractBase_MayMakeAnyRecordOfIt()
    {
        DefinitionCases.Resolve([new PlantedThroughItsBase()]).Keys.Should().Equal(typeof(PlantedUnder));
    }

    [Fact]
    public void TheRegistry_LeavesThePlantedCasesOut()
    {
        DefinitionCases.All.Keys.Should().NotContain(typeof(PlantedRecord));
        DefinitionCases.All.Values.Should().NotContain(c => c.GetType().DeclaringType == typeof(DefinitionCaseRegistryTests));
    }

    [Fact]
    public void ASharedInstance_NeedsOneInstance()
    {
        DefinitionCases.Problems(typeof(PlantedRecord), new PlantedShared()).Should().ContainSingle(p => p.Contains("one object"));
        DefinitionCases.Problems(typeof(PlantedRecord), new PlantedSharedOnPurpose()).Should().BeEmpty();
        DefinitionCases.Problems(typeof(PlantedRecord), new PlantedOnly()).Should().BeEmpty();
    }

    [Fact]
    public void BothExamples_MustHaveTheRegisteredType()
    {
        var found = new PlantedThroughItsBase();

        DefinitionCases.Problems(typeof(PlantedOtherUnder), found).Should()
            .ContainSingle(p => p.Contains(typeof(PlantedOtherUnder).FullName!) && p.Contains(typeof(PlantedUnder).FullName!));
    }

    [Fact]
    public void ADifferentValueThatIsEqual_IsReported()
    {
        DefinitionCases.Problems(typeof(PlantedRecord), new PlantedDifferent(new PlantedRecord(2))).Should().BeEmpty();
        DefinitionCases.Problems(typeof(PlantedRecord), new PlantedDifferent(new PlantedRecord(1))).Should().ContainSingle(p => p.Contains("different equals the example"));
    }

    [Fact]
    public void ARefusedConstructionThatDoesNotThrow_IsReported()
    {
        DefinitionCases.Problems(typeof(PlantedRecord), new PlantedRefused(() => throw new ArgumentOutOfRangeException("n"))).Should().BeEmpty("a subtype of ArgumentException is one");
        DefinitionCases.Problems(typeof(PlantedRecord), new PlantedRefused(() => { })).Should().ContainSingle(p => p.Contains("did not throw"));
        DefinitionCases.Problems(typeof(PlantedRecord), new PlantedRefused(() => throw new InvalidOperationException())).Should().ContainSingle(p => p.Contains("InvalidOperationException"));
    }

    [Fact]
    public void TheInventory_FindsNestedAndPrivateTypes()
    {
        DefinitionCases.Inventory(typeof(DefinitionCaseRegistryTests).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            .Should().BeEquivalentTo([typeof(PlantedRecord), typeof(PlantedPrivateRecord), typeof(PlantedDerived), typeof(PlantedBase), typeof(PlantedUnder), typeof(PlantedOtherUnder)]);
    }

    // ---- what the tests plant ----

    private static bool HasExternalNonCopyConstructor(Type type) =>
        type.IsVisible && type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(c => !(c.GetParameters() is [var only] && only.ParameterType == type)) // the copy constructor of a record
            .Any(c => c.IsPublic || c.IsFamily || c.IsFamilyOrAssembly);

    public abstract record PlantedOpenBase : IDefinitionData
    {
        protected PlantedOpenBase() { }
    }

    public abstract record PlantedClosedBase : IDefinitionData
    {
        private protected PlantedClosedBase() { }
    }

    private sealed record PlantedRecord(int N) : IDefinitionData;

    private sealed record PlantedPrivateRecord(int N) : IDefinitionData;

    private record PlantedBase(int N) : IDefinitionData;

    private sealed record PlantedDerived(int N) : PlantedBase(N);

    private abstract record PlantedAbstract : IDefinitionData;

    private sealed record PlantedUnder(int N) : PlantedAbstract;

    private sealed record PlantedOtherUnder : PlantedAbstract;

    private sealed class PlantedOnly : RecordCase<PlantedRecord>
    {
        protected override PlantedRecord Make() => new(1);
    }

    private sealed class PlantedSecond : RecordCase<PlantedRecord>
    {
        protected override PlantedRecord Make() => new(1);
    }

    private sealed class PlantedNeedsAnArgument(int n) : RecordCase<PlantedRecord>
    {
        protected override PlantedRecord Make() => new(n);
    }

    private sealed class PlantedThrowingConstructor : RecordCase<PlantedRecord>
    {
        private PlantedThrowingConstructor() => throw new InvalidOperationException("planted constructor failure");

        protected override PlantedRecord Make() => new(1);
    }

    private sealed class PlantedOpenGeneric<T> : RecordCase<PlantedRecord>
    {
        protected override PlantedRecord Make() => new(1);
    }

    private sealed class PlantedWrongType : RecordCase<PlantedBase>
    {
        protected override PlantedBase Make() => new PlantedDerived(1);
    }

    private sealed class PlantedThroughItsBase : RecordCase<PlantedAbstract>
    {
        protected override PlantedAbstract Make() => new PlantedUnder(1);
    }

    private sealed class PlantedShared : RecordCase<PlantedRecord>
    {
        private static readonly PlantedRecord One = new(1);

        protected override PlantedRecord Make() => One;
    }

    private sealed class PlantedSharedOnPurpose : RecordCase<PlantedRecord>
    {
        private static readonly PlantedRecord One = new(1);

        internal override bool OneInstance => true;

        protected override PlantedRecord Make() => One;
    }

    private sealed class PlantedDifferent(PlantedRecord other) : RecordCase<PlantedRecord>
    {
        internal override IEnumerable<object> Different() => [other];

        protected override PlantedRecord Make() => new(1);
    }

    private sealed class PlantedRefused(Action construct) : RecordCase<PlantedRecord>
    {
        internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => Run())];

        private object Run()
        {
            construct();
            return Make();
        }

        protected override PlantedRecord Make() => new(1);
    }
}
