using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Exile and return as a spell instruction, at once or at the next end step: what is exiled comes back as a new object
/// (CR 400.7), a delayed return waits for the next end step (CR 603.7a, 603.7b), and only what is still the exiled
/// card comes back (CR 603.7c).
/// </summary>
[OwnCardRows("the rules a returned card is judged by: controller, counters, Auras, faces, tokens, commanders and leaving players")]
public sealed class ExileReturnInAGameTests
{
    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name, ZoneType.Battlefield);
        card.ClearSummoningSickness();
        return card;
    }

    private static async Task<Card> Cast(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        var spell = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, mana);
        if (targets.Length > 0) game.Script(caster).QueueTargets(targets);
        (await game.CastAsync(caster, spell)).Should().BeTrue($"{name} is cast");
        await game.ResolveAsync();
        return spell;
    }

    [Fact]
    public async Task MomentaryBlink_ReturnsTheCreatureAsANewObjectWithoutItsCounterAndAura()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var bear = Put(game, alice, "Elvish Visionary");
        var aura = (Permanent)game.Place(alice, "Holy Strength", ZoneType.Hand);
        game.AddMana(alice, "W");
        (await game.CastAsync(alice, aura, bear)).Should().BeTrue();
        await game.ResolveAsync();
        using (game.Game.EnterScope()) CountersService.Add(bear, CounterType.PlusOnePlusOne, 1);
        var library = game.Place(alice, "Forest", ZoneType.Library);
        var before = bear.Ref;

        await Cast(game, alice, "Momentary Blink", "1W", bear);

        bear.Zone.Should().Be(ZoneType.Battlefield, "the creature returns (CR 400.7)");
        bear.Ref.Should().NotBe(before, "it is a new object");
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        aura.Zone.Should().Be(ZoneType.Graveyard, "the Aura fell off the object that left (CR 704.5m)");
        library.Zone.Should().Be(ZoneType.Hand, "its enters ability triggered again");
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    [Fact]
    public async Task TemporalTribulation_CastInTheEndStep_ReturnsBothAtTheNextTurnsEndStep()
    {
        using var game = new TestGame(alice: new(), bob: new(Deck: ["Forest", "Forest"]));
        var alice = game.Alice;
        var first = Put(game, alice, "Grizzly Bears");
        var second = Put(game, alice, "Mind Stone");
        await game.BeginStepAsync(StepStateType.End);

        await Cast(game, alice, "Temporal Tribulation", "2U", first, second);
        first.Zone.Should().Be(ZoneType.Exile);
        second.Zone.Should().Be(ZoneType.Exile);

        await game.RunTurnAsync(game.Bob);

        first.Zone.Should().Be(ZoneType.Battlefield, "the next end step is the next turn's (CR 603.7a)");
        second.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static Permanent[] Named(Player player, string name) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.Name == name).ToArray();

    // CR 111.7: an exiled token ceases to exist; the card exiled with it still returns.
    [Theory]
    [InlineData("Displace")]
    [InlineData("Eerie Interlude")]
    public async Task AnExiledTokenNeverReturns_AndTheCardExiledWithItDoes(string name)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        await Cast(game, alice, "Raise the Alarm", "1W");
        var tokens = alice.Zones.Battlefield.CardsView.OfType<Permanent>().ToArray();
        var bear = Put(game, alice, "Grizzly Bears");

        await Cast(game, alice, name, "2WU", tokens[0], bear);
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        alice.Zones.Battlefield.CardsView.Should().BeEquivalentTo(new ICard[] { bear, tokens[1] });
        alice.Zones.Exile.CardsView.Should().BeEmpty();
    }

    // CR 603.6a, 603.3b: the two enter at once, so each sees the other enter.
    [Fact]
    public async Task TwoReturnedAtOnce_SeeEachOtherEnter()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var first = Put(game, alice, "Soul Warden");
        var second = Put(game, alice, "Soul Warden");

        await Cast(game, alice, "Displace", "2U", first, second);

        alice.LifeTotal.Should().Be(22);
    }

    // CR 608.2b: an illegal target is left alone; with none legal the spell does not resolve and nothing is delayed.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task IllegalTargetsAreLeftAlone(int gone)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var first = Put(game, alice, "Grizzly Bears");
        var second = Put(game, alice, "Hill Giant");
        var spell = game.Place(alice, "Temporal Tribulation", ZoneType.Hand);
        game.AddMana(alice, "2U");
        game.Script(alice).QueueTargets([first, second]);
        (await game.CastAsync(alice, spell)).Should().BeTrue();
        game.Leave(first, ZoneType.Graveyard);
        if (gone == 2) game.Leave(second, ZoneType.Graveyard);
        await game.ResolveAsync();

        second.Zone.Should().Be(gone == 2 ? ZoneType.Graveyard : ZoneType.Exile);
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        first.Zone.Should().Be(ZoneType.Graveyard);
        second.Zone.Should().Be(gone == 2 ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    // CR 110.2a: "your control" keeps a stolen creature; "its owner's control" gives it back.
    [Theory]
    [InlineData("Cloudshift", true)]
    [InlineData("Momentary Blink", false)]
    public async Task AStolenCreatureReturnsUnderTheControlTheSpellNames(string name, bool mine)
    {
        using var game = new TestGame();
        var creature = Families.ScenarioKit.Steal(game, game.Bob, game.Alice, "Grizzly Bears");

        await Cast(game, game.Alice, name, "1W", creature);

        creature.Zone.Should().Be(ZoneType.Battlefield);
        creature.Controller.Should().BeSameAs(mine ? game.Alice : game.Bob);
    }

    // CR 603.7c: a card that left exile, and even came back to it, is not the exiled object.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACardThatLeftExileBeforeTheEndStepDoesNotReturn(bool backInExile)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Alice, "Grizzly Bears");
        await Cast(game, game.Alice, "Turn to Mist", "1W", creature);
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(creature, ZoneType.Exile, ZoneType.Graveyard);
            if (backInExile) game.Services.Zones.MoveCard(creature, ZoneType.Graveyard, ZoneType.Exile);
        }

        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        creature.Zone.Should().Be(backInExile ? ZoneType.Exile : ZoneType.Graveyard);
    }

    // CR 614.1c, 122.6: the counter is on the permanent as it enters, so a 0/0 lives and a replacement applies once.
    [Fact]
    public async Task TheCounterIsThereAsThePermanentEnters()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var ooze = Put(game, alice, "Endless One");
        using (game.Game.EnterScope()) CountersService.Add(ooze, CounterType.PlusOnePlusOne, 3);
        Put(game, alice, "Hardened Scales");

        await Cast(game, alice, "Planar Incision", "1U", ooze);

        ooze.Zone.Should().Be(ZoneType.Battlefield);
        ooze.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
    }

    // CR 303.4f: with a host still there the returned Aura is attached as it enters, without targeting.
    [Fact]
    public async Task AReturnedAuraIsAttachedAgain()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var bear = Put(game, alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(alice, "Holy Strength", ZoneType.Hand);
        game.AddMana(alice, "W");
        (await game.CastAsync(alice, aura, bear)).Should().BeTrue();
        await game.ResolveAsync();
        var before = aura.Ref;

        await Cast(game, alice, "Flicker of Fate", "1W", aura);

        aura.Zone.Should().Be(ZoneType.Battlefield);
        aura.Ref.Should().NotBe(before);
        aura.AttachedTo.Should().BeSameAs(bear);
    }

    // CR 303.4f, 303.4g: a returned Aura's owner chooses what it enchants; with nothing to enchant it stays in exile.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAuraReturnedLaterTakesAHost_OrStaysInExile(bool host)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var bear = Put(game, alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(alice, "Holy Strength", ZoneType.Hand);
        game.AddMana(alice, "W");
        (await game.CastAsync(alice, aura, bear)).Should().BeTrue();
        await game.ResolveAsync();
        var stone = Put(game, alice, "Mind Stone");

        await Cast(game, alice, "Temporal Tribulation", "2U", aura, stone);
        game.Leave(bear, ZoneType.Graveyard);
        var other = host ? Put(game, game.Bob, "Hill Giant") : null;
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        stone.Zone.Should().Be(ZoneType.Battlefield);
        aura.Zone.Should().Be(host ? ZoneType.Battlefield : ZoneType.Exile);
        if (host) aura.AttachedTo.Should().BeSameAs(other);
    }

    // CR 712.14: it returns with its front face up. CR 712.14b: an instant front face cannot be put there at all.
    [Theory]
    [InlineData("Momentary Blink", "Delver of Secrets // Insectile Aberration", ZoneType.Battlefield)]
    [InlineData("Turn to Mist", "Delver of Secrets // Insectile Aberration", ZoneType.Battlefield)]
    public async Task ATransformedCreatureReturnsFrontFaceUp(string name, string creature, ZoneType ends)
    {
        using var game = new TestGame();
        var delver = Put(game, game.Alice, creature);
        using (game.Game.EnterScope()) delver.MdfcState!.Transform();

        await Cast(game, game.Alice, name, "1W", delver);
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        delver.Zone.Should().Be(ends);
        delver.MdfcState!.IsBackFace.Should().BeFalse();
    }

    // CR 708.9, 701.34: a face-down permanent is exiled face up and returns as the card it is.
    [Fact]
    public async Task AFaceDownCreatureReturnsFaceUp()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var card = game.Place(alice, "Hill Giant", ZoneType.Library);
        Permanent hidden;
        using (game.Game.EnterScope())
        {
            alice.Zones.Library.RemoveCard(card);
            hidden = Majik.Core.Effects.ManifestEffect.ManifestCard(alice, card, game.Services.Zones);
        }

        await Cast(game, alice, "Momentary Blink", "1W", hidden);

        Named(alice, "Hill Giant").Should().ContainSingle();
    }

    // CR 800.4d, 800.4a: with the delayed ability's controller gone nothing returns; with an owner gone theirs is gone.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlayerWhoLeavesBeforeTheEndStep(bool controllerLeaves)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest"]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var alice = game.Alice;
        var mine = Put(game, alice, "Grizzly Bears");
        var theirs = Put(game, game.Bob, "Hill Giant");
        await Cast(game, alice, "Turn to Mist", "1W", mine);
        await Cast(game, alice, "Turn to Mist", "1W", theirs);

        var concession = game.Game.ConcedeWhenNextChecked(controllerLeaves ? alice : game.Bob);
        game.CheckStateBasedActions();
        await concession.WaitAsync(HangGuard.Bound);
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        if (controllerLeaves) theirs.Zone.Should().Be(ZoneType.Exile);
        else
        {
            mine.Zone.Should().Be(ZoneType.Battlefield);
            game.Bob.Zones.Battlefield.CardsView.Should().BeEmpty();
        }
    }

    // CR 903.9a: returned at once it is back before the state-based question; returned later its owner may take it first.
    [Theory]
    [InlineData("Momentary Blink", null)]
    [InlineData("Turn to Mist", true)]
    [InlineData("Turn to Mist", false)]
    public async Task ACommander(string name, bool? toCommandZone)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray(), Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, format: GameFormat.Commander);
        var alice = game.Alice;
        var commander = (Permanent)game.CommandersOf(alice)[0];
        game.Place(alice, commander);
        if (toCommandZone is { } answer) game.Script(alice).QueueYesNo(answer);

        await Cast(game, alice, name, "1W", commander);
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        commander.Zone.Should().Be(toCommandZone == true ? ZoneType.Command : ZoneType.Battlefield);
    }

    // CR 601.2c: "up to one" with none chosen exiles nothing and leaves nothing waiting; the damage is still dealt.
    [Fact]
    public async Task ExplosiveGetaway_WithNoTargetOnlyDealsItsDamage()
    {
        using var game = new TestGame();
        var bear = Put(game, game.Bob, "Grizzly Bears");

        game.Script(game.Alice).QueueTargets([]);
        await Cast(game, game.Alice, "Explosive Getaway", "3RW");

        bear.Zone.Should().Be(ZoneType.Graveyard);
        await game.BeginStepAsync(StepStateType.End);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    // CR 712.14b: a modal card returns by its front face, and an instant front cannot be put onto the battlefield.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AModalLandWithAnInstantFrontStaysInExile(bool later)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var card = game.Place(alice, "Malakir Rebirth // Malakir Mire", ZoneType.Hand);
        game.SetTurn(alice);
        (await game.ActAsync(alice, new PriorityAction.CastSpell(card, []) { MdfcBackFace = true })).Should().BeTrue();
        var land = alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single();
        land.Name.Should().Be("Malakir Mire");

        if (later)
        {
            await Cast(game, alice, "Temporal Tribulation", "2U", land, Put(game, alice, "Mind Stone"));
            await game.BeginStepAsync(StepStateType.End);
            await game.ResolveAsync();
        }
        else await Cast(game, alice, "Flicker", "1W", land);

        alice.Zones.Exile.CardsView.Should().ContainSingle();
        alice.Zones.Battlefield.CardsView.Should().NotContain(c => c.Name.Contains("Malakir"));
    }

    // CR 400.7: an effect on the object that left does not apply to the object that returns.
    [Fact]
    public async Task AnUntilEndOfTurnEffectDoesNotFollowTheReturnedCreature()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var bear = Put(game, alice, "Grizzly Bears");
        await Cast(game, alice, "Giant Growth", "G", bear);
        ((Creature)bear).Power.Should().Be(5);

        await Cast(game, alice, "Momentary Blink", "1W", bear);

        ((Creature)bear).Power.Should().Be(2);
    }

    // CR 506.4: the attacker is removed from combat and the returned creature is not attacking.
    [Fact]
    public async Task AFlickeredAttackerIsRemovedFromCombat()
    {
        using var game = new TestGame();
        var bear = Put(game, game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers, turn: 3);
        LiveAttack.Declare(game.Alice, game.Bob, bear);

        await Cast(game, game.Alice, "Momentary Blink", "1W", bear);

        game.Game.Combat!.Attacks.Should().BeEmpty();
    }

    // CR 603.7a: one cast during an end step waits for the following turn's.
    [Theory]
    [InlineData(StepStateType.PreCombatMain)]
    [InlineData(StepStateType.DeclareBlockers)]
    public async Task CastBeforeTheEndStep_ReturnsInThisOne(StepStateType when)
    {
        using var game = new TestGame();
        var bear = Put(game, game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice, when);
        await Cast(game, game.Alice, "Turn to Mist", "1W", bear);

        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        bear.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 603.7: the waiting ability is data, so a fork has its own copy and returns its own card.
    [Fact]
    public async Task AForkWithTheReturnWaiting_ReturnsItsOwnCard()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]), bob: new(Deck: ["Forest", "Forest"]));
        var alice = game.Alice;
        var bear = Put(game, alice, "Grizzly Bears");
        await Cast(game, alice, "Turn to Mist", "1W", bear);

        var fork = SandboxGame.From(game.Players, new GameRandom(2), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var forked = fork.State.PlayerFor(alice);
        using (fork.Driver.Open())
            await fork.ResumeAsync(PhaseStateType.PostCombatMain, forked, turnNumber: 1, maxTurns: 1);

        Named(forked, "Grizzly Bears").Should().ContainSingle();
        bear.Zone.Should().Be(ZoneType.Exile, "the live game has not reached its end step");

        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();
        bear.Zone.Should().Be(ZoneType.Battlefield);
    }
}

