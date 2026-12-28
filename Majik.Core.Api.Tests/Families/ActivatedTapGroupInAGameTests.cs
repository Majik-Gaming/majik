using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(ActivatedTapGroupFamily.FamilyName)]
public sealed class ActivatedTapGroupInAGameTests
{
    private const string FamilyId = "line." + ActivatedTapGroupFamily.FamilyName;
    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(ActivatedTapGroupFamily.FamilyName);
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => FamilyCards.IsRow(card);
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayCard(name, 2));
    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EachPrintedActivationAtTwoAndFourSeats(string name)
    {
        await PlayCard(name, 2);
        await PlayCard(name, 4);
    }

    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = "group")]
    public async Task ReadingsAndLineRemoval()
    {
        Assert.Empty(await FamilyAudit.RegisteredReadings(FamilyId));
        Assert.Empty(await FamilyAudit.RegisteredLineRemovals(FamilyId));
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "group")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "group")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "group")]
    public async Task AnActivationKeepsItsControllerAndTargetsWhenItsSourceLeaves()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = game.Place(game.Bob, "Dawnglare Invoker", ZoneType.Hand);
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "2W");
        Assert.True(await game.CastAsync(game.Bob, source));
        await game.ResolveAsync();
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var bear = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Bob, "8");
        Assert.True(await game.ActivateAsync(game.Bob, ability, game.Carol));
        using (game.Game.EnterScope())
        {
            ((Permanent)source).ChangeController(game.Alice);
            game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Graveyard, game.Bob);
        }
        await game.ResolveAsync();
        Assert.True(bear.IsTapped);
        Assert.False(other.IsTapped);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "group")]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = "group")]
    public async Task CopyResolvesOnceAndUntapReplacementRemainsASeparateEvent()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Dawnglare Invoker");
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        bear.Counters.Add(Majik.Core.Counters.CounterType.Stun);
        game.AddMana(game.Alice, "8");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>()), game.Bob));
        OntoTheStack.CopyActivation(game.Services.Stack, (StackActivation)game.Services.Stack.Top!, game.Alice, game.Services.EventBus);
        var taps = game.Record<Majik.Core.Domain.DomainEvents.PermanentTappedEvent>();
        await game.ResolveAsync();

        Assert.Same(bear, Assert.Single(taps).Permanent);
        Assert.Equal(1, bear.Counters.Count(Majik.Core.Counters.CounterType.Stun));
        Assert.False(Majik.Core.Primitives.Fx.Untap(bear));
        Assert.True(bear.IsTapped);
        Assert.Equal(0, bear.Counters.Count(Majik.Core.Counters.CounterType.Stun));
    }

    private static async Task PlayCard(string name, int seats)
    {
        foreach (var line in Family.LinesOf(name))
        {
            using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
            var source = game.Place(game.Alice, name);
            var frame = Assert.IsType<ActivatedAbilityDef>(Assert.Single(Family.Define(line.Reading)!.Value));
            var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(), a => a.Definition == frame);
            var words = Family.TryRender(line.Reading)!;
            var board = TapGroupBoard.Place(game);
            var instruction = words[(words.IndexOf(": ", StringComparison.Ordinal) + 2)..].TrimEnd('.');
            var expected = board.Select(p => TapGroupBoard.Picks(instruction, p, (Permanent)source, game.Alice, game.Bob)).ToArray();
            game.AddMana(game.Alice, KeywordLines.Mana(Assert.IsType<CostDef.Mana>(Assert.Single(frame.Costs)).Cost));
            Assert.True(await game.ActivateAsync(game.Alice, ability, frame.Targets.Count == 0 ? [] : [game.Bob]));
            await game.ResolveAsync();
            Assert.Equal(expected, board.Select(p => p.IsTapped));
        }
    }
}

public sealed class ActivatedTapGroupProof : WholeLineProof<ActivatedTapGroupFamily>
{
    private const string Fixture = "Tap Group Fixture";
    public override string PartitionOf(LineReading node) => Family.PartitionOf(node);
    protected override CardEntity Host(LineReading node) => new() { Name = Fixture, TypeLine = "Artifact" };

    public override void Arrange(LineReading node, Scene scene)
    {
        var words = Family.TryRender(node)!;
        var instruction = words[(words.IndexOf(": ", StringComparison.Ordinal) + 2)..].TrimEnd('.');
        var board = TapGroupBoard.Place(scene.Game);
        scene.Facts["tap group board"] = board;
        scene.Facts["expected taps"] = board.Select(p => TapGroupBoard.Picks(instruction, p, null, scene.You, scene.Game.Bob)).ToArray();
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        if (omitLine) return;
        var frame = Assert.IsType<ActivatedAbilityDef>(Assert.Single(Family.Define(node)!.Value));
        var definition = CardDefinition.Artifact(Fixture, "{0}").WithAbility(frame).Build();
        var source = scene.Game.Place(scene.You, DefinitionBuild.Build(definition, scene.You));
        scene.Game.AddMana(scene.You, KeywordLines.Mana(Assert.IsType<CostDef.Mana>(Assert.Single(frame.Costs)).Cost));
        Assert.True(await scene.Game.ActivateAsync(scene.You, Assert.Single(source.Abilities.OfType<ActivatedAbility>()),
            frame.Targets.Count == 0 ? [] : [scene.Game.Bob]));
        await scene.Game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        Assert.Equal((bool[])scene.Facts["expected taps"]!, ((Permanent[])scene.Facts["tap group board"]!).Select(p => p.IsTapped));

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = node.Parameters.Replace(": Tap ", ": Destroy ", StringComparison.Ordinal) };
        yield return node with { Parameters = node.Parameters.Replace(": Tap ", ": Tap only ", StringComparison.Ordinal) };
    }
}
