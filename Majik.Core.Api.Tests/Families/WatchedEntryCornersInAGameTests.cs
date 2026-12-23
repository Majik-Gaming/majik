using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The corners of "Whenever [permanent] enters" (CR 603.2, 603.2c, 603.3a, 603.6a, 603.10) on the watched events,
/// on real cards and on a hand-built frame for the "one or more" form.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class WatchedEntryCornersInAGameTests(ITestOutputHelper output)
{
    private const string Champion = "Champion of the Perished"; // another Zombie you control enters: a +1/+1 counter
    private const string Weaver = "Reckless Fireweaver"; // an artifact you control enters: 1 damage to each opponent
    private const string Knight = "Corpse Knight"; // another creature you control enters: each opponent loses 1 life
    private const string Zombie = "Walking Corpse";
    private const string Bear = "Grizzly Bears";
    private const string Ring = "Sol Ring";

    private static TestGame Seats(int seats = 2) => new(
        bob: new(), carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);

    private static Permanent Put(TestGame game, Player owner, string name) => (Permanent)game.Place(owner, name);

    private static Permanent Enter(TestGame game, Player by, string name) => (Permanent)game.Enter(by, name);

    private static int Waiting(TestGame game) => game.Services.Triggers.PendingCount;

    private static int Counters(Permanent card) => card.Counters.Count(CounterType.PlusOnePlusOne);

    private static int[] Life(IEnumerable<Player> players) => [.. players.Select(player => player.LifeTotal)];

    private static ICard InHand(TestGame game, Player owner, string name) => game.Place(owner, name, ZoneType.Hand);

    private static void Together(TestGame game, params (ICard Card, Player By)[] entering)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. entering.Select(e => new ZoneMove(e.Card, ZoneType.Battlefield, e.By))]);
    }

    private static Permanent Copy(TestGame game, Permanent original, Player by)
    {
        using var scope = game.Game.EnterScope();
        return TokenFactory.CreateCopies(original, by, 1, game.Services.Zones).Single();
    }

    private static Permanent Listener(TestGame game, Player owner, ObjectFilter what, bool oneOrMore = false) =>
        (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Watcher", "")
            .WithAbility(new TriggeredAbilityDef(
                new TriggerDef.ObjectEnters(TriggerPlayer.You, what, OneOrMore: oneOrMore),
                new EffectDef.GainLife(new QuantityDef.Fixed(1)))).Build(), owner));

    // CR 603.2: "another" leaves out the source and nothing else.
    [Fact]
    public async Task TheSourcesOwnEntryIsNotAnothers()
    {
        using var game = Seats();
        var first = Enter(game, game.Alice, Champion);
        Waiting(game).Should().Be(0);
        var second = Enter(game, game.Alice, Champion);
        await game.ResolveAsync();
        (Counters(first), Counters(second)).Should().Be((1, 0));
    }

    // CR 603.6a: what enters at the same time as the source is seen by it.
    [Fact]
    public async Task ASourceEnteringWithOthersSeesEachOfThem()
    {
        using var game = Seats();
        var champions = new[] { InHand(game, game.Alice, Champion), InHand(game, game.Alice, Champion) };
        var zombie = InHand(game, game.Alice, Zombie);
        Together(game, (champions[0], game.Alice), (champions[1], game.Alice), (zombie, game.Alice));
        Waiting(game).Should().Be(4);
        await game.ResolveAsync();
        champions.Select(card => Counters((Permanent)card)).Should().Equal(2, 2);
    }

    // CR 603.2c: one trigger for what enters together, again for the next entry, whichever order the batch lists it in.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneOrMoreFiresOnceForABatchThatHoldsAny(bool theOtherSeatFirst)
    {
        using var game = Seats();
        Listener(game, game.Alice, ObjectFilter.Is(CardType.Creature), oneOrMore: true);
        (ICard, Player)[] batch =
        [
            (InHand(game, game.Alice, Bear), game.Alice), (InHand(game, game.Alice, Bear), game.Alice),
            (InHand(game, game.Alice, Ring), game.Alice), (InHand(game, game.Bob, Bear), game.Bob),
        ];
        Together(game, theOtherSeatFirst ? [.. batch.Reverse()] : batch);
        Waiting(game).Should().Be(1);
        await game.ResolveAsync();
        Enter(game, game.Alice, Bear);
        Waiting(game).Should().Be(1);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);
        Together(game, (InHand(game, game.Bob, Bear), game.Bob), (InHand(game, game.Alice, Ring), game.Alice));
        Waiting(game).Should().Be(0);
    }

    // CR 603.2: the controller it enters under, not its owner.
    [Fact]
    public async Task ACardAnotherPlayerOwnsEnteringUnderYourControlIsYours()
    {
        using var game = Seats();
        var champion = Put(game, game.Alice, Champion);
        var theirs = InHand(game, game.Bob, Zombie);
        Together(game, (theirs, game.Alice));
        await game.ResolveAsync();
        Counters(champion).Should().Be(1);
        var mine = InHand(game, game.Alice, Zombie);
        Together(game, (mine, game.Bob));
        Waiting(game).Should().Be(0);
    }

    // CR 111.1, 707.2: a token and a copy enter like any other permanent, and a copy of the source watches for itself.
    [Fact]
    public async Task ATokenCopyOfTheSourceIsAnotherAndWatches()
    {
        using var game = Seats();
        var champion = Put(game, game.Alice, Champion);
        var copy = Copy(game, champion, game.Alice);
        Waiting(game).Should().Be(1, "the copy is another Zombie to the original, not to itself");
        await game.ResolveAsync();
        Enter(game, game.Alice, Zombie);
        Waiting(game).Should().Be(2);
        await game.ResolveAsync();
        (Counters(champion), Counters(copy)).Should().Be((2, 1));
    }

    // CR 603.10: an entry is judged as the permanent is on the battlefield, continuous effects and all.
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void APowerAnAnthemGivesIsThePowerItEntersWith(bool anthem, int firings)
    {
        using var game = Seats();
        Listener(game, game.Alice, ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(3));
        if (anthem) Put(game, game.Alice, "Glorious Anthem");
        Enter(game, game.Alice, Bear);
        Waiting(game).Should().Be(firings);
    }

    // CR 603.10: an entry does not look back, so a source that leaves in the same move sees nothing enter.
    [Fact]
    public void ASourceLeavingAsAnotherEntersDoesNotSeeIt()
    {
        using var game = Seats();
        var champion = Put(game, game.Alice, Champion);
        var zombie = InHand(game, game.Alice, Zombie);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([new ZoneMove(champion, ZoneType.Graveyard, game.Alice),
                new ZoneMove(zombie, ZoneType.Battlefield, game.Alice)]);
        Waiting(game).Should().Be(0);
    }

    // CR 603.6b, 707.2: a Clone is the Zombie it copies as it enters, and then watches for itself.
    [Fact]
    public async Task ACloneEntersAsTheZombieItCopies()
    {
        using var game = Seats();
        var champion = Put(game, game.Alice, Champion);
        game.Script(game.Alice).QueueFromPile(champion);
        game.Script(game.Alice).QueueYesNo(true);
        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        await game.ResolveAsync();
        (Counters(champion), Counters(clone)).Should().Be((1, 0));
        Enter(game, game.Alice, Zombie);
        await game.ResolveAsync();
        (Counters(champion), Counters(clone)).Should().Be((2, 1));
    }

    // CR 603.6d: the counters a creature enters with are part of the power it enters with.
    [Fact]
    public async Task CountersItEntersWithAreInItsPower()
    {
        using var game = Seats();
        var wrangler = Put(game, game.Alice, "Kronch Wrangler"); // power 4 or greater
        await game.EnterAsync(game.Alice, "Triskelion"); // 1/1 with three +1/+1 counters
        await game.ResolveAsync();
        Counters(wrangler).Should().Be(1);
    }

    // CR 708.2a: face down it is a creature with no subtype.
    [Fact]
    public void AFaceDownEntryIsACreatureAndNoZombie()
    {
        using var game = Seats();
        Put(game, game.Alice, Champion);
        Listener(game, game.Alice, ObjectFilter.Is(CardType.Creature));
        var card = InHand(game, game.Alice, Zombie);
        using (game.Game.EnterScope()) ManifestEffect.ManifestCard(game.Alice, card, game.Services.Zones);
        Waiting(game).Should().Be(1);
    }

    // CR 603.6a: a permanent that only changes controller has not entered.
    [Fact]
    public void AStolenZombieDidNotEnter()
    {
        using var game = Seats();
        Put(game, game.Alice, Champion);
        var theirs = Put(game, game.Bob, Zombie);
        game.Services.Effects.Register(ControlEffects.Gain(theirs, game.Alice));
        game.CheckStateBasedActions();
        Waiting(game).Should().Be(0);
    }

    [Fact]
    public async Task AnAbilityTorporOrbStopsDoesNotTrigger()
    {
        using var game = Seats();
        // By hand: the pool's Torpor Orb wires nothing (majik#5310).
        game.Enter(game.Bob, Majik.Core.CardData.Factories.TorporOrbFactory.Create(game.Bob, game.Services.Triggers, game.Services.EventBus));
        var champion = Put(game, game.Alice, Champion);
        Enter(game, game.Alice, Zombie);
        Waiting(game).Should().Be(0);
        await game.ResolveAsync();
        Counters(champion).Should().Be(0);
    }

    // CR 603.3: what became of the permanent that entered changes nothing; a source that left deals its damage as it was.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFiringResolvesWhateverLeftBeforeIt(bool theSourceLeaves)
    {
        using var game = Seats();
        var weaver = Put(game, game.Alice, Weaver);
        var ring = Enter(game, game.Alice, Ring);
        game.Leave(theSourceLeaves ? weaver : ring, ZoneType.Exile);
        await game.ResolveAsync();
        Life(game.Players).Should().Equal(20, 19);
    }

    [Fact]
    public async Task ACounterForASourceThatLeftIsNotPut()
    {
        using var game = Seats();
        var champion = Put(game, game.Alice, Champion);
        Enter(game, game.Alice, Zombie);
        game.Leave(champion, ZoneType.Exile);
        await game.ResolveAsync();
        Counters(champion).Should().Be(0);
        game.Services.Stack.Count.Should().Be(0);
    }

    // CR 603.3a: the firing is the controller's the source had when the permanent entered.
    [Fact]
    public async Task ASourceStolenWithAFiringOnTheStackLeavesThatFiringWhereItWas()
    {
        using var game = Seats();
        var knight = Put(game, game.Alice, Knight);
        Enter(game, game.Alice, Bear);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Services.Effects.Register(ControlEffects.Gain(knight, game.Bob));
        Enter(game, game.Bob, Bear);
        await game.ResolveAsync();
        Life(game.Players).Should().Equal(19, 19);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task EachSeatsListenerHurtsEveryOpponentOfItsOwn(int seats)
    {
        using var game = Seats(seats);
        foreach (var seat in game.Players) Put(game, seat, Knight);
        Together(game, [.. game.Players.Select(seat => (InHand(game, seat, Bear), seat))]);
        Waiting(game).Should().Be(seats);
        await game.ResolveAsync();
        Life(game.Players).Should().AllBeEquivalentTo(20 - (seats - 1));
    }

    // CR 800.4a.
    [Fact]
    public async Task APlayerWhoConcedesTakesTheirFiringAndNotTheOthers()
    {
        using var game = Seats(4);
        game.SetTurn(game.Alice);
        Put(game, game.Alice, Weaver);
        Put(game, game.Carol, Weaver);
        Together(game, (InHand(game, game.Alice, Ring), game.Alice), (InHand(game, game.Carol, Ring), game.Carol));
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        game.CheckStateBasedActions();
        await game.ResolveAsync();
        (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Players[3].LifeTotal).Should().Be((20, 19, 19));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ACopyOfTheGameCarriesTheFiring(int seats)
    {
        using var game = Seats(seats);
        Put(game, game.Alice, Weaver);
        Enter(game, game.Alice, Ring);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: game.Services.Stack, liveTurnState: game.Services.TurnState, cardRepo: EmbeddedCardRepository.Shared);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);

        fork.State.Players.Select(p => p.LifeTotal).Should().Equal([20, .. Enumerable.Repeat(19, seats - 1)]);
        Life(game.Players).Should().AllBeEquivalentTo(20);
    }

    // Plan section 6: N entries and L listeners are N x L filter tests. The bytes are printed; the firings are asserted.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void FortyTokensAreAskedOnceForEachOfSixtyWatchers(int seats)
    {
        using var game = Seats(seats);
        for (var i = 0; i < 60; i++) Put(game, game.Players[i % seats], Knight);
        var original = Put(game, game.Alice, Bear);
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        using (game.Game.EnterScope()) TokenFactory.CreateCopies(original, game.Alice, 40, game.Services.Zones);
        output.WriteLine($"{seats} seats: {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KiB");
        Waiting(game).Should().Be(40 * (60 / seats));
    }
}
