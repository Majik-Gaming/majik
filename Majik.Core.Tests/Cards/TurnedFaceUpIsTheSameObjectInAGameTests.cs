using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Cards;

/// <summary>
/// CR 708.8 — turning a permanent face up (or face down) is no zone change (CR 400.7): it is the same object, so
/// what named it still does. At two and four seats.
/// </summary>
public sealed class TurnedFaceUpIsTheSameObjectInAGameTests
{
    public static TheoryData<string, int> WaysAndSeats() => new()
    {
        { "manifest", 2 }, { "manifest", 4 }, { "manifest dread", 2 }, { "cloak", 2 }, { "cloak", 4 },
    };

    public static TheoryData<int> Seats() => new() { 2, 4 };

    private static TestGame Table(int seats, params string[] deck) => seats == 4
        ? new TestGame(alice: new(Deck: deck), carol: new(), dave: new())
        : new TestGame(alice: new(Deck: deck));

    private static Task<Permanent> FaceDown(TestGame game, string how) => FaceDownStandInTests.FaceDownAsync(game, how);

    private static async Task Cast(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        var card = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, mana);
        (await game.CastAsync(caster, card, targets)).Should()
            .BeTrue($"{name}: {string.Join("; ", game.Script(caster).ActionsReversed)}");
    }

    private static async Task Resolve(TestGame game, string name, string mana, params object[] targets)
    {
        await Cast(game, game.Alice, name, mana, targets);
        await game.ResolveAsync();
    }

    private static async Task TurnUp(TestGame game, Permanent faceDown, string mana, Player? by = null)
    {
        var player = by ?? game.Alice;
        game.AddMana(player, mana);
        (await game.ActAsync(player, new PriorityAction.TurnFaceUp(faceDown))).Should()
            .BeTrue(string.Join("; ", game.Script(player).ActionsReversed));
    }

    [Theory]
    [MemberData(nameof(WaysAndSeats))]
    public async Task WhatWasOnItStaysOnIt(string how, int seats)
    {
        using var game = Table(seats, "Hill Giant", "Mountain");
        var faceDown = await FaceDown(game, how);
        var turned = game.Record<PermanentTurnedFaceUp>();
        await Resolve(game, "Giant Growth", "G", faceDown);
        await Resolve(game, "Rancor", "G", faceDown);
        await Resolve(game, "Shock", "R", faceDown);
        faceDown.Counters.Add(CounterType.PlusOnePlusOne, 1);
        using (game.Game.EnterScope()) faceDown.Tap();
        var creature = (Creature)faceDown;
        var (power, toughness, id, stamped) = (creature.Power, creature.Toughness, faceDown.Ref, faceDown.Timestamp);
        var attached = faceDown.Attachments.Count;
        var seen = SeatCardView.Of(game.Bob, faceDown).Key;
        var mine = SeatCardView.Of(game.Alice, faceDown).Key;

        await TurnUp(game, faceDown, "3R");

        game.Alice.Zones.Battlefield.GetCards().Should().Contain(faceDown);
        faceDown.IsFaceDown.Should().BeFalse();
        faceDown.Name.Should().Be("Hill Giant");
        faceDown.Ref.Should().Be(id, "no zone change (CR 400.7)");
        creature.Power.Should().Be(power + 1, "3/3 in place of 2/2, with the same pump, Aura and counter");
        creature.Toughness.Should().Be(toughness + 1);
        faceDown.MarkedDamage.Should().Be(2);
        faceDown.IsTapped.Should().BeTrue();
        faceDown.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        faceDown.Attachments.Count.Should().Be(attached);
        faceDown.HasSummoningSickness.Should().BeTrue();
        faceDown.Timestamp.Should().BeGreaterThan(stamped, "CR 613.7f");
        faceDown.EffectiveAbilities.OfType<Majik.Core.Abilities.KeywordAbility>()
            .Should().NotContain(a => a.Keyword == "Ward", "cloak's ward is the face-down permanent's");
        SeatCardView.Of(game.Alice, faceDown).Key.Should().Be(mine, "its controller knew the card: the id stays");
        seen.Should().NotBe(faceDown.InstanceId, "no other seat learned the card while it was face down");
        SeatCardView.Of(game.Bob, faceDown).Key.Should().Be(faceDown.InstanceId);
        turned.Should().ContainSingle().Which.FaceDownId.Should().Be(seen, "the event links the two ids");
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task ItsEntersAbilityDoesNotTrigger_AndItsStaticOneAppliesAtOnce(int seats)
    {
        using var game = Table(seats, "Goblin Chieftain", "Mountain");
        var faceDown = await FaceDown(game, "manifest");
        var goblin = (Creature)game.Place(game.Alice, "Raging Goblin");
        goblin.Power.Should().Be(1);

        await TurnUp(game, faceDown, "1RR");

        goblin.Power.Should().Be(2);
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task NoEntersTriggerAsItIsTurnedUp(int seats)
    {
        using var game = Table(seats, "Elvish Visionary", "Mountain", "Forest");
        var faceDown = await FaceDown(game, "manifest");
        var hand = game.Alice.Zones.Hand.GetCards().Count();

        await TurnUp(game, faceDown, "1G");
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().HaveCount(hand);
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task ASpellTargetingIt_IsCheckedAgainForLegality(int seats)
    {
        using var game = Table(seats, "Walking Corpse", "Mountain");
        var faceDown = await FaceDown(game, "manifest");
        var bob = game.Bob;

        await Cast(game, bob, "Doom Blade", "1B", faceDown);
        await TurnUp(game, faceDown, "1B");
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().Should().Contain(faceDown,
            "Doom Blade's target is black now, so it does nothing (CR 608.2b)");
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task ASpellTargetingIt_AndAGrantedAbility_StillFindIt(int seats)
    {
        using var game = Table(seats, "Hill Giant", "Mountain");
        var faceDown = await FaceDown(game, "manifest");
        await Resolve(game, "Supernatural Stamina", "B", faceDown);
        await Cast(game, game.Alice, "Murder", "1BB", faceDown);

        await TurnUp(game, faceDown, "3R");
        await game.ResolveAsync();

        var returned = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.Name == "Hill Giant");
        returned.Should().BeSameAs(faceDown);
        returned.IsTapped.Should().BeTrue("the granted ability returned it tapped");
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task AnAttackerTurnedUp_GoesOnAttacking(int seats)
    {
        using var game = Table(seats, "Hill Giant", "Mountain", "Forest");
        var faceDown = await FaceDown(game, "manifest");
        game.SetTurn(game.Alice, turn: 3);
        faceDown.ClearSummoningSickness();
        var life = game.Bob.LifeTotal;
        var script = game.Script(game.Alice);
        script.QueueAttackers(_ => new CombatPlan([new AttackerDeclaration(faceDown, game.Bob)]));
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.AddMana(game.Alice, "3R");
            return new PriorityAction.TurnFaceUp(faceDown);
        });

        await game.RunTurnAsync(game.Alice, turn: 3);

        faceDown.IsFaceDown.Should().BeFalse();
        game.Bob.LifeTotal.Should().Be(life - 3);
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task ABlockerTurnedUp_GoesOnBlocking(int seats)
    {
        using var game = Table(seats, "Hill Giant", "Mountain", "Forest");
        var faceDown = await FaceDown(game, "manifest");
        var attacker = (Creature)game.Place(game.Bob, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        var life = game.Alice.LifeTotal;
        game.Script(game.Bob).QueueAttackers(_ => new CombatPlan([new AttackerDeclaration(attacker, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new BlockerDeclaration(faceDown, attacker)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.AddMana(game.Alice, "3R");
            return new PriorityAction.TurnFaceUp(faceDown);
        });
        game.Place(game.Bob, "Forest", ZoneType.Library);

        await game.RunTurnAsync(game.Bob, turn: 3);

        faceDown.IsFaceDown.Should().BeFalse();
        attacker.Zone.Should().Be(ZoneType.Graveyard, "the 3/3 blocker dealt it 3");
        faceDown.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.LifeTotal.Should().Be(life);
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task ItKeepsItsNewController(int seats)
    {
        using var game = Table(seats, "Hill Giant", "Mountain");
        var faceDown = await FaceDown(game, "manifest");
        game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.Gain(faceDown, game.Bob));

        await TurnUp(game, faceDown, "3R", by: game.Bob);

        faceDown.Controller.Should().BeSameAs(game.Bob);
        faceDown.Owner.Should().BeSameAs(game.Alice);
        game.Bob.Zones.Battlefield.GetCards().Should().Contain(faceDown);
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task DamageThatIsLethalForTheCard_AndTheLegendRule_ApplyOnceItIsUp(int seats)
    {
        using var game = Table(seats, "Memnite", "Isamaru, Hound of Konda", "Mountain");
        var one = await FaceDown(game, "manifest");
        await Cast(game, game.Bob, "Fiery Temper", "1RR", game.Bob);
        using (game.Game.EnterScope()) ((Creature)one).TakeDamage(1);

        await TurnUp(game, one, "0");
        await game.ResolveAsync();

        one.Zone.Should().Be(ZoneType.Graveyard, "a 1/1 with 1 damage (CR 704.5g)");

        var other = game.Place(game.Alice, "Isamaru, Hound of Konda");
        var two = await FaceDown(game, "manifest");
        await TurnUp(game, two, "W");
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => p.Name == "Isamaru, Hound of Konda")
            .Should().Be(1, "CR 704.5j");
        new[] { other.Zone, two.Zone }.Should().Contain(ZoneType.Graveyard);
    }

    // CR 708.2, 603.10a: dying face down, it has none of its card's abilities.
    [Theory]
    [MemberData(nameof(Seats))]
    public async Task DyingFaceDown_ItsCardsOwnDiesAbilityDoesNotTrigger(int seats)
    {
        using var game = Table(seats, "Doomed Traveler", "Mountain");
        var faceDown = await FaceDown(game, "manifest");
        var died = game.Record<CardMovedEvent>();

        await Resolve(game, "Murder", "1BB", faceDown);
        await game.ResolveAsync();

        faceDown.Zone.Should().Be(ZoneType.Graveyard);
        faceDown.Name.Should().Be("Doomed Traveler");
        game.Alice.Zones.Battlefield.GetCards().Should().NotContain(c => c.Name == "Spirit");
        died.Single(m => m.Card == faceDown && m.ToZone == ZoneType.Graveyard).LeftFaceDown.Should().NotBeNull();
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task PathOfDiscovery_StillHasItsCreature(int seats)
    {
        using var game = Table(seats, "Hill Giant", "Forest");
        game.Place(game.Alice, "Path of Discovery");
        var memnite = game.Place(game.Alice, "Memnite");
        await Cast(game, game.Alice, "Reality Shift", "1U", memnite);
        Permanent? faceDown = null;
        // Turned up with the explore trigger on the stack: after Reality Shift has resolved.
        PriorityAction OnceItIsThere(Majik.Core.Game.GameContext context)
        {
            faceDown = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().SingleOrDefault(p => p.IsFaceDown);
            if (faceDown is null)
            {
                game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, OnceItIsThere);
                return PriorityAction.Pass;
            }

            game.Services.Stack.Count.Should().Be(1, "Path of Discovery's ability waits");
            game.AddMana(game.Alice, "3R");
            return new PriorityAction.TurnFaceUp(faceDown);
        }

        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, OnceItIsThere);

        await game.ResolveAsync();

        faceDown.Should().NotBeNull();
        faceDown!.IsFaceDown.Should().BeFalse();
        (faceDown.Counters.Count(CounterType.PlusOnePlusOne) + game.Alice.Zones.Hand.GetCards().Count(c => c.Name == "Forest"))
            .Should().Be(1, "it explored: a counter, or the land");
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task TurnedFaceDownAndUpAgain_ItIsStillPumped(int seats)
    {
        using var game = Table(seats, "Mountain");
        var giant = (Creature)game.Place(game.Alice, "Hill Giant");
        await Resolve(game, "Giant Growth", "G", giant);
        var (id, key) = (giant.Ref, giant.InstanceId);

        using (game.Game.EnterScope()) giant.MarkFaceDown();
        giant.Power.Should().Be(5);
        giant.Name.Should().Be(ManifestedCreature.FaceDownName);
        giant.ManaCostValue.TotalValue.Should().Be(0);
        giant.HasSubtype(CardSubtype.Giant).Should().BeFalse();
        SeatCardView.Of(game.Bob, giant).Key.Should().NotBe(key);
        using (game.Game.EnterScope()) giant.TurnFaceUp();

        giant.Power.Should().Be(6);
        giant.Ref.Should().Be(id);
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task ACardThatIsNoCreatureCard_StaysFaceDown(int seats)
    {
        using var game = Table(seats, "Mountain", "Forest");
        var faceDown = await FaceDown(game, "manifest");

        using (game.Game.EnterScope()) faceDown.TurnFaceUp();

        faceDown.IsFaceDown.Should().BeTrue("CR 701.40g");
        TurnFaceUpOffered(game, faceDown).Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task ACardThatIsACreatureCardOnlyOffTheBattlefield_CannotBeTurnedUp(int seats)
    {
        using var game = Table(seats, "Grist, the Hunger Tide", "Forest");
        var faceDown = await FaceDown(game, "manifest");

        TurnFaceUpOffered(game, faceDown).Should().BeFalse(
            "CR 701.40b, 113.6b — its creature ability does not function on the battlefield, "
            + "so the card representing the permanent is no creature card");
        faceDown.IsFaceDown.Should().BeTrue();
    }

    private static bool TurnFaceUpOffered(TestGame game, Permanent permanent)
    {
        game.AddMana(game.Alice, "5");
        using var scope = game.Game.EnterScope();
        var context = game.Context(game.Alice);
        return Majik.Core.Game.TurnFaceUp.Offered(permanent, context,
            new Majik.Core.Payments.ManaAvailability(Majik.Core.Payments.PaymentContext.For(game.Alice))).Any();
    }

    // Acts once the test's face-down permanent's priority finds the stack empty.
    private static void TurnUpOnceTheStackIsEmpty(TestGame game, StepStateType step, Permanent faceDown, string mana)
    {
        PriorityAction Act(Majik.Core.Game.GameContext context)
        {
            if (game.Services.Stack.Count > 0)
            {
                game.Script(game.Alice).QueuePriorityAt(step, Act);
                return PriorityAction.Pass;
            }

            game.AddMana(game.Alice, mana);
            return new PriorityAction.TurnFaceUp(faceDown);
        }

        game.Script(game.Alice).QueuePriorityAt(step, Act);
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task AKeywordUntilEndOfTurn_Stays(int seats)
    {
        using var game = Table(seats, "Hill Giant", "Mountain", "Forest");
        var faceDown = await FaceDown(game, "manifest");
        await Resolve(game, "Jump", "U", faceDown);

        await TurnUp(game, faceDown, "3R");

        faceDown.HasEffectiveKeyword("Flying").Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task ADelayedExileStillFindsIt(int seats)
    {
        using var game = Table(seats, "Hill Giant", "Mountain", "Forest");
        var faceDown = await FaceDown(game, "manifest");
        using (game.Game.EnterScope())
            Majik.Core.Keywords.MobilizeHelper.ExileAtNextEndStep(faceDown, game.Alice, [faceDown], game.Services.Triggers);

        await TurnUp(game, faceDown, "3R");
        await game.RunTurnAsync(game.Alice, turn: 3);

        faceDown.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task TheRingBearer_TurnedUp_IsStillTheBearer(int seats)
    {
        using var game = Table(seats, "Hill Giant", "Mountain");
        var faceDown = await FaceDown(game, "manifest");
        using (game.Game.EnterScope())
            game.Alice.TheRingTemptsYou(faceDown, game.Services.EventBus, game.Services.Triggers, () => game.Players);

        await TurnUp(game, faceDown, "3R");

        game.Alice.Ring!.IsRingBearer(faceDown).Should().BeTrue();
        using (game.Game.EnterScope()) faceDown.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeTrue();
    }

    // CR 701.54c, 603.7c: the Ring's delayed sacrifice of its bearer's blocker.
    [Theory]
    [MemberData(nameof(Seats))]
    public async Task TheRingsScheduledBlocker_TurnedUp_IsStillSacrificed(int seats)
    {
        using var game = Table(seats, "Hill Giant", "Mountain", "Forest");
        var faceDown = await FaceDown(game, "manifest");
        var bearer = (Creature)game.Place(game.Bob, "Grizzly Bears");
        bearer.ClearSummoningSickness();
        using (game.Game.EnterScope())
            for (var i = 0; i < 3; i++)
                game.Bob.TheRingTemptsYou(bearer, game.Services.EventBus, game.Services.Triggers, () => game.Players);
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Forest", ZoneType.Library); // the draw step and the Ring's loot
        game.Script(game.Bob).QueueAttackers(_ => new CombatPlan([new AttackerDeclaration(bearer, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new BlockerDeclaration(faceDown, bearer)]));
        TurnUpOnceTheStackIsEmpty(game, StepStateType.DeclareBlockers, faceDown, "3R");

        await game.RunTurnAsync(game.Bob, turn: 3);

        faceDown.IsFaceDown.Should().BeFalse();
        faceDown.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    public async Task ATriggersIt_TurnedUp_StillDealsItsDamage_EvenIfItThenDies(int seats, bool dies)
    {
        using var game = Table(seats, "Hill Giant", "Mountain");
        game.Place(game.Alice, "Warstorm Surge");
        var memnite = game.Place(game.Alice, "Memnite");
        game.Script(game.Alice).QueueTargets([memnite]);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        var life = game.Bob.LifeTotal;
        Permanent? faceDown = null;
        PriorityAction OnceItIsThere(Majik.Core.Game.GameContext context)
        {
            faceDown ??= game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().SingleOrDefault(p => p.IsFaceDown);
            if (faceDown is null || (dies && !faceDown.IsFaceDown && faceDown.Zone == ZoneType.Battlefield))
            {
                if (faceDown is not null)
                {
                    game.AddMana(game.Alice, "1BB");
                    var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
                    game.Script(game.Alice).QueueTargets([faceDown]);
                    return new PriorityAction.CastSpell(murder, [faceDown]);
                }

                game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, OnceItIsThere);
                return PriorityAction.Pass;
            }

            game.AddMana(game.Alice, "3R");
            if (dies) game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, OnceItIsThere);
            return new PriorityAction.TurnFaceUp(faceDown);
        }

        var shift = game.Place(game.Alice, "Reality Shift", ZoneType.Hand);
        game.AddMana(game.Alice, "1U");
        (await game.CastAsync(game.Alice, shift)).Should().BeTrue();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, OnceItIsThere);

        await game.ResolveAsync();

        faceDown!.IsFaceDown.Should().BeFalse();
        faceDown.Zone.Should().Be(dies ? ZoneType.Graveyard : ZoneType.Battlefield);
        game.Bob.LifeTotal.Should().Be(life - 3);
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task ACommander_TurnedDownAndUp_KeepsItsCombatDamageAndName(int seats)
    {
        string[] deck = ["Mountain", "Mountain", "Mountain"];
        TestSeat alice = new(Deck: deck, Commanders: ["Isamaru, Hound of Konda"]);
        using var game = seats == 4
            ? new TestGame(alice: alice, bob: alice, carol: alice, dave: alice,
                format: Majik.Core.Rules.GameFormat.Commander)
            : new TestGame(alice: alice, bob: new(Deck: deck, Commanders: ["Isamaru, Hound of Konda"]), format: Majik.Core.Rules.GameFormat.Commander);
        var commander = (Creature)game.CommandersOf(game.Alice)[0];
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Battlefield, game.Alice);
        var card = commander.Ref.CardId;
        var bob = game.Bob;

        using (game.Game.EnterScope()) commander.MarkFaceDown();
        commander.Name.Should().Be(ManifestedCreature.FaceDownName);
        commander.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(_ => new CombatPlan([new AttackerDeclaration(commander, bob)]));
        await game.RunTurnAsync(game.Alice, turn: 3);

        using (game.Game.EnterScope()) commander.TurnFaceUp();
        game.Script(game.Alice).QueueAttackers(_ => new CombatPlan([new AttackerDeclaration(commander, bob)]));
        await game.RunTurnAsync(game.Alice, turn: 5);

        commander.Name.Should().Be("Isamaru, Hound of Konda");
        game.Alice.Game!.Commanders.CombatDamageDealt(card, bob.Id).Should().Be(4);
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task ACopyOfTheGame_AndACopyOfThatCopy_TurnUpTheirOwn(int seats)
    {
        using var game = Table(seats, "Hill Giant", "Mountain");
        var faceDown = await FaceDown(game, "manifest");
        await Resolve(game, "Giant Growth", "G", faceDown);

        var copy = Fork(game.Players, game.Services);
        var nested = Fork(copy.Game.Players, copy.Game.Services);
        var inNested = (Creature)nested.State.CardMap[faceDown.InstanceId];
        inNested.IsFaceDown.Should().BeTrue();
        using (nested.Driver.Open()) inNested.TurnFaceUp();

        inNested.Name.Should().Be("Hill Giant");
        using (nested.Driver.Open()) inNested.Power.Should().Be(6);
        faceDown.IsFaceDown.Should().BeTrue("the live game's is its own");
        ((Permanent)copy.State.CardMap[faceDown.InstanceId]).IsFaceDown.Should().BeTrue();
    }

    private static SandboxGame Fork(IReadOnlyList<Player> players, Majik.Core.Game.GameServices services) =>
        SandboxGame.From(players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
            services.Stack, services.TurnState, Majik.Core.CardData.EmbeddedCardRepository.Shared);
}
