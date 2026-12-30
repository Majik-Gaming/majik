using System.Text.Json;
using System.Text.RegularExpressions;
using Majik.Bot;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;

using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class LifeGainEventGame : TriggerEventGame
{
    internal const string Head = "Whenever you gain life";
    internal const string OpponentHead = "Whenever an opponent gains life";
    internal const int GainSize = 5;

    internal override string Id => "life-gain";
    internal override IReadOnlyList<string> Heads => [Head, OpponentHead];

    internal override bool NamesPlayer(string head) => head == OpponentHead;

    [GeneratedRegex(@"\bgain\b[^.]*\blife\b", RegexOptions.CultureInvariant)]
    private static partial Regex GainInstruction();

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        GainInstruction().IsMatch(words) ? "CR 119.9, 603.2, 104.4b: gaining life again can repeat the trigger." : null;

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var opponent = game.Players.First(player => player != you);
        game.SetTurn(opponent);
        var pending = game.Services.Triggers.PendingCount;
        var recipient = head == Head ? you : opponent;
        Gain(game, recipient == you ? opponent : you, 4);
        Gain(game, recipient, 0);
        using (game.Game.EnterScope()) Fx.LoseLife(recipient, 1);
        Gain(game, recipient, GainSize);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(pending), ability => ability.Source == source));
        Assert.Same(you, firing.Controller);
        Assert.Equal(GainSize, firing.TriggeringAmount);
        if (head == OpponentHead) Assert.Same(opponent, firing.TriggeringPlayer);

        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }

    internal static void Gain(TestGame game, Player player, int amount)
    {
        using var scope = game.Game.EnterScope();
        Fx.GainLife(player, amount);
    }
}

public sealed class LifeGainTriggerRulesTests
{
    private const string Counters = "put two +1/+1 counters on this creature";
    private const string Chapel = "Christine Chapel, Combat Medic";

    private static TestGame New(int seats) => new(alice: new(Deck: ["Forest", "Forest", "Forest", "Forest"]),
        carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    private static Permanent Witness(TestGame game, Player player)
    {
        var frame = TriggerProductGame.Frame(LifeGainEventGame.Head, Counters);
        var definition = CardDefinition.Creature("Life Gain Witness", "", 2, 2).WithAbility(frame).Build();
        return (Permanent)game.Place(player, DefinitionBuild.Build(definition, player));
    }

    private static int Growth(Permanent permanent) => permanent.Counters.Count(CounterType.PlusOnePlusOne);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APositiveGainTriggersOnceForTheController(int seats)
    {
        using var game = New(seats);
        var source = Witness(game, game.Alice);
        await new LifeGainEventGame().Cause(game, game.Alice, source, LifeGainEventGame.Head,
            () => times => Assert.Equal(2 * times, Growth(source)));
    }

    [Theory]
    [InlineData("When you gain life")]
    [InlineData("Whenever you gain life for the first time each turn")]
    [InlineData("Whenever you gain life during your turn")]
    [InlineData("Whenever a player gains life")]
    public void OtherHeadsAreRefused(string head) => Assert.Null(TriggerProductGame.TryFrame(head, Counters));

    [Theory]
    [InlineData("you gain 1 life")]
    [InlineData("put a +1/+1 counter on this creature and you gain 1 life")]
    [InlineData("draw that many cards")]
    public void RefusesRepeatingGainsAndUnrelatedAmounts(string words) =>
        Assert.Null(TriggerProductGame.TryFrame(LifeGainEventGame.Head, words));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SeparateLifelinkSourcesGiveSeparateFirings(int seats)
    {
        using var game = New(seats);
        var source = Witness(game, game.Alice);
        var one = (Creature)game.Place(game.Alice, "Child of Night");
        var two = (Creature)game.Place(game.Alice, "Child of Night");
        var gains = game.Record<LifeChangedEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([
            new AttackerDeclaration(one, game.Bob), new AttackerDeclaration(two, game.Bob),
        ]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(new[] { 2, 2 }, gains.Where(gain => gain.Player == game.Alice)
            .Select(gain => gain.NewLife - gain.PreviousLife));
        Assert.Equal(4, Growth(source));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OneLifelinkSourceHittingTwoBlockersGivesOneFiringAndCannotSaveTheWatcher(int seats)
    {
        using var game = New(seats);
        var source = Witness(game, game.Alice);
        var survives = Witness(game, game.Alice);
        var attacker = (Creature)game.Place(game.Alice, "Child of Night");
        var one = (Creature)game.Place(game.Bob, "Llanowar Elves");
        var two = (Creature)game.Place(game.Bob, "Llanowar Elves");
        var lethal = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var gains = game.Record<LifeChangedEvent>();
        var old = source.Ref;
        // Use a single damage batch so its death and both lifelink hits share the same rules boundary.
        using (game.Game.EnterScope())
        using (DamageFunnel.Simultaneously())
        {
            Fx.DealDamageFrom(attacker, one, 1);
            Fx.DealDamageFrom(attacker, two, 1);
            Fx.DealDamageFrom(lethal, source, 2);
        }
        await game.ResolveAsync();

        var gain = Assert.Single(gains);
        Assert.Equal(2, gain.NewLife - gain.PreviousLife);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(2, Growth(survives));
        game.Enter(game.Alice, source);
        Assert.NotEqual(old, source.Ref);
        Assert.Equal(0, Growth(source));
    }

    // CR 510.2, 702.4b, 702.15b: one combat damage step is one gain for its lifelink source, whatever it hits, and double
    // strike deals damage in two of them.
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task ADoubleStrikerGainsOnceInEachCombatDamageStep(int seats, bool blocked)
    {
        using var game = New(seats);
        var source = Witness(game, game.Alice);
        var opposing = Witness(game, game.Bob);
        var attacker = (Creature)game.Place(game.Alice, "Drogskol Reaver");
        var gains = game.Record<LifeChangedEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
        if (blocked)
        {
            // Both die in the first step, and the attacker stays blocked without a creature to hit (CR 509.1h).
            var one = (Creature)game.Place(game.Bob, "Birds of Paradise");
            var two = (Creature)game.Place(game.Bob, "Birds of Paradise");
            game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(one, attacker), new BlockerDeclaration(two, attacker)]));
            game.Script(game.Alice).QueueCombatDamage(2, 1);
        }

        await game.RunTurnAsync(game.Alice);

        var steps = blocked ? 1 : 2;
        Assert.Equal(Enumerable.Repeat(3, steps), gains.Where(gain => gain.Player == game.Alice)
            .Select(gain => gain.NewLife - gain.PreviousLife));
        Assert.Equal(2 * steps, Growth(source));
        Assert.Equal(0, Growth(opposing));
    }

    // CR 104.4b, 704.5a, 800.4a: the gain and the loss feed each other until no opponent is left.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AGainAndALossThatFeedEachOtherEndWithTheLastOpponent(int seats)
    {
        using var game = New(seats);
        game.Place(game.Alice, "Epicure of Blood");
        game.Place(game.Alice, "Exquisite Blood");

        LifeGainEventGame.Gain(game, game.Alice, 1);
        await game.ResolveAsync();

        Assert.All(game.Players.Skip(1), player => Assert.True(player.HasLost));
        Assert.False(game.Alice.HasLost);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChapelEntersWithFiveNamedLandsAndGainsFiveLifeInOneEvent(int seats)
    {
        using var game = New(seats);
        foreach (var name in new[] { "Forest", "Forest", "Island", "Mountain", "Plains", "Swamp" })
            game.Place(game.Alice, name);
        game.Place(game.Bob, "Soul Warden");
        var gains = game.Record<LifeChangedEvent>();

        var source = (Permanent)game.Enter(game.Alice, Chapel);
        await game.ResolveAsync();

        var own = Assert.Single(gains, gain => gain.Player == game.Alice);
        Assert.Equal(5, own.NewLife - own.PreviousLife);
        Assert.Single(gains, gain => gain.Player == game.Bob);
        Assert.Equal(2, Growth(source));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APreventedGainIsSilentAndAReplacementSetsTheCapturedAmount(int seats)
    {
        using var game = New(seats);
        var source = Witness(game, game.Alice);
        var lockout = game.Place(game.Bob, "Rampaging Ferocidon");
        var gains = game.Record<LifeChangedEvent>();
        LifeGainEventGame.Gain(game, game.Alice, 3);
        Assert.Empty(gains);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        game.Leave(lockout, ZoneType.Exile);

        game.Place(game.Alice, "Boon Reflection");
        LifeGainEventGame.Gain(game, game.Alice, 3);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0)));
        Assert.Equal(6, firing.TriggeringAmount);
        Assert.Equal(26, Assert.Single(gains).NewLife);
        await game.ResolveAsync();
        Assert.Equal(2, Growth(source));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AWaitingFiringDoesNotGrowTheReturnedObject(int seats)
    {
        using var game = New(seats);
        var source = Witness(game, game.Alice);
        LifeGainEventGame.Gain(game, game.Alice, 3);
        var old = source.Ref;
        game.Leave(source, ZoneType.Exile);
        game.Enter(game.Alice, source);
        Assert.NotEqual(old, source.Ref);

        await game.ResolveAsync();

        Assert.Equal(0, Growth(source));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAcceptAnOptionalDrawFromTheLifeGain(bool desktop)
    {
        using var game = New(2);
        var frame = TriggerProductGame.Frame(LifeGainEventGame.Head, "you may draw a card");
        var definition = CardDefinition.Creature("Life Gain Witness", "", 2, 2).WithAbility(frame).Build();
        game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        game.SetAgent(game.Alice, desktop ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
        var draws = game.Record<CardDrawnEvent>();

        LifeGainEventGame.Gain(game, game.Alice, 3);
        await game.ResolveAsync();

        var draw = Assert.Single(draws);
        Assert.Same(game.Alice, draw.Player);
        Assert.Equal("Forest", draw.Card.Name);
    }

    [Fact]
    public async Task ADepartedOpponentDoesNotLoseLifeFromAWaitingFiring()
    {
        using var game = New(4);
        var frame = TriggerProductGame.Frame(LifeGainEventGame.Head, "each opponent loses 1 life");
        var definition = CardDefinition.Creature("Life Gain Witness", "", 2, 2).WithAbility(frame).Build();
        game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));

        LifeGainEventGame.Gain(game, game.Alice, 3);
        _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();

        Assert.True(game.Bob.HasLost);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.All(game.Players.Skip(2), player => Assert.Equal(19, player.LifeTotal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task OneGainProducesOneFiringPerWatcher(int count)
    {
        using var game = New(4);
        var frame = TriggerProductGame.Frame(LifeGainEventGame.Head, Counters);
        var definition = CardDefinition.Creature("Life Gain Witness", "", 2, 2).WithAbility(frame).Build();
        var watchers = Enumerable.Range(0, count)
            .Select(_ => (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice))).ToArray();

        LifeGainEventGame.Gain(game, game.Alice, 5);
        Assert.Equal(count, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        Assert.All(watchers, watcher => Assert.Equal(2, Growth(watcher)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStackedChapelTriggerKeepsItsAmountAndSourceOnReplay(int seats)
    {
        const int seed = 1199;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var facade = table.Facade;
        var nectar = table.In(table.Alice, ZoneType.Hand, "Sacred Nectar");
        GameSnapshot? saved = null;
        ObjectRef? source = null;
        string? fingerprint = null;
        var cast = false;
        await table.RunAsync(prompt =>
        {
            if (saved is null && facade.LiveStack.Top is TriggeredAbility { Source: Card { Name: Chapel } } ability)
            {
                Assert.Equal(4, ability.TriggeringAmount);
                source = ability.SourceObject;
                fingerprint = StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
                saved = facade.SaveSnapshot();
            }
            if (cast || prompt.LegalActions?.CastableCardIds.Contains(nectar.InstanceId) != true) return null;
            cast = true;
            return LiveTable.Cast(nectar);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.Equal(2, Growth((Permanent)table.In(table.Alice, ZoneType.Battlefield, Chapel)));

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var firing = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        Assert.Equal(source, firing.SourceObject);
        Assert.Equal(fingerprint, StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount, includeStackIdentity: true));
        Assert.Equal(4, firing.TriggeringAmount);
        Assert.Same(replay.Alice, firing.Controller);
        Assert.Equal(table.Alice.LifeTotal, replay.Alice.LifeTotal);
        Assert.Equal(0, Growth(Assert.IsAssignableFrom<Permanent>(firing.Source)));

        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Sacred Nectar"], Battlefield: ["Plains", "Plains", Chapel],
                Library: ["Forest", "Forest", "Forest"]);
            var table = seats == 2 ? LiveTable.Create(alice, new()) : LiveTable.Create(alice, new(), new(), new());
            table.KeepOpeningHands = true;
            return table;
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task StarscapeClericPaysForOneOffspringThatAlsoWatchesLifeGain(int seats, bool pay)
    {
        const string name = "Starscape Cleric";
        using var game = New(seats);
        var parent = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Bob, "Soul Warden");
        game.AddMana(game.Alice, "BBBBB");

        await PrintedOffspringInAGameTests.Cast(game, game.Alice, parent, pay);
        Assert.Equal(pay ? 0 : 3, game.Alice.ManaPool.Units.Count());
        await game.ResolveAsync();

        var children = PrintedOffspringInAGameTests.Children(game.Alice, name);
        Assert.Equal(pay ? 1 : 0, children.Length);
        Assert.Equal(pay, parent.WasOffspringPaid);
        Assert.Equal((2, 1), PrintedOffspringInAGameTests.Stats(parent));
        if (pay)
        {
            var child = Assert.Single(children);
            Assert.Equal((1, 1), PrintedOffspringInAGameTests.Stats(child));
            Assert.False(child.WasOffspringPaid);
            Assert.True(child.HasEffectiveKeyword("Flying"));
            Assert.True(child.HasEffectiveKeyword("CantBlock"));
        }

        var listeners = 1 + children.Length;
        Assert.Equal(20 + listeners, game.Bob.LifeTotal);
        Assert.All(game.Players.Skip(2), player => Assert.Equal(20, player.LifeTotal));

        LifeGainEventGame.Gain(game, game.Alice, 4);
        await game.ResolveAsync();

        Assert.Equal(24, game.Alice.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.All(game.Players.Skip(2), player => Assert.Equal(20 - listeners, player.LifeTotal));
    }
}
