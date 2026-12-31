using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The cells of <see cref="StaticBonusFamily"/> (#5940): the baseline plays every reading the pool prints, and
/// <c>ControlChange</c>, <c>ThreeSeats</c> and <c>Copy</c> are sweeps of the per-card game
/// (<see cref="StaticBonusLinesInAGameTests"/>) for each partition. <c>LastKnownInformation</c> is the cases of
/// <see cref="StaticBonusScenarioTests"/>. The replacement scenario is excluded by the family: a static change of power,
/// toughness or abilities is not an event (CR 611.3a, 614.1).
/// </summary>
[Trait("Category", "Guard")]
public sealed class StaticBonusProofTests(ITestOutputHelper output)
{
    internal const string F = "line.static-bonus";
    internal const string Pt = StaticBonusFamily.AttachedPt;
    internal const string Lowers = StaticBonusFamily.AttachedLowersToughness;
    internal const string Keywords = StaticBonusFamily.AttachedKeywords;
    internal const string Both = StaticBonusFamily.AttachedPtKeywords;
    internal const string Group = StaticBonusFamily.GroupKeywords;
    internal const string GroupPt = StaticBonusFamily.GroupPt;
    internal const string GroupPtOther = StaticBonusFamily.GroupPtOther;
    internal const string GroupPtControlled = StaticBonusFamily.GroupPtControlled;

    internal const string GroupOfPt = StaticBonusFamily.GroupOfPt;
    internal const string GroupOfLowers = StaticBonusFamily.GroupOfLowers;
    internal const string GroupOfKeywords = StaticBonusFamily.GroupOfKeywords;
    internal const string GroupOfPtKeywords = StaticBonusFamily.GroupOfPtKeywords;

    private static StaticBonusProof Proof() => new();

    public static TheoryData<string, string?> Readings()
    {
        var data = new TheoryData<string, string?>();
        foreach (var reading in ProofRunner.For(Proof()).Cases.Cast<LineReading>()) data.Add(reading.Parameters, reading.Self);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = Pt)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Lowers)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Keywords)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Both)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Group)]
    [ProvesFamily(F, Scenario.Baseline, Partition = GroupPt)]
    [ProvesFamily(F, Scenario.Baseline, Partition = GroupPtOther)]
    [ProvesFamily(F, Scenario.Baseline, Partition = GroupPtControlled)]
    [ProvesFamily(F, Scenario.Baseline, Partition = GroupOfPt)]
    [ProvesFamily(F, Scenario.Baseline, Partition = GroupOfLowers)]
    [ProvesFamily(F, Scenario.Baseline, Partition = GroupOfKeywords)]
    [ProvesFamily(F, Scenario.Baseline, Partition = GroupOfPtKeywords)]
    [ProvesFamily(F, Scenario.Baseline, Partition = StaticBonusFamily.TurnHexproof)]
    public async Task Baseline_EveryReadingChangesTheCreatureItIsOnExactly(string parameters, string? self) =>
        await ProofRunner.For(Proof()).Baseline(new LineReading("static-bonus", parameters, Self: self));

    [Fact]
    public async Task AnInclusiveBonusFailsTheSourceExclusionProof()
    {
        var original = new LineReading("static-bonus", $"{GroupPtOther} Dinosaur +1/+1");
        var inclusive = original with { Parameters = $"{GroupPt} Dinosaur +1/+1" };
        var runner = ProofRunner.For(Proof());
        await runner.Baseline(original);
        (await runner.Kills(original, inclusive)).Should().BeTrue();
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Pt)]
    public Task ControlChange_EveryCardOfAChange() =>
        Proof().Sweep(Pt, Variant.ControlChange, StaticBonusLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Lowers)]
    public Task ControlChange_EveryCardThatLowersToughness() =>
        Proof().Sweep(Lowers, Variant.ControlChange, StaticBonusLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Keywords)]
    public Task ControlChange_EveryCardOfKeywords() =>
        Proof().Sweep(Keywords, Variant.ControlChange, StaticBonusLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Both)]
    public Task ControlChange_EveryCardOfAChangeAndKeywords() =>
        Proof().Sweep(Both, Variant.ControlChange, StaticBonusLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Pt)]
    public Task ThreeSeats_EveryCardOfAChange() =>
        Proof().Sweep(Pt, Variant.ThreeSeats, StaticBonusLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Lowers)]
    public Task ThreeSeats_EveryCardThatLowersToughness() =>
        Proof().Sweep(Lowers, Variant.ThreeSeats, StaticBonusLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Keywords)]
    public Task ThreeSeats_EveryCardOfKeywords() =>
        Proof().Sweep(Keywords, Variant.ThreeSeats, StaticBonusLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Both)]
    public Task ThreeSeats_EveryCardOfAChangeAndKeywords() =>
        Proof().Sweep(Both, Variant.ThreeSeats, StaticBonusLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Pt)]
    public Task Copy_EveryCardOfAChange() =>
        Proof().Sweep(Pt, Variant.Copy, StaticBonusLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Lowers)]
    public Task Copy_EveryCardThatLowersToughness() =>
        Proof().Sweep(Lowers, Variant.Copy, StaticBonusLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Keywords)]
    public Task Copy_EveryCardOfKeywords() =>
        Proof().Sweep(Keywords, Variant.Copy, StaticBonusLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Both)]
    public Task Copy_EveryCardOfAChangeAndKeywords() =>
        Proof().Sweep(Both, Variant.Copy, StaticBonusLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Group)]
    [InlineData(GroupPt)]
    [InlineData(GroupPtOther)]
    [InlineData(GroupPtControlled)]
    [InlineData(GroupOfPt)]
    [InlineData(GroupOfLowers)]
    [InlineData(GroupOfKeywords)]
    [InlineData(GroupOfPtKeywords)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = GroupPtControlled)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Group)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = GroupPt)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = GroupPtOther)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = GroupOfPt)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = GroupOfLowers)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = GroupOfKeywords)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = GroupOfPtKeywords)]
    public Task ControlChange_EveryGroupGrant(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, StaticBonusLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Group)]
    [InlineData(GroupPt)]
    [InlineData(GroupPtOther)]
    [InlineData(GroupPtControlled)]
    [InlineData(GroupOfPt)]
    [InlineData(GroupOfLowers)]
    [InlineData(GroupOfKeywords)]
    [InlineData(GroupOfPtKeywords)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = GroupPtControlled)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Group)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = GroupPt)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = GroupPtOther)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = GroupOfPt)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = GroupOfLowers)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = GroupOfKeywords)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = GroupOfPtKeywords)]
    public Task ThreeSeats_EveryGroupGrant(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, StaticBonusLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Group)]
    [InlineData(GroupPt)]
    [InlineData(GroupPtOther)]
    [InlineData(GroupPtControlled)]
    [InlineData(GroupOfPt)]
    [InlineData(GroupOfLowers)]
    [InlineData(GroupOfKeywords)]
    [InlineData(GroupOfPtKeywords)]
    [ProvesFamily(F, Scenario.Copy, Partition = GroupPtControlled)]
    [ProvesFamily(F, Scenario.Copy, Partition = Group)]
    [ProvesFamily(F, Scenario.Copy, Partition = GroupPt)]
    [ProvesFamily(F, Scenario.Copy, Partition = GroupPtOther)]
    [ProvesFamily(F, Scenario.Copy, Partition = GroupOfPt)]
    [ProvesFamily(F, Scenario.Copy, Partition = GroupOfLowers)]
    [ProvesFamily(F, Scenario.Copy, Partition = GroupOfKeywords)]
    [ProvesFamily(F, Scenario.Copy, Partition = GroupOfPtKeywords)]
    public Task Copy_EveryGroupGrant(string partition) =>
        Proof().Sweep(partition, Variant.Copy, StaticBonusLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = GroupPt)]
    public void ADepartingCreatureKeepsTheLiveSubtypeBonusInItsSnapshot()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Crucible of Fire");
        var dragon = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        var laterDragon = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        game.Services.Effects.Register(TypeEffects.AddSubtype(dragon, CardSubtype.Dragon));
        game.Services.Effects.Register(TypeEffects.AddSubtype(laterDragon, CardSubtype.Dragon));
        var moves = game.Record<CardMovedEvent>();

        ScenarioKit.Leave(game, dragon);
        ScenarioKit.Leave(game, source);
        ScenarioKit.Leave(game, laterDragon);

        var first = moves.Single(move => move.Card == dragon).Departed!;
        (first.Power, first.Toughness).Should().Be((6, 8));
        var later = moves.Single(move => move.Card == laterDragon).Departed!;
        (later.Power, later.Toughness).Should().Be((3, 5));
    }

    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = GroupPtControlled)]
    public void ADepartingCreatureKeepsTheTeamBonusInItsSnapshot()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Glorious Anthem");
        var creature = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        var later = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        var moves = game.Record<CardMovedEvent>();

        ScenarioKit.Leave(game, creature);
        ScenarioKit.Leave(game, source);
        ScenarioKit.Leave(game, later);

        var first = moves.Single(move => move.Card == creature).Departed!;
        (first.Power, first.Toughness).Should().Be((4, 6));
        var second = moves.Single(move => move.Card == later).Departed!;
        (second.Power, second.Toughness).Should().Be((3, 5));
    }

    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Group)]
    public void ADepartingAttackerKeepsGrantedLifelinkInItsSnapshot()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Enchantment("Fixture Anthem", "{1}");
        foreach (var ability in new StaticBonusFamily().Define(new LineReading("static-bonus", "attacking-creatures-you-control lifelink"))!)
            definition.WithAbility(ability);
        var anthem = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
        var attacker = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        var bystander = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, attacker));
        var moves = game.Record<CardMovedEvent>();

        ScenarioKit.Leave(game, attacker);
        ScenarioKit.Leave(game, bystander);
        ScenarioKit.Leave(game, anthem);

        moves.Single(move => move.Card == attacker).Departed!.DamageKeywords.Lifelink.Should().BeTrue();
        moves.Single(move => move.Card == bystander).Departed!.DamageKeywords.Lifelink.Should().BeFalse();
    }

    [Theory]
    [InlineData("of artifact_creatures_you_control +1/+1", 1, 1)]
    [InlineData("of creature_tokens_you_control -1/-1", -1, -1)]
    [InlineData("of black_creatures flying", 0, 0)]
    [InlineData("of other_Dinosaurs_you_control +1/+1 trample", 1, 1)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = GroupOfPt)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = GroupOfLowers)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = GroupOfKeywords)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = GroupOfPtKeywords)]
    public void ADepartingMemberOfAnyGroupKeepsItsBonusInItsSnapshot(string parameters, int power, int toughness)
    {
        using var game = new TestGame();
        var parts = StaticBonusFamily.Parse(parameters)!;
        var definition = CardDefinition.Enchantment("Fixture Anthem", "{1}");
        foreach (var ability in new StaticBonusFamily().Define(new LineReading("static-bonus", parameters))!)
            definition.WithAbility(ability);
        var anthem = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
        var creature = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        var later = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        foreach (var member in new[] { creature, later }) MakeMember(game, parts, member);
        if (parameters.Contains("tokens", StringComparison.Ordinal))
        {
            creature = TokenFactory.CreateCopies(creature, game.Alice, 1, game.Services.Zones).Single();
            later = TokenFactory.CreateCopies(later, game.Alice, 1, game.Services.Zones).Single();
        }
        var moves = game.Record<CardMovedEvent>();

        ScenarioKit.Leave(game, creature);
        ScenarioKit.Leave(game, anthem);
        ScenarioKit.Leave(game, later);

        var first = moves.Single(move => move.Card == creature).Departed!;
        (first.Power, first.Toughness).Should().Be((3 + power, 5 + toughness));
        var second = moves.Single(move => move.Card == later).Departed!;
        (second.Power, second.Toughness).Should().Be((3, 5));
    }

    private static void MakeMember(TestGame game, StaticBonusFamily.Parts parts, Permanent creature)
    {
        var filter = parts.Group!.Filter;
        if (StaticBonusFamily.GroupTerms.Has(filter, ObjectFilter.Is(CardType.Artifact)))
            game.Services.Effects.Register(TypeEffects.AddType(creature, CardType.Artifact));
        if (StaticBonusFamily.GroupTerms.Has(filter, ObjectFilter.Is(ManaColor.Black)))
            game.Services.Effects.Register(ColorEffects.BecomesColors(creature, [ManaColor.Black], untilEndOfTurn: false));
        if (StaticBonusFamily.GroupTerms.Has(filter, ObjectFilter.Is(CardSubtype.Dinosaur)))
            game.Services.Effects.Register(TypeEffects.AddSubtype(creature, CardSubtype.Dinosaur));
    }

    /// <summary>The proof builds the card from the family's definition and compares it with exactly what the line prints.</summary>
    private sealed class Padded(Func<LineReading, IEnumerable<AbilityDef>> abilities) : StaticBonusProof
    {
        protected override IEnumerable<AbilityDef> Abilities(LineReading node) => abilities(node);
    }

    private static IEnumerable<AbilityDef> Printed(LineReading node) => new StaticBonusFamily().Define(node)!;

    /// <summary>The same reading with one more keyword the line does not print.</summary>
    private static LineReading WithAnotherKeyword(LineReading node)
    {
        var parts = StaticBonusFamily.Parse(node.Parameters)!;
        var extra = parts.Keywords.Contains("Flying", StringComparer.OrdinalIgnoreCase) ? "reach" : "flying";
        // The paired frame accepts two protections. Substitute an unprinted marker to keep the altered frame buildable.
        if (!parts.Protections.IsDefaultOrEmpty && parts.Change is { } pt)
            return node with { Parameters = $"equipped {StaticBonusFamily.Signed(pt.Power)}/{StaticBonusFamily.Signed(pt.Toughness)} {extra}" };
        return node with { Parameters = parts.Keywords.IsEmpty ? $"{node.Parameters} {extra}" : $"{node.Parameters}|{extra}" };
    }

    private static IEnumerable<AbilityDef> WithExtraGrant(LineReading node)
    {
        var parts = StaticBonusFamily.Parse(node.Parameters)!;
        // A line with a "can't" clause takes no keyword: the keyword goes into the part of its size.
        if (parts.Restriction is not null)
        {
            var printed = Printed(node).ToArray();
            var sized = ((AbilityDef.Static)printed[0]).Effect;
            return [new AbilityDef.Static(ContinuousEffectDef.Of(sized.Affects,
                sized.Parts[0], new LayerPart.Abilities(AbilityChange.AddKeywords("Flying")))), .. printed.Skip(1)];
        }
        if (parts.AttachmentPrinted is not null)
            return Printed(node).Append(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,
                new LayerPart.Abilities(AbilityChange.AddKeywords("Flying")))));
        if (!parts.IsGroup) return new StaticBonusFamily().Define(WithAnotherKeyword(node))!;
        var ability = Printed(node).Single();
        if (ability is GroupBonusWithConditionalKeywordsDef guarded)
        {
            var addedKeyword = guarded.Keywords.Any(keyword => keyword.Name == "Flying") ? "Reach" : "Flying";
            return [guarded with { Keywords = new Seq<AbilityDef.Keyword>(guarded.Keywords.Append(new(addedKeyword))) }];
        }
        var current = (AbilityDef.Static)ability;
        // No effect both reads abilities and changes them (CR 613.8): a group held to a keyword gets a change instead.
        if (parts.Group is { } any && any.Filter.ToString()!.Contains("WithKeyword", StringComparison.Ordinal))
            return Printed(node).Append(
                new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo, new LayerPart.PtModify(PtFormula.Of(1, 0)))));
        if (parts.Group is not null && !parts.Keywords.IsEmpty && parts.Change is not null)
        {
            var more = parts.Keywords.Contains("flying") ? "reach" : "flying";
            var changed = current.Effect.Parts.Select(part => part is LayerPart.Abilities { Change: AbilityChange.AddAbilities grant }
                ? new LayerPart.Abilities(AbilityChange.Add(grant.Added.Append(new AbilityDef.Keyword(more)).ToArray()))
                : part).ToArray();
            return [new AbilityDef.Static(ContinuousEffectDef.Of(current.Effect.Affects, changed))];
        }
        if (parts.GroupSubtype is not null || parts.Change is not null)
            return [new AbilityDef.Static(ContinuousEffectDef.Of(current.Effect.Affects,
                current.Effect.Parts[0], new LayerPart.Abilities(AbilityChange.AddKeywords("Flying"))))];
        var extra = parts.Keywords[0] == "flying" ? "Reach" : "Flying";
        var stated = (LayerPart.Abilities)current.Effect.Parts[0];
        var added = ((AbilityChange.AddAbilities)stated.Change).Added;
        return [new AbilityDef.Static(ContinuousEffectDef.Of(current.Effect.Affects,
            new LayerPart.Abilities(AbilityChange.Add(added.Append(new AbilityDef.Keyword(extra)).ToArray()))))];
    }

    private static object[] Extra(string name, Func<LineReading, IEnumerable<AbilityDef>> abilities) => [name, abilities];

    public static IEnumerable<object[]> ExtraAbilities() =>
    [
        Extra("a second static change", node => Printed(node).Append(
            new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo, new LayerPart.PtModify(PtFormula.Of(1, 0)))))),
        Extra("a keyword the card has itself", node => Printed(node).Append(new AbilityDef.Keyword("Flying"))),
        Extra("a keyword more in the part", WithExtraGrant),
        Extra("a static ability that gives a keyword to the creature", node => Printed(node).Append(
            new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo, new LayerPart.Abilities(AbilityChange.AddKeywords("Flying")))))),
    ];

    /// <summary>
    /// Three reviews of family proofs found an unprinted extra ability on the built card that survived every game test.
    /// This proof compares the built card with exactly the printed line, so each extra ability fails the baseline of every
    /// reading, whichever partition it is in.
    /// </summary>
    [Theory]
    [MemberData(nameof(ExtraAbilities))]
    public async Task TheBaseline_RejectsAnAbilityTheLineDoesNotPrint_ForEveryReading(
        string extra, Func<LineReading, IEnumerable<AbilityDef>> abilities)
    {
        var proof = new Padded(abilities);
        var runner = ProofRunner.For(proof);
        var readings = ProofRunner.For(Proof()).Cases.Cast<LineReading>().ToList();
        readings.Should().NotBeEmpty();
        foreach (var reading in readings)
        {
            var failure = await Record.ExceptionAsync(() => runner.Baseline(reading));
            failure.Should().BeAssignableTo<Xunit.Sdk.XunitException>(
                "the game for {0} must reject {1} with an assertion", reading.Parameters, extra);
        }
        output.WriteLine($"{extra}: rejected for each of {readings.Count} readings");
    }
}
