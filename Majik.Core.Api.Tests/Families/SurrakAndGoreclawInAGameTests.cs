using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class SurrakAndGoreclawInAGameTests
{
    internal const string CardName = "Surrak and Goreclaw";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = EntryCounterHastePartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EveryReadingGivesTheEntrantItsCounterAndHaste(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;
        internal override Task Play(TestGame game, TriggeredAbilityDef? frame) => Baseline(game, frame);
        internal override Task PlayCard(TestGame game, Table table, string card) =>
            VerifyEntries(game, table.You, table.Foe, table.Put(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("another nontoken", "a nontoken", StringComparison.Ordinal);
            yield return line.Replace("nontoken creature", "creature", StringComparison.Ordinal);
            yield return line.Replace("you control", "an opponent controls", StringComparison.Ordinal);
            yield return line.Replace("a +1/+1 counter", "two +1/+1 counters", StringComparison.Ordinal);
            yield return line.Replace("on it", "on target creature", StringComparison.Ordinal);
            yield return line.Replace("gains haste", "gains trample", StringComparison.Ordinal);
            yield return line.Replace("end of turn", "your next turn", StringComparison.Ordinal);
            yield return line.Replace(". It gains haste until end of turn", "", StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDeckBuiltCardGrantsTrampleAndLetsAnEntrantAttack(int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([CardName], EmbeddedCardRepository.Shared, seats));
        using var game = new TestGame(alice: seats == 2 ? new(Deck: [CardName, "Forest"]) : null,
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new(Deck: [CardName, "Forest"]) : null, playersGame: true);
        var you = seats == 4 ? game.Players[^1] : game.Alice;
        var source = (Permanent)you.Zones.Library.CardsView.Single(card => card.Name == CardName);
        var existing = (Permanent)game.Place(you, "Grizzly Bears");
        var defender = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(you);
        game.Services.Zones.MoveCard(source, ZoneType.Library, ZoneType.Hand);
        game.AddMana(you, "4GG");
        Assert.True(await game.CastAsync(you, source));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.True(you.ManaPool.IsEmpty);
        Assert.Equal((6, 5), StaticBonusProof.Stats(source));
        Assert.True(source.HasEffectiveKeyword("Trample"));
        Assert.True(existing.HasEffectiveKeyword("Trample"));
        Assert.False(defender.HasEffectiveKeyword("Trample"));
        Expect(source, 0, haste: false);
        Expect(existing, 0, haste: false);
        var token = Assert.Single(TokenFactory.CreateCopies(existing, you, zones: game.Services.Zones));
        Assert.True(token.HasEffectiveKeyword("Trample"));
        Expect(token, 0, haste: false);
        Assert.Equal(0, game.Services.Triggers.PendingCount);

        var entrant = (Permanent)game.Enter(you, "Grizzly Bears");
        Assert.True(entrant.HasEffectiveKeyword("Trample"));
        Assert.False(BlockLegality.CanAttack(entrant, out _));
        await game.ResolveAsync();
        Expect(entrant, 1, haste: true);
        Assert.True(BlockLegality.CanAttack(entrant, out _));

        var combat = await KeywordLines.Fight(game, you, game.Bob, [entrant], (defender, entrant));
        Assert.Equal(2, combat.DealtBy(entrant, defender));
        Assert.Equal(1, combat.DealtBy(entrant, game.Bob));
        Expect(entrant, 1, haste: false);
        Assert.True(entrant.HasEffectiveKeyword("Trample"));
    }

    internal static Task Baseline(TestGame game, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Fixture Bear", "", 6, 5);
        if (frame is not null) definition.WithAbility(frame);
        var source = (Permanent)game.Enter(game.Alice, (Card)DefinitionBuild.Build(definition.Build(), game.Alice));
        return VerifyEntries(game, game.Alice, game.Bob, source);
    }

    internal static async Task VerifyEntries(TestGame game, Player you, Player other, Permanent source)
    {
        await game.ResolveAsync();
        var token = TokenFactory.CreateCopies((Permanent)game.Place(other, "Grizzly Bears"), you,
            zones: game.Services.Zones).Single();
        var theirs = (Permanent)game.Enter(other, "Grizzly Bears");
        game.Enter(you, "Forest");
        var yours = (Permanent)game.Enter(you, "Grizzly Bears");

        game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>().Select(trigger => trigger.TriggeringObject?.Object)
            .Should().Equal(yours.Ref);
        await game.ResolveAsync();
        Expect(yours, 1, haste: true);
        Expect(source, 0, haste: false);
        Expect(token, 0, haste: false);
        Expect(theirs, 0, haste: false);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheThirdSeatsSimultaneousEntrantsKeepTheirOwnFiringsAfterControlChanges()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, CardName, ZoneType.Hand);
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        var second = (Permanent)game.Place(game.Carol, "Spined Wurm", ZoneType.Hand);
        var foe = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Services.Zones.MoveCardsTo(
        [
            new(first, ZoneType.Battlefield, game.Carol), new(foe, ZoneType.Battlefield, game.Alice),
            new(source, ZoneType.Battlefield, game.Carol), new(second, ZoneType.Battlefield, game.Carol),
        ]);
        var waiting = game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>().ToArray();
        Assert.Equal(2, waiting.Length);
        Assert.All(waiting, trigger => Assert.Same(game.Carol, trigger.Controller));
        waiting.Select(trigger => trigger.TriggeringObject!.Object).Should().BeEquivalentTo([first.Ref, second.Ref]);
        using (game.Game.EnterScope())
        {
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
            game.Services.Effects.Register(ControlEffects.Gain(first, game.Alice));
        }

        Assert.False(first.HasEffectiveKeyword("Trample"));
        Assert.False(second.HasEffectiveKeyword("Trample"));
        var newControllerEntrant = (Permanent)game.Enter(game.Bob, "Grizzly Bears");
        Assert.True(newControllerEntrant.HasEffectiveKeyword("Trample"));
        var placers = new HashSet<(ObjectRef Creature, Player? Player)>();
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => { placers.Add((intent.Target.Ref, intent.PutBy)); return false; },
            (intent, _) => intent, oneShot: false));
        await game.ResolveAsync();
        placers.Should().BeEquivalentTo([(first.Ref, game.Carol), (second.Ref, game.Carol), (newControllerEntrant.Ref, game.Bob)]);
        Expect(first, 1, haste: true);
        Expect(second, 1, haste: true);
        Expect(newControllerEntrant, 1, haste: true);
        Expect(foe, 0, haste: false);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyGrantsTrampleAndRewardsOnlyItsControllersNontokenEntrants()
    {
        using var game = new TestGame(carol: new());
        var original = (Permanent)game.Place(game.Alice, CardName);
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones));
        var theirs = (Permanent)game.Enter(game.Bob, "Grizzly Bears");
        var entrant = (Permanent)game.Enter(game.Carol, "Grizzly Bears");
        Assert.True(copy.HasEffectiveKeyword("Trample"));
        Assert.True(entrant.HasEffectiveKeyword("Trample"));
        Assert.False(theirs.HasEffectiveKeyword("Trample"));
        var firing = Assert.Single(game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>());
        Assert.Same(copy, firing.Source);
        Assert.Same(game.Carol, firing.Controller);
        await game.ResolveAsync();
        Expect(entrant, 1, haste: true);
        Expect(copy, 0, haste: false);
        Expect(original, 0, haste: false);
        Expect(theirs, 0, haste: false);
    }

    [Theory]
    [InlineData("Doubling Season", 2)]
    [InlineData("Solemnity", 0)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task HasteFollowsTheCounterInstructionEvenWhenPlacementIsPrevented(string replacement, int counters)
    {
        using var game = new TestGame();
        game.Place(game.Alice, CardName);
        await ScenarioKit.PutReplacement(game, game.Alice, replacement);
        var entrant = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        var placements = new List<int>();
        game.Services.EventBus.Subscribe<CounterAddedEvent>(added =>
        {
            if (added.Target != entrant) return;
            Assert.Equal(CounterType.PlusOnePlusOne, added.CounterType);
            Assert.False(entrant.HasEffectiveKeyword("Haste"));
            placements.Add(added.Amount);
        });
        await game.ResolveAsync();

        Expect(entrant, counters, haste: true);
        Assert.Equal(counters == 0 ? [] : new[] { counters }, placements);
    }

    [Fact]
    public async Task AnEntryReplacedWithExileDoesNotFire()
    {
        using var game = new TestGame();
        game.Place(game.Alice, CardName);
        await ScenarioKit.PutReplacement(game, game.Bob, "Containment Priest");
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        Assert.Equal(ZoneType.Exile, entrant.Zone);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Expect(entrant, 0, haste: false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task AWaitingOrStackedFiringCannotBuffTheEntrantsNextIncarnation(bool stacked)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Carol, CardName);
        var survivor = (Permanent)game.Enter(game.Carol, "Spined Wurm");
        var blinking = (Permanent)game.Enter(game.Carol, "Grizzly Bears");
        var firstEntry = blinking.Ref;
        if (stacked)
        {
            using var scope = game.Game.EnterScope();
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        }
        ScenarioKit.Leave(game, source);
        ScenarioKit.Leave(game, blinking, ZoneType.Exile);
        game.Services.Zones.MoveCard(blinking, ZoneType.Exile, ZoneType.Battlefield, game.Carol);
        Assert.NotEqual(firstEntry, blinking.Ref);

        var parent = Fork(game.Game);
        var child = Fork(parent.Game);
        foreach (var fork in new[] { child, parent })
        {
            Assert.True(fork.State.IsComplete);
            var firings = stacked ? fork.Game.Services.Stack.GetAll().OfType<TriggeredAbility>()
                : fork.Game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>();
            firings.Select(firing => firing.TriggeringObject!.Object).Should().BeEquivalentTo([firstEntry, survivor.Ref]);
            using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
            Expect((Permanent)fork.Game.TryGet(survivor.Ref)!, 1, haste: true);
            Expect((Permanent)fork.Game.TryGet(blinking.Ref)!, 0, haste: false);
            Expect(survivor, 0, haste: false);
        }
        await game.ResolveAsync();
        Expect(survivor, 1, haste: true);
        Expect(blinking, 0, haste: false);
        Assert.False(survivor.HasEffectiveKeyword("Trample"));
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            null, game.Services.TurnState, EmbeddedCardRepository.Shared);

    internal static void Expect(Permanent creature, int counters, bool haste)
    {
        Assert.Equal(counters, creature.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(haste, creature.HasEffectiveKeyword("Haste"));
    }
}
