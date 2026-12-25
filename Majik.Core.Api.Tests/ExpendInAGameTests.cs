using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Majik-Gaming/majik#5665 step 2 — CR 700.14: a player expends N as they spend their Nth total mana to cast spells during
/// a turn. The tally is each player's own (<see cref="Player.ManaSpentOnSpellsThisTurn"/>), added from the
/// <see cref="Majik.Core.Mana.ManaSpent"/> record of each spell as it becomes cast (CR 601.2i). "Whenever you expend N"
/// sees the actual payment that takes the tally from below N to at least N (CR 601.2h).
/// </summary>
public sealed class ExpendInAGameTests
{
    private const string Mentor = "Wandertale Mentor";

    /// <summary>A creature with the one ability "Whenever you expend N, put a +1/+1 counter on this creature": the record is
    /// the same whatever the number, so the thresholds no card prints in the pool are played too.</summary>
    private static Permanent Watcher(TestGame game, Player owner, int threshold, string name = "Watcher")
    {
        var definition = CardDefinition.Creature(name, "", 1, 1).WithAbility(new TriggeredAbilityDef(
            new TriggerDef.Expend(threshold),
            new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.PlusOnePlusOne, 1)));
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition.Build(), owner));
    }

    private static int Counters(ICard permanent) => ((Permanent)permanent).Counters.Count(CounterType.PlusOnePlusOne);

    private static async Task Cast(TestGame game, Player player, string name, string mana, params object[] targets)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        if (mana != "") game.AddMana(player, mana);
        (await game.CastAsync(player, card, targets)).Should().BeTrue($"{name} is cast");
    }

    private static async Task Drain(TestGame game)
    {
        while (!game.Services.Stack.IsEmpty) await game.ResolveAsync();
    }

    // CR 603.3: a trigger waits until a player would receive priority, then it is on the stack.
    private static int Triggers(TestGame game) =>
        game.Services.Triggers.PendingCount + game.Services.Stack.GetAll().Count(o => o is not Spell);

    // CR 700.14: the fourth mana spent on spells is the one that expends 4. CR 603.3b: the trigger goes on the stack after
    // the cast, above the spell, and resolves first.
    [Fact]
    public async Task TheFourthManaSpentOnSpells_IsExpend4_AndTheTriggerIsAboveTheSpell()
    {
        using var game = new TestGame();
        var mentor = (Permanent)game.Place(game.Alice, Mentor);
        var seen = new List<string>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            seen.AddRange(game.Services.Stack.GetAll().Reverse().Select(o => o is Spell ? "spell" : "trigger"));
            return PriorityAction.Pass;
        });

        await Cast(game, game.Alice, "Hill Giant", "3R");

        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(4);
        Triggers(game).Should().Be(1);
        Counters(mentor).Should().Be(0);
        await Drain(game);
        seen.Should().Equal("trigger", "spell");
        Counters(mentor).Should().Be(1);
    }

    // CR 700.14: one cast of three mana does not expend 4; the second of two does, once, and a later one does not.
    [Fact]
    public async Task TheTally_AddsUpOverCasts_AndCrossesEachThresholdOnce()
    {
        using var game = new TestGame();
        var mentor = game.Place(game.Alice, Mentor);

        await Cast(game, game.Alice, "Lightning Helix", "RW", game.Bob);
        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(2);
        Triggers(game).Should().Be(0, "two mana is not the fourth");
        await Cast(game, game.Alice, "Lightning Helix", "RW", game.Bob);
        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(4);
        Triggers(game).Should().Be(1, "the second cast takes the tally from 2 to 4");
        await Cast(game, game.Alice, "Lightning Helix", "RW", game.Bob);
        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(6);
        Triggers(game).Should().Be(1, "the tally is already past 4: it is not expended again this turn");
        await Drain(game);

        Counters(mentor).Should().Be(1);
    }

    // CR 700.14, 500.1: the tally restarts with each turn, and every player's does.
    [Fact]
    public async Task TheTally_RestartsAtTheNextTurn_AndTheThresholdCanBeCrossedAgain()
    {
        var deck = Enumerable.Repeat("Forest", 20).ToArray();
        using var game = new TestGame(new TestSeat(Deck: deck), new TestSeat(Deck: deck));
        var mentor = game.Place(game.Alice, Mentor);
        await Cast(game, game.Alice, "Hill Giant", "3R");
        await Drain(game);
        Counters(mentor).Should().Be(1);

        await game.RunTurnAsync(game.Bob, 2);

        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(0);
        game.Bob.ManaSpentOnSpellsThisTurn.Should().Be(0);
        game.SetTurn(game.Alice, turn: 3);
        await Cast(game, game.Alice, "Hill Giant", "3R");
        await Drain(game);
        Counters(mentor).Should().Be(2, "the next turn's fourth mana expends 4 again");
    }

    // CR 603.3b, 700.14: one payment that crosses several thresholds crosses each of them once, all at the same time.
    [Fact]
    public async Task OnePaymentThatCrossesSeveralThresholds_TriggersEachOnce()
    {
        using var game = new TestGame();
        var four = Watcher(game, game.Alice, 4, "Four");
        var six = Watcher(game, game.Alice, 6, "Six");
        var eight = Watcher(game, game.Alice, 8, "Eight");
        var nine = Watcher(game, game.Alice, 9, "Nine");
        game.Script(game.Alice).QueueX(4);

        await Cast(game, game.Alice, "Walking Ballista", "8");

        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(8, "{X}{X} with X = 4");
        Triggers(game).Should().Be(3, "4, 6 and 8 are crossed together; 9 is not");
        await Drain(game);
        (Counters(four), Counters(six), Counters(eight), Counters(nine)).Should().Be((1, 1, 1, 0));

        await Cast(game, game.Alice, "Hill Giant", "3R");
        await Drain(game);
        (Counters(four), Counters(six), Counters(eight), Counters(nine)).Should().Be((1, 1, 1, 1),
            "the next cast crosses 9 and none of the others again");
    }

    // CR 700.14: mana spent on an ability's cost is not mana spent to cast a spell.
    [Fact]
    public async Task ManaSpentOnAnActivatedAbility_IsNotCounted()
    {
        using var game = new TestGame();
        var watcher = Watcher(game, game.Alice, 1);
        var rootwalla = (Permanent)game.Place(game.Alice, "Rootwalla");
        var pump = rootwalla.Abilities.OfType<Majik.Core.Abilities.IActivatedAbility>().Single();
        game.AddMana(game.Alice, "1G");

        (await game.ActivateAsync(game.Alice, pump)).Should().BeTrue();
        await Drain(game);

        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(0);
        Counters(watcher).Should().Be(0);
    }

    // CR 707.10: a copy of a spell is not cast; its original's mana is counted once.
    [Fact]
    public async Task ACopyOfASpell_AddsNothing()
    {
        using var game = new TestGame();
        var watcher = Watcher(game, game.Alice, 4);
        await Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        var original = game.Services.Stack.GetAll().OfType<Spell>().Single();
        game.AddMana(game.Alice, "UU");
        game.Script(game.Alice).QueueTargets([original]);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        var twincast = game.Place(game.Alice, "Twincast", ZoneType.Hand);
        (await game.CastAsync(game.Alice, twincast)).Should().BeTrue();
        await Drain(game);

        game.Bob.LifeTotal.Should().Be(14, "the Bolt and its copy each dealt 3");
        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(3, "{R} and {U}{U}, and the copy's none");
        Counters(watcher).Should().Be(0);
    }

    // CR 601.2b, 601.2h: the mana of an additional cost is spent with the rest.
    [Fact]
    public async Task TheManaOfAnAdditionalCost_IsCounted()
    {
        using var game = new TestGame();
        var bushwhacker = game.Place(game.Alice, "Goblin Bushwhacker", ZoneType.Hand);
        game.AddMana(game.Alice, "RR");

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(bushwhacker, [],
            AdditionalCosts: [new Majik.Core.Costs.KickerAdditionalCost(bushwhacker, Majik.Core.ValueObjects.ManaCost.Parse("{R}"))])))
            .Should().BeTrue();

        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(2);
    }

    // CR 734.1: a cast whose payment is taken back adds nothing and expends nothing; the next cast starts from the same tally.
    [Fact]
    public async Task ACastWhosePaymentIsCancelled_AddsNothing()
    {
        using var game = new TestGame();
        var mentor = game.Place(game.Alice, Mentor);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Plains");
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);

        try
        {
            await game.CastAsync(game.Alice, giant);
            throw new Xunit.Sdk.XunitException("the payment was cancelled, so the cast cannot succeed");
        }
        catch (CastCancelledException)
        {
            // CR 734.1: the cast is taken back.
        }

        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(0);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        Triggers(game).Should().Be(0);
        (await game.CastAsync(game.Alice, giant)).Should().BeTrue();
        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(4);
        await Drain(game);
        Counters(mentor).Should().Be(1, "only the cast that was made counts");
    }

    // CR 118.9, 601.2f: a spell cast for free adds 0 and cannot cross; one reduced to 3 adds 3, not its mana value.
    [Fact]
    public async Task AFreeCastAddsNothing_AndAReducedCastAddsWhatWasSpent()
    {
        using var game = new TestGame();
        var one = Watcher(game, game.Alice, 1);
        var four = Watcher(game, game.Alice, 4, "Four");
        game.Place(game.Alice, "Ruby Medallion");

        await Cast(game, game.Alice, "Ornithopter", "");
        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(0, "a spell that costs {0} spends no mana");
        Triggers(game).Should().Be(0, "no mana was spent, so nothing was expended");
        await Drain(game);
        await Cast(game, game.Alice, "Hill Giant", "3R");
        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(3, "{3}{R} less {1}: 3 mana spent");
        await Drain(game);
        (Counters(one), Counters(four)).Should().Be((1, 0), "3 mana expends 1, and not 4");
    }

    [Fact]
    public async Task APermanentThatEntersAfterThePaymentDoesNotTriggerRetroactively()
    {
        using var game = new TestGame();
        await Cast(game, game.Alice, "Hill Giant", "3R");
        await Drain(game);
        var late = game.Place(game.Alice, Mentor);
        await Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        await Drain(game);
        Counters(late).Should().Be(0, "it was not there for the first four mana, and the tally is past 4");
    }

    [Fact]
    public async Task ASpellThatCrossesTheThreshold_DoesNotTriggerItsOwnPermanent()
    {
        using var game = new TestGame();
        await Cast(game, game.Alice, "Grizzly Bears", "1G");
        await Drain(game);
        await Drain(game);
        var mentor = game.Place(game.Alice, Mentor, ZoneType.Hand);
        game.AddMana(game.Alice, "RG");

        (await game.CastAsync(game.Alice, mentor)).Should().BeTrue();

        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(4);
        Triggers(game).Should().Be(0, "the Mentor is on the stack, not the battlefield, as its own mana is spent (CR 603.2)");
        await Drain(game);
        Counters(mentor).Should().Be(0);
    }

    [Fact]
    public async Task ASourceSacrificedAfterSpendingTheMana_StillTriggers()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ["Forest", "Forest", "Forest"]), playersGame: true);
        var mentor = (Permanent)game.Place(game.Alice, Mentor);
        var veteran = game.Place(game.Alice, "Brambleguard Veteran");
        for (var i = 0; i < 2; i++) await Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        await Drain(game);

        game.Script(game.Alice).QueueFromBattlefield(veteran);
        await Cast(game, game.Alice, "Deadly Dispute", "1B");

        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(4);
        veteran.Zone.Should().Be(ZoneType.Graveyard);
        Triggers(game).Should().Be(2, "the Veteran and the Mentor both saw the fourth mana paid (CR 700.14)");
        await Drain(game);
        Counters(mentor).Should().Be(1);
        mentor.GetEffectivePower().Should().Be(4);
        CombatAbilities.HasKeyword(mentor, "Vigilance").Should().BeTrue();
    }

    [Fact]
    public async Task ASourceSacrificedForManaBeforeThePayment_DoesNotTrigger()
    {
        using var game = new TestGame();
        var source = Watcher(game, game.Alice, 1);
        var survivor = Watcher(game, game.Alice, 1, "Survivor");
        source.AddAbility(new ManaAbility(source, game.Alice, ManaCost.Parse("R"),
            canActivateCheck: ManaRead.Cost(() => source.Zone == ZoneType.Battlefield),
            additionalCostPayer: _ => ManaAbilityCosts.SacrificeSource(source), tapsAsCost: false)
            { CostSacrificesOrDiscards = true, CostSacrificesOnlyItsSource = true });

        game.Script(game.Alice).QueueManaFrom(source);
        await Cast(game, game.Alice, "Lightning Bolt", "", game.Bob);

        source.Zone.Should().Be(ZoneType.Graveyard, "its ability produces the mana before costs are paid (CR 601.2g)");
        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(1);
        Triggers(game).Should().Be(1, "only the survivor saw the actual expenditure (CR 700.14)");
        await Drain(game);
        Counters(survivor).Should().Be(1);
    }

    // CR 102.2, 700.14: each player's tally is their own, on whichever turn they cast.
    [Fact]
    public async Task ThreePlayers_EachPlayerHasTheirOwnTally()
    {
        using var game = new TestGame(carol: new TestSeat());
        var alice = Watcher(game, game.Alice, 4, "Alice's");
        var bob = Watcher(game, game.Bob, 4, "Bob's");
        var carol = Watcher(game, game.Carol, 4, "Carol's");

        // It is Alice's turn: Bob and then Carol cast at instant speed.
        for (var i = 0; i < 2; i++) await Cast(game, game.Bob, "Lightning Helix", "RW", game.Alice);
        await Drain(game);

        (game.Alice.ManaSpentOnSpellsThisTurn, game.Bob.ManaSpentOnSpellsThisTurn, game.Carol.ManaSpentOnSpellsThisTurn)
            .Should().Be((0, 4, 0));
        (Counters(alice), Counters(bob), Counters(carol)).Should().Be((0, 1, 0));

        for (var i = 0; i < 2; i++) await Cast(game, game.Carol, "Lightning Helix", "RW", game.Alice);
        await Drain(game);
        (Counters(alice), Counters(bob), Counters(carol)).Should().Be((0, 1, 1));
    }

    // CR 109.5, 400.7: "you" is whoever controls the ability as mana is spent; a copy of the Mentor has its own.
    [Fact]
    public async Task ControlChangeAndACopy_TheAbilityIsItsControllersAndTheCopysOwn()
    {
        using var game = new TestGame();
        var mentor = (Permanent)game.Place(game.Alice, Mentor);
        game.Services.Effects.Register(ControlEffects.Gain(mentor, game.Bob));

        await Cast(game, game.Alice, "Hill Giant", "3R");
        Triggers(game).Should().Be(0, "the Mentor is Bob's now: Alice expends nothing with it");
        await Drain(game);
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Hill Giant", "3R");
        Triggers(game).Should().Be(1, "Bob expended 4");
        await Drain(game);
        Counters(mentor).Should().Be(1);

        using var other = new TestGame();
        var original = (Permanent)other.Place(other.Alice, Mentor);
        var copy = Majik.Core.Tokens.TokenFactory.CreateCopies(original, other.Alice, 1, other.Services.Zones).Single();
        await Cast(other, other.Alice, "Hill Giant", "3R");
        Triggers(other).Should().Be(2, "the Mentor and its copy each trigger");
        await Drain(other);
        (Counters(original), Counters(copy)).Should().Be((1, 1));
    }

    // CR 113.7a, 400.7: the source leaving with its trigger waiting does nothing when the trigger resolves.
    [Fact]
    public async Task TheSourceLeavingBeforeTheTriggerResolves_DoesNothing()
    {
        using var game = new TestGame();
        var mentor = game.Place(game.Alice, Mentor);
        await Cast(game, game.Alice, "Hill Giant", "3R");
        Triggers(game).Should().Be(1);
        game.Leave(mentor, ZoneType.Exile);

        await Drain(game);

        mentor.Zone.Should().Be(ZoneType.Exile);
        Counters(mentor).Should().Be(0);
    }
}
