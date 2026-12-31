using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Majik.Core.Api.Tests.WholeCards.OwnCardRows("the text of an ability on the stack")]
public sealed class CapturedEventAmountInAGameTests
{
    internal const string Counters = "put that many +1/+1 counters on this creature";

    [Theory]
    [InlineData("When this creature enters")]
    [InlineData("Whenever you discard a card")]
    [InlineData("Whenever any player discards one or more cards")]
    [InlineData("Whenever this creature attacks")]
    public void SourceCountersNeedAnEventWithAnAmount(string head) =>
        Assert.Null(TriggerProductGame.TryFrame(head, Counters));

    [Fact]
    public async Task CombatDamageToAPlayerSuppliesSourceCounters()
    {
        const string head = "Whenever this creature deals combat damage to a player";
        using var game = new TestGame();
        var frame = TriggerProductGame.Frame(head, Counters);
        var fixture = CardDefinition.Creature("Fixture Source", "", 5, 8).WithAbility(frame).Build();
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(fixture, game.Alice));

        DamageFunnel.Deal(game.Bob, 5, source, combat: true);
        await game.ResolveAsync();

        Assert.Equal(5, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public void ADiscardCountCannotBeUsedOnAGainOrTheReverse()
    {
        var discard = TriggerProductGame.Frame(PlayerDiscardsEventGame.YouDiscard, Counters);
        var gain = TriggerProductGame.Frame(LifeGainEventGame.OpponentHead, Counters);
        Assert.False(TriggerProductGame.Allowed(new TriggeredAbilityDef(discard.When, gain.Effect)));
        Assert.False(TriggerProductGame.Allowed(new TriggeredAbilityDef(gain.When, discard.Effect)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyActualOpponentGainsPutCountersOnKavu(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var kavu = (Permanent)game.Place(game.Alice, "Kavu Predator");
        var lockout = game.Place(game.Alice, "Rampaging Ferocidon");
        var gains = game.Record<LifeChangedEvent>();
        LifeGainEventGame.Gain(game, game.Bob, 4);
        Assert.Empty(gains);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        game.Leave(lockout, ZoneType.Exile);
        game.Place(game.Bob, "Boon Reflection");
        LifeGainEventGame.Gain(game, game.Alice, 7);
        LifeGainEventGame.Gain(game, game.Bob, 0);
        using (game.Game.EnterScope()) Fx.LoseLife(game.Bob, 1);
        LifeGainEventGame.Gain(game, game.Bob, 3);
        var last = game.Players.Last();
        LifeGainEventGame.Gain(game, last, 1);

        var amounts = seats == 4 ? new int?[] { 6, 1 } : new int?[] { 6, 2 };
        Assert.Equal(amounts, game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>()
            .Where(firing => firing.Source == kavu).Select(firing => firing.TriggeringAmount));
        Assert.Equal([game.Bob, last], game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>()
            .Where(firing => firing.Source == kavu).Select(firing => firing.TriggeringPlayer));
        await game.ResolveAsync();
        Assert.Equal(seats == 4 ? 7 : 8, kavu.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task AnyPlayerDiscardKeepsEachSeatSeparateInOneBatch()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var frame = TriggerProductGame.Frame(PlayerDiscardsEventGame.AnyoneDiscards, Counters);
        var definition = CardDefinition.Creature("Discard Witness", "", 1, 4).WithAbility(frame).Build();
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
        var first = game.Place(game.Alice, "Plains", ZoneType.Hand);
        var second = game.Place(game.Alice, "Island", ZoneType.Hand);
        var third = game.Place(game.Players[^1], "Mountain", ZoneType.Hand);
        using (game.Game.EnterScope()) Assert.Equal(3, DiscardChoice.Together([first, second, third]));

        var firings = game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>().ToArray();
        Assert.Collection(firings,
            firing => { Assert.Same(game.Alice, firing.TriggeringPlayer); Assert.Equal(2, firing.TriggeringAmount); },
            firing => { Assert.Same(game.Players[^1], firing.TriggeringPlayer); Assert.Equal(1, firing.TriggeringAmount); });
        await game.ResolveAsync();
        Assert.Equal(3, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task DiscardsCausedByAnInstructionCanTriggerTheSameAbilityAgain()
    {
        using var game = new TestGame();
        var frame = TriggerProductGame.Frame(PlayerDiscardsEventGame.AnyoneDiscards, "that player discards a card");
        var definition = CardDefinition.Creature("Discard Witness", "", 1, 4).WithAbility(frame).Build();
        var source = game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
        var first = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var second = game.Place(game.Bob, "Island", ZoneType.Hand);
        var third = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        game.Script(game.Bob).QueueFromHand(second);
        game.Script(game.Bob).QueueFromHand(third);

        var events = game.Record<TriggeredAbilityTriggeredEvent>();
        using (game.Game.EnterScope()) Assert.Equal(1, DiscardChoice.Together([first]));
        await game.ResolveAsync();

        Assert.Equal(0, game.Bob.Zones.Hand.Count);
        Assert.Equal(3, events.Count(e => e.Ability.Source == source));
    }

    [Fact]
    public async Task AnAllysGainDoesNotTriggerKavu()
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 1).Add(1, 2).Add(2, 1).Add(3, 2);
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        var kavu = (Permanent)game.Place(game.Alice, "Kavu Predator");
        LifeGainEventGame.Gain(game, game.Carol, 5);
        LifeGainEventGame.Gain(game, game.Players[^1], 3);
        await game.ResolveAsync();
        Assert.Equal(3, kavu.Counters.Count(CounterType.PlusOnePlusOne));
    }

    /// <summary>CR 102.3: a teammate's discard is no opponent's.</summary>
    [Fact]
    public async Task AnAllysDiscardIsNotAnOpponents()
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 1).Add(1, 2).Add(2, 1).Add(3, 2);
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        var frame = TriggerProductGame.Frame(PlayerDiscardsEventGame.OpponentDiscards, Counters);
        var witness = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Discard Witness", "", 1, 4).WithAbility(frame).Build(), game.Alice));
        PlayerDiscardsEventGame.Discard(game, game.Carol, 5);
        PlayerDiscardsEventGame.Discard(game, game.Alice, 4);
        PlayerDiscardsEventGame.Discard(game, game.Players[^1], 3);
        await game.ResolveAsync();
        Assert.Equal(3, witness.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SunbondOffersOnlyCreatures(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var aura = (Permanent)game.Place(game.Alice, "Sunbond", ZoneType.Hand);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Forest");
        game.Place(game.Bob, "Glorious Anthem");
        game.Place(game.Alice, "Mind Stone");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "3W");
        game.Script(game.Alice).OtherTargets = request =>
        {
            Assert.Equal(host, Assert.Single(request.LegalCandidates));
            return [host];
        };
        Assert.True(await game.CastAsync(game.Alice, aura));
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SunbondsGiftUsesTheBearerAndSurvivesTheAuraLeaving(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var aura = (Permanent)game.Place(game.Alice, "Sunbond");
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        LifeGainEventGame.Gain(game, game.Bob, 1);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        using (game.Game.EnterScope()) aura.AttachTo(host);

        LifeGainEventGame.Gain(game, game.Alice, 5);
        LifeGainEventGame.Gain(game, game.Bob, 0);
        using (game.Game.EnterScope()) Fx.LoseLife(game.Bob, 1);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        LifeGainEventGame.Gain(game, game.Bob, 2);
        LifeGainEventGame.Gain(game, game.Bob, 3);
        var firings = game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>().ToArray();
        Assert.Equal(new int?[] { 2, 3 }, firings.Select(firing => firing.TriggeringAmount));
        Assert.All(firings, firing =>
        {
            Assert.Same(game.Bob, firing.Controller);
            Assert.Same(host, firing.Source);
        });

        game.Leave(aura, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(5, host.Counters.Count(CounterType.PlusOnePlusOne));
        LifeGainEventGame.Gain(game, game.Bob, 7);
        await game.ResolveAsync();
        Assert.Equal(5, host.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoDiscardAmountsFollowTheirFiringsIntoTheFork(bool stacked)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        var mako = (Permanent)game.Place(game.Alice, "Marauding Mako");
        PlayerDiscardsEventGame.Discard(game, game.Alice, 2);
        PlayerDiscardsEventGame.Discard(game, game.Alice, 1);
        if (stacked)
            Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context()));

        var fork = SandboxGame.From(game.Players, new GameRandom(70),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        var copied = (Permanent)fork.State.CardMap[mako.InstanceId];
        var amounts = fork.Game.Services.Stack.GetAll().Concat(fork.Game.Services.Triggers.WaitingOrDelayed)
            .OfType<TriggeredAbility>().Select(firing => firing.TriggeringAmount).Order().ToArray();
        Assert.Equal(new int?[] { 1, 2 }, amounts);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        Assert.Equal(3, copied.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, mako.Counters.Count(CounterType.PlusOnePlusOne));
        await game.ResolveAsync();
        Assert.Equal(3, mako.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoWaitingDiscardBatchesKeepTheirOwnAmounts(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var frame = TriggerProductGame.Frame(PlayerDiscardsEventGame.YouDiscard, Counters);
        var definition = CardDefinition.Creature("Discard Witness", "", 1, 4).WithAbility(frame).Build();
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
        var first = game.Place(game.Alice, "Plains", ZoneType.Hand);
        var second = game.Place(game.Alice, "Island", ZoneType.Hand);
        var third = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Hand);

        var placements = new List<int>();
        game.Services.EventBus.Subscribe<CounterAddedEvent>(e => placements.Add(e.Amount));
        using (game.Game.EnterScope())
        {
            Assert.Equal(2, DiscardChoice.Together([first, second]));
            Assert.Equal(1, DiscardChoice.Together([third]));
        }

        Assert.Equal(new int?[] { 2, 1 }, game.Services.Triggers.QueuedSince(0)
            .OfType<TriggeredAbility>().Select(ability => ability.TriggeringAmount));
        game.Script(game.Alice).QueueTriggerOrder(waiting => waiting.OrderByDescending(ability =>
            ((TriggeredAbility)ability).TriggeringAmount).ToArray());
        await game.ResolveAsync();

        Assert.Equal(new[] { 1, 2 }, placements);
        Assert.Equal(3, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, game.Alice.Zones.Hand.Count);
    }

    /// <summary>CR 113.3c, 608.2h: while the ability waits, both players read what it does with its number.</summary>
    [Theory]
    [InlineData("Marauding Mako", "you discard one or more cards, " + Counters)]
    [InlineData("Scrounging Skyray", "you discard one or more cards, " + Counters)]
    [InlineData("Cryptcaller Chariot", "you discard one or more cards, create that many tapped 2/2 black Zombie creature tokens")]
    [InlineData("Kavu Predator", "an opponent gains life, " + Counters)]
    [InlineData("Sunbond", "you gain life, " + Counters)]
    public void AWaitingAbilitySaysWhatItDoesWithItsNumber(string name, string text)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, name);
        if (name == "Sunbond")
        {
            var aura = source;
            source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            using (game.Game.EnterScope()) aura.AttachTo(source);
        }
        PlayerDiscardsEventGame.Discard(game, game.Alice, 1);
        LifeGainEventGame.Gain(game, game.Alice, 1);
        LifeGainEventGame.Gain(game, game.Bob, 1);

        var firing = Assert.Single(game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>());
        Assert.All(game.Players, viewer =>
            Assert.Equal($"{source.Name}: {text}", Majik.Core.Api.StateSnapshotter.StackRulesText(firing, viewer)));
    }

    /// <summary>CR 109.5, 113.7a, 122.1: the player who controls the enchanted creature puts the counters, whoever controls
    /// the Aura. Vorinclex doubles what its controller puts and halves what an opponent puts.</summary>
    [Theory]
    [InlineData(true, 10)]
    [InlineData(false, 2)]
    public async Task TheCreaturesControllerPutsSunbondsCounters(bool vorinclexIsTheirs, int expected)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Sunbond");
        using (game.Game.EnterScope()) aura.AttachTo(host);
        game.Place(vorinclexIsTheirs ? game.Bob : game.Alice, "Vorinclex, Monstrous Raider");

        LifeGainEventGame.Gain(game, game.Bob, 5);
        await game.ResolveAsync();

        Assert.Equal(expected, host.Counters.Count(CounterType.PlusOnePlusOne));
    }

    /// <summary>CR 113.7a, 400.7, 603.3a: with two abilities waiting, one Aura moves and the creature changes its controller.
    /// Both still put their counters on the creature that had them; a creature that came back is another object.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoSunbondsKeepTheirCreatureWhileAuraAndControllerChange(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Bob, "Hill Giant");
        var moves = (Permanent)game.Place(game.Alice, "Sunbond");
        var stays = (Permanent)game.Place(game.Alice, "Sunbond");
        using (game.Game.EnterScope())
        {
            moves.AttachTo(host);
            stays.AttachTo(host);
        }
        LifeGainEventGame.Gain(game, game.Bob, 3);
        using (game.Game.EnterScope())
        {
            moves.AttachTo(other);
            game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.Gain(host, game.Alice));
        }
        await game.ResolveAsync();
        Assert.Equal((6, 0), (Grown(host), Grown(other)));

        LifeGainEventGame.Gain(game, game.Bob, 2);
        LifeGainEventGame.Gain(game, game.Alice, 1);
        await game.ResolveAsync();
        Assert.Equal((7, 2), (Grown(host), Grown(other)));

        LifeGainEventGame.Gain(game, game.Alice, 4);
        game.Leave(host, ZoneType.Hand);
        game.Enter(game.Bob, host);
        await game.ResolveAsync();
        Assert.Equal(0, Grown(host));

        static int Grown(Permanent creature) => creature.Counters.Count(CounterType.PlusOnePlusOne);
    }

    /// <summary>CR 603.2c, 701.9a: one instruction empties hands of different sizes at once. Each player who lost a card is
    /// one event with their own number, and a player with no cards is none.</summary>
    [Fact]
    public async Task EachPlayerDiscardsThree_CountsEachHandOnItsOwn()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var frame = TriggerProductGame.Frame(PlayerDiscardsEventGame.AnyoneDiscards, Counters);
        var witness = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Discard Witness", "", 1, 4).WithAbility(frame).Build(), game.Alice));
        var mako = (Permanent)game.Place(game.Alice, "Marauding Mako");
        var skyray = (Permanent)game.Place(game.Bob, "Scrounging Skyray");
        var skeins = game.Place(game.Alice, "Delirium Skeins", ZoneType.Hand);
        foreach (var (seat, cards) in new[] { (game.Alice, 4), (game.Bob, 2), (game.Carol, 1) })
            for (var i = 0; i < cards; i++) game.Place(seat, "Forest", ZoneType.Hand);
        var amounts = new List<int?>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability.Source == witness) amounts.Add(((TriggeredAbility)e.Ability).TriggeringAmount);
        });
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2B");

        Assert.True(await game.CastAsync(game.Alice, skeins));
        await game.ResolveAsync();

        Assert.Equal(new int?[] { 1, 2, 3 }, amounts.Order());
        Assert.Equal(3, mako.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, skyray.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
