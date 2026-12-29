using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.BushidoLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class RampageProof : WholeLineProof<RampageKeywordFamily>
{
    private const string Bearer = "Rampage bearer";
    private static readonly CardEntity Creature = new() { Name = Bearer, TypeLine = "Creature" };

    protected override CardEntity Host(LineReading node) => Creature;

    public override void Arrange(LineReading node, Scene scene) =>
        scene.Facts["printed rampage values"] = RampageProofTests.PrintedValues(Family.TryRender(node)!).ToArray();

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var builder = CardDefinition.Creature(Bearer, "{0}", 0, 30);
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value) builder.WithAbility(ability);
        var attacker = scene.Game.Place(scene.You, (Permanent)DefinitionBuild.Build(builder, scene.You));
        attacker.ClearSummoningSickness();
        scene.Facts["rampage result"] = await RampageProofTests.Fight(scene.Game, attacker);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        ((RampageProofTests.Result)scene.Facts["rampage result"]!).Check((int[])scene.Facts["printed rampage values"]!, 3);

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = node.Parameters + ";1" };
        var value = int.Parse(node.Parameters, CultureInfo.InvariantCulture);
        yield return node with { Parameters = (value + 1).ToString(CultureInfo.InvariantCulture) };
    }
}

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(RampageKeywordFamily))]
[PlaysFamily("rampage")]
public sealed class RampageProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.rampage";
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("rampage");

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static TheoryData<string> Cards() => Family.Cards();
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Plays(name, Variant.Plain));

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in new RampageProof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task Baseline_EveryPrintedValue(string values) =>
        ProofRunner.For(new RampageProof()).Baseline(new LineReading("rampage", values));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EachCardGetsItsPrintedBonus(string name) => Plays(name, Variant.Plain);

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, "Frost Giant", "Rampage 2")]
    public Task PrintedRampageUsesItsValue() => Plays("Frost Giant", Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task DefendingSeat() => Sweep(Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy() => Sweep(Variant.Copy);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public async Task RampageCountsTheBlockersThatAreStillThere(int remaining)
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame();
        var attacker = Table.Of(game).Put("Frost Giant");
        (await Fight(game, attacker, remaining)).Check([2], remaining);
    }

    private Task Sweep(Variant cell) => new RampageProof().Sweep("", cell, Plays, output);

    private static async Task Plays(string name, Variant variant)
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame(variant);
        var attacker = Table.Of(game).Put(name);
        CombatKeywordLinesInAGameTests.CombatSubject.AnswerOtherLines(game, attacker);
        var values = Family.LinesOf(name).SelectMany(line => PrintedValues(line.Text)).ToArray();
        values.Should().NotBeEmpty();
        (await Fight(game, attacker)).Check(values, 3);
    }

    internal static IEnumerable<int> PrintedValues(string text) => LineText.Bare(text).Split(", ")
        .Select(p => int.Parse(p.AsSpan("Rampage ".Length), CultureInfo.InvariantCulture));

    internal static async Task<Result> Fight(TestGame game, Permanent attacker, int remaining = 3)
    {
        var table = Table.Of(game);
        var blockers = Enumerable.Range(0, 3).Select(_ => Body(game, table.Foe)).ToArray();
        if (CombatAbilities.HasFlying(attacker))
            foreach (var blocker in blockers) game.Services.Effects.Register(AbilityEffects.Grant(blocker, "Reach"));
        if (remaining != blockers.Length)
            game.Script(table.You).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
            {
                foreach (var leaves in blockers.Skip(remaining)) ScenarioKit.Leave(game, leaves);
                return PriorityAction.Pass;
            });

        var start = Stats(attacker);
        var values = new List<int?>();
        var resolved = new List<(int Power, int Toughness)>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility { KeywordName: "Rampage" } trigger)
                values.Add(trigger.KeywordValue);
        });
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility { KeywordName: "Rampage" })
                resolved.Add(Stats(attacker));
        });
        var fought = await CombatKeywordLinesInAGameTests.Fight(game, table.You, [attacker],
            blockers.Select(b => (b, attacker)).ToArray());
        fought.Refused.Should().BeEmpty();
        fought.Blocks.Should().HaveCount(3);
        return new Result(start, values, resolved, Stats(attacker));
    }

    internal sealed record Result((int Power, int Toughness) Start, List<int?> Values,
        List<(int Power, int Toughness)> Resolved, (int, int) Final)
    {
        internal void Check(int[] printed, int remaining)
        {
            Values.Should().Equal(printed.Select(value => (int?)value));
            Resolved.Should().HaveCount(printed.Length);
            var bonus = printed.Sum() * Math.Max(0, remaining - 1);
            Resolved[^1].Should().Be((Start.Power + bonus, Start.Toughness + bonus));
            Final.Should().Be(Start);
        }
    }
}
