using FluentAssertions;
using Majik.Core.Primitives;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Whenever [permanent] dies" asks the permanent as it last existed on the battlefield (CR 603.10a): each of its
/// characteristics is changed by an effect that ends as it leaves, so the card in the graveyard would give the other
/// answer.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class WatchedDeathLastKnownInAGameTests
{
    private const string Bear = "Grizzly Bears";
    private const string Wake = "Moonlit Wake"; // Whenever a creature dies, you gain 1 life.
    private const string Flayer = "Sultai Flayer"; // Whenever a creature you control with toughness 4 or greater dies, you gain 4 life.
    private const string Mob = "Unruly Mob"; // Whenever another creature you control dies

    private static Permanent Put(TestGame game, Player owner, string name) => (Permanent)game.Place(owner, name);

    private static int FiringsOf(TestGame game, params Permanent[] dead)
    {
        var before = game.Services.Triggers.PendingCount;
        DiesDrawProof.Kill(game, dead);
        return game.Services.Triggers.PendingCount - before;
    }

    [Fact]
    public void AnAnimatedLandOrArtifactDiesAsACreatureAndAPermanentThatStoppedBeingOneDoesNot()
    {
        using var game = new TestGame();
        Put(game, game.Alice, Wake);
        var (land, ring, bear) = (Put(game, game.Alice, "Forest"), Put(game, game.Bob, "Sol Ring"), Put(game, game.Bob, Bear));
        foreach (var animated in new[] { land, ring })
        {
            game.Services.Effects.Register(TypeEffects.Animation(animated, []));
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(animated, 1, 1));
        }
        game.Services.Effects.Register(TypeEffects.NotACreature(bear));

        FiringsOf(game, bear).Should().Be(0);
        FiringsOf(game, land).Should().Be(1);
        FiringsOf(game, ring).Should().Be(1);
    }

    [Fact]
    public void ToughnessIsTheOneItHadAndANoncreatureHasNone()
    {
        using var game = new TestGame();
        Put(game, game.Alice, Flayer);
        var (grown, shrunk, printed) = (Put(game, game.Alice, Bear), Put(game, game.Alice, "Wall of Stone"), Put(game, game.Alice, "Wall of Stone"));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(grown, 0, 2));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(shrunk, 0, -5));
        game.Services.Effects.Register(TypeEffects.NotACreature(printed));

        FiringsOf(game, grown).Should().Be(1);
        FiringsOf(game, shrunk).Should().Be(0);
        FiringsOf(game, printed).Should().Be(0, "a noncreature permanent has no toughness (CR 208.3)");
    }

    // CR 704.5f, 704.5g: the state-based action that kills it sees the same creature the ability does.
    [Fact]
    public async Task DamageLeavesToughnessAloneAndZeroToughnessIsNotFour()
    {
        using var game = new TestGame();
        Put(game, game.Alice, Flayer);
        var (damaged, withered) = (Put(game, game.Alice, "Wall of Stone"), Put(game, game.Alice, "Wall of Stone"));
        damaged.MarkDamage(8);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(withered, 0, -8));
        await game.ResolveAsync();
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        (damaged.Zone, withered.Zone).Should().Be((ZoneType.Graveyard, ZoneType.Graveyard));
        game.Alice.LifeTotal.Should().Be(24);
    }

    [Fact]
    public async Task TheCountersAreThoseItHad()
    {
        using var game = new TestGame();
        Put(game, game.Alice, "Laid to Rest");
        var (countered, plain, charged, theirs) = (Put(game, game.Alice, Bear), Put(game, game.Alice, Bear), Put(game, game.Alice, Bear), Put(game, game.Bob, Bear));
        countered.Counters.Add(CounterType.PlusOnePlusOne, 2);
        charged.Counters.Add(CounterType.Charge, 1);
        theirs.Counters.Add(CounterType.PlusOnePlusOne, 1);

        FiringsOf(game, countered, plain, charged, theirs).Should().Be(1, "one trigger, whatever the number of counters");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);
    }

    // CR 603.10a, 704.8: these watchers see the counter and the controller before the check.
    [Theory]
    [InlineData(2, "Alharu, Solemn Ritualist")]
    [InlineData(4, "Alharu, Solemn Ritualist")]
    [InlineData(2, "Laid to Rest")]
    [InlineData(4, "Laid to Rest")]
    [InlineData(2, "Meltstrider Eulogist")]
    [InlineData(4, "Meltstrider Eulogist")]
    [InlineData(2, "Skyclave Shadowcat")]
    [InlineData(4, "Skyclave Shadowcat")]
    public async Task TheCountersAreThoseItHadBeforeCancellation(int seats, string name)
    {
        CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(new TestSeat(Deck: ["Forest"]), carol: seat, dave: seat);
        game.SetTurn(game.Bob);
        var watcher = Put(game, game.Alice, name);
        var stolen = Put(game, game.Bob, Bear);
        stolen.ChangeController(game.Alice);
        CountersService.Add(stolen, CounterType.PlusOnePlusOne);
        CountersService.Add(stolen, CounterType.MinusOneMinusOne);
        Fx.DealDamage(stolen, 2);
        var hand = game.Alice.Zones.Hand.CardsView.Count;
        var moves = game.Record<Majik.Core.Events.CardMovedEvent>();

        await game.ResolveAsync();

        var death = moves.Single(move => move.Card == stolen && move.ToZone == ZoneType.Graveyard);
        death.LkiController.Should().Be(game.Alice);
        death.LastKnown!.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        death.LastKnown.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(1);
        if (name == "Alharu, Solemn Ritualist")
            game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Should().ContainSingle(p =>
                p.IsToken && p.HasSubtype(CardSubtype.Spirit));
        else if (name == "Laid to Rest")
            game.Alice.LifeTotal.Should().Be(22);
        else
            game.Alice.Zones.Hand.CardsView.Count.Should().Be(hand + 1);
        watcher.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 707.2, 708.2: a copy has the copied types, and a face-down creature no creature type.
    [Fact]
    public void ACopyAndAFaceDownCreatureDieAsWhatTheyWere()
    {
        using var game = new TestGame();
        Put(game, game.Alice, "Village Cannibals"); // Whenever another Human creature dies
        var human = Put(game, game.Bob, "Thraben Inspector");
        var (copyOfHuman, humanAsBear, hidden) = (Put(game, game.Bob, Bear), Put(game, game.Bob, "Thraben Inspector"), Put(game, game.Bob, "Thraben Inspector"));
        CopyEffects.RegisterCopy(game.Services.Effects, copyOfHuman, human);
        CopyEffects.RegisterCopy(game.Services.Effects, humanAsBear, Put(game, game.Alice, Bear));
        hidden.MarkFaceDown();

        FiringsOf(game, copyOfHuman).Should().Be(1);
        FiringsOf(game, humanAsBear).Should().Be(0);
        FiringsOf(game, hidden).Should().Be(0);
        FiringsOf(game, human).Should().Be(1);
    }

    [Fact]
    public void APermanentThatBecameACopyOfAWatcherWatchesAndAFaceDownWatcherDoesNot()
    {
        using var game = new TestGame();
        var (watcher, copy) = (Put(game, game.Bob, "Lumberknot"), Put(game, game.Alice, Bear));
        CopyEffects.RegisterCopy(game.Services.Effects, copy, watcher);
        FiringsOf(game, Put(game, game.Bob, Bear)).Should().Be(2);
        watcher.MarkFaceDown();
        FiringsOf(game, Put(game, game.Bob, Bear)).Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWatcherThatLosesItsAbilitiesSeesOnlyTheDeathsBefore(bool getsThemBack)
    {
        using var game = new TestGame();
        var mob = Put(game, game.Alice, Mob);
        FiringsOf(game, Put(game, game.Alice, Bear)).Should().Be(1);
        var loss = AbilityEffects.LoseAll(mob);
        game.Services.Effects.Register(loss);
        FiringsOf(game, Put(game, game.Alice, Bear)).Should().Be(0);
        if (getsThemBack) game.Services.Effects.Unregister(loss);
        FiringsOf(game, Put(game, game.Alice, Bear)).Should().Be(getsThemBack ? 1 : 0);
    }

    // CR 109.5, 603.3a: "you" is the player who controls the watcher as the creature dies, not its owner.
    [Theory]
    [InlineData(Mob, true)]
    [InlineData("Malakir Cullblade", false)] // Whenever a creature an opponent controls dies
    public void YouIsTheStolenWatchersController(string name, bool watchesItsControllers)
    {
        using var game = new TestGame();
        var watcher = Put(game, game.Alice, name);
        game.Services.Effects.Register(ControlEffects.Gain(watcher, game.Bob));
        FiringsOf(game, Put(game, game.Bob, Bear)).Should().Be(watchesItsControllers ? 1 : 0);
        FiringsOf(game, Put(game, game.Alice, Bear)).Should().Be(watchesItsControllers ? 0 : 1);
    }

    // CR 700.4: "dies" is said of any permanent, and the wider nouns name noncreature permanents.
    [Theory]
    [InlineData("Rising Populace", "Jace Beleren", true)]
    [InlineData("Rising Populace", "Sol Ring", false)]
    [InlineData("Rising Populace", Bear, true)]
    [InlineData("Judge Magister Gabranth", "Sol Ring", true)]
    [InlineData("Judge Magister Gabranth", "Jace Beleren", false)]
    [InlineData("Judge Magister Gabranth", "Memnite", true)] // both of the types: still one trigger
    [InlineData("Judge Magister Gabranth", "Forest", false)]
    public async Task ANoncreaturePermanentOfAWiderNounDies(string watcher, string victim, bool named)
    {
        using var game = new TestGame();
        var source = Put(game, game.Alice, watcher);
        var mine = Put(game, game.Alice, victim);
        var theirs = Put(game, game.Bob, victim);
        FiringsOf(game, theirs).Should().Be(0);
        FiringsOf(game, mine).Should().Be(named ? 1 : 0);
        await game.ResolveAsync();
        source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(named ? 1 : 0);
    }

    // CR 903.9a: the commander is put into the graveyard first, so it died, wherever its owner then puts it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACommanderThatGoesToTheCommandZoneFromTheGraveyardDied(bool toCommandZone)
    {
        using var game = new TestGame(new(Commanders: ["Isamaru, Hound of Konda"]), new(Commanders: ["Ragavan, Nimble Pilferer"]), format: GameFormat.Commander);
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Battlefield, game.Alice);
        var life = game.Alice.LifeTotal;
        Put(game, game.Alice, Wake);
        game.Script(game.Alice).OtherOptionalAnswer = () => toCommandZone;

        DiesDrawProof.Kill(game, commander);
        await game.ResolveAsync();

        commander.Zone.Should().Be(toCommandZone ? ZoneType.Command : ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(life + 1);
    }

    // CR 603.2, 603.10a: "this creature or another creature" names the source once, also when it is a creature you control.
    [Fact]
    public void ThisOrAnotherTriggersOnceForEachDeathAndTheSourceNeedNotFitTheNoun()
    {
        using var game = new TestGame();
        Permanent Watcher(CardType type) => (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Watcher", "", 1, 1).WithAbility(new TriggeredAbilityDef(
                new TriggerDef.ObjectLeaves(TriggerPlayer.You, ObjectFilter.Is(type), DepartureEvent.Dies, Another: true,
                    OrSelf: true, PrintedReference: "this creature"),
                new EffectDef.GainLife(new QuantityDef.Fixed(1)))).Build(), game.Alice));

        FiringsOf(game, Watcher(CardType.Creature)).Should().Be(1);
        FiringsOf(game, Watcher(CardType.Artifact)).Should().Be(1);
        FiringsOf(game, Watcher(CardType.Creature), Put(game, game.Alice, Bear), Put(game, game.Bob, Bear)).Should().Be(2);
    }

    // CR 603.3a, 611.3a: a death trigger given to a group belongs to each bearer, which also sees its own granter die beside it.
    [Fact]
    public async Task ADeathTriggerGivenToAGroupIsEachBearersOwn()
    {
        using var game = new TestGame(carol: new());
        var granted = new TriggeredAbilityDef(
            new TriggerDef.ObjectLeaves(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature), DepartureEvent.Dies, Another: true),
            new EffectDef.GainLife(new QuantityDef.Fixed(1)));
        var granter = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(CardDefinition.Creature("Fixture Granter", "", 1, 1)
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(
                Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other),
                [new LayerPart.Abilities(new AbilityChange.AddAbilities([granted]))]))).Build(), game.Alice));
        var mine = Put(game, game.Alice, Bear);
        var (first, second) = (Put(game, game.Bob, Bear), Put(game, game.Bob, Bear));

        FiringsOf(game, first).Should().Be(1);
        await game.ResolveAsync();
        FiringsOf(game, granter, mine, second).Should().Be(1, "the bear saw the granter die, and the granter bears nothing");
        await game.ResolveAsync();
        game.Players.Select(player => player.LifeTotal).Should().Equal(21, 21, 20);
    }

    // CR 603.3b: the active player's go on the stack first, so another player's resolve first.
    [Fact]
    public async Task TheActivePlayersFiringsResolveLast()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Bob);
        foreach (var player in game.Players) Put(game, player, Wake);
        DiesDrawProof.Kill(game, Put(game, game.Alice, Bear), Put(game, game.Carol, Bear));
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Bob);

        // From the bottom: Bob, Carol, Alice.
        var order = game.Services.Stack.GetAll().Select(entry => entry.Controller).ToList();
        if (ReferenceEquals(order[0], game.Alice)) order.Reverse();
        order.Should().Equal(game.Bob, game.Bob, game.Carol, game.Carol, game.Alice, game.Alice);
        await game.ResolveAsync();
        game.Players.Select(player => player.LifeTotal).Should().Equal(22, 22, 22);
    }
}
