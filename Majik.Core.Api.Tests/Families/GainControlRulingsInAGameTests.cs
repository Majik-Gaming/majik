using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The corners of the official rulings on taking control: when a duration ends, when it never begins, who gets
/// the permanent back, and which X a target needs (CR 611.2b, 613.7, 800.4a, 601.2b-c, 608.2b).</summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("how long control lasts and who has it after phasing, blinking, two thieves, a player leaving and a combat")]
public sealed class GainControlRulingsInAGameTests
{
    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static async Task<Permanent> Thief(TestGame game, Player you, string name, Permanent target)
    {
        game.Script(you).QueueTargets([target]);
        var thief = (Permanent)await game.EnterAsync(you, name);
        await game.ResolveAsync();
        Assert.Same(you, target.Controller);
        return thief;
    }

    [Theory] // CR 702.26f: the phased-out source ends the duration, and its return starts nothing.
    [InlineData("Sower of Temptation", 2)]
    [InlineData("Sower of Temptation", 4)]
    [InlineData("Mind Flayer", 2)]
    [InlineData("Mind Flayer", 4)]
    public async Task ASourceThatPhasesOutOrBlinksGivesTheCreatureBackForGood(string name, int seats)
    {
        foreach (var phases in new[] { true, false })
        {
            using var game = EnteredThisTurnInAGameTests.NewGame(seats);
            var owner = game.Players[^1];
            var target = Put(game, owner, "Grizzly Bears");
            var thief = await Thief(game, game.Alice, name, target);
            if (phases)
            {
                PhaseGroups.Apply([thief], []);
                Assert.False(thief.IsPresentOnBattlefield);
                Assert.Same(owner, target.Controller);
                PhaseGroups.Apply([], [thief]);
                Assert.True(thief.IsPresentOnBattlefield);
                Assert.Same(owner, target.Controller);
                continue;
            }

            game.Leave(thief, ZoneType.Exile);
            Assert.Same(owner, target.Controller);
            game.Script(game.Alice).QueueTargets([thief]);
            game.Services.Zones.MoveCard(thief, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            await game.ResolveAsync();
            Assert.Same(owner, target.Controller);
        }
    }

    [Theory] // CR 611.2b: a duration that is over before it begins does nothing, even for a moment.
    [InlineData("Sower of Temptation", false)]
    [InlineData("Sower of Temptation", true)]
    [InlineData("Dragonlord Silumgar", false)]
    [InlineData("Dragonlord Silumgar", true)]
    public async Task ASourceThatLeftBeforeResolutionNeverTakesTheCreature(string name, bool returns)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var owner = game.Players[^1];
        var target = Put(game, owner, "Grizzly Bears");
        target.ClearSummoningSickness();
        var added = game.Record<ContinuousEffectAddedEvent>();
        game.Script(game.Alice).QueueTargets([target]);
        var thief = await game.EnterAsync(game.Alice, name);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        game.Leave(thief, ZoneType.Exile);
        if (returns)
        {
            // The new object triggers for itself and takes its own controller's permanent.
            game.Script(game.Alice).QueueTargets([thief]);
            game.Services.Zones.MoveCard(thief, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }

        await game.ResolveAsync();

        Assert.Same(owner, target.Controller);
        Assert.False(target.HasSummoningSickness);
        Assert.DoesNotContain(added, entry => entry.Effect.Layer == Layer.Control && entry.Effect is DefinedEffect { Anchor: { } anchor } && anchor == target);
    }

    [Theory] // CR 613.7: the newest effect decides; without any the permanent goes back to where it was before the first.
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoSowersEndInEitherOrder(bool olderFirst)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var target = Put(game, game.Bob, "Grizzly Bears");
        var older = await Thief(game, game.Alice, "Sower of Temptation", target);
        var newer = await Thief(game, game.Carol, "Sower of Temptation", target);

        game.Leave(olderFirst ? older : newer, ZoneType.Graveyard);
        Assert.Same(olderFirst ? game.Carol : game.Alice, target.Controller);
        game.Leave(olderFirst ? newer : older, ZoneType.Graveyard);
        Assert.Same(game.Bob, target.Controller);
        Assert.Same(game.Bob, target.Owner);
    }

    [Theory] // CR 800.4a: what a player owns leaves with them, and what they only controlled goes back.
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task APlayerWhoLeavesTakesOnlyTheirOwnPermanents(int leaver)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var target = Put(game, game.Bob, "Grizzly Bears");
        await Thief(game, game.Alice, "Sower of Temptation", target);
        await Thief(game, game.Carol, "Mind Flayer", target);

        using (game.Game.EnterScope()) game.Game.Leave(game.Players[leaver], LeaveReason.Conceded);

        if (leaver == 1) Assert.NotEqual(ZoneType.Battlefield, target.Zone);
        else Assert.Same(leaver == 0 ? game.Carol : game.Alice, target.Controller);
    }

    [Theory] // CR 302.6, 506.4, 514.2.
    [InlineData("Dominate", 2)]
    [InlineData("Dominate", 4)]
    [InlineData("Blind with Anger", 2)]
    [InlineData("Blind with Anger", 4)]
    public async Task AnAttackerTakenInCombatLeavesItAndOnlyHasteLetsItTap(string name, int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var attackerSeat = game.Players[^1];
        game.SetTurn(attackerSeat, StepStateType.DeclareAttackers);
        var elves = Put(game, attackerSeat, "Llanowar Elves");
        elves.ClearSummoningSickness();
        var combat = LiveAttack.Declare(attackerSeat, game.Alice, elves);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, name == "Dominate" ? "2UU" : "3R");
        if (name == "Dominate") game.Script(game.Alice).QueueX(1);
        Assert.True(await game.CastAsync(game.Alice, spell, elves));
        await game.ResolveAsync();

        Assert.Same(game.Alice, elves.Controller);
        Assert.False(combat.IsAttackingOrBlocking(elves));
        Assert.True(elves.HasSummoningSickness);
        if (elves.IsTapped) elves.Untap();
        Assert.Equal(name != "Dominate", BlockLegality.CanAttack(elves, out _));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(name == "Dominate" ? game.Alice : attackerSeat, elves.Controller);
    }

    [Theory] // CR 202.3b, 601.2c, 708.2a: a token and a face-down creature have mana value 0.
    [InlineData("Entrancing Melody", 0, 2)]
    [InlineData("Entrancing Melody", 2, 2)]
    [InlineData("Dominate", 0, 2)]
    [InlineData("Dominate", 2, 2)]
    [InlineData("Entrancing Melody", 0, 4)]
    [InlineData("Entrancing Melody", 2, 4)]
    [InlineData("Dominate", 0, 4)]
    [InlineData("Dominate", 2, 4)]
    public async Task OnlyCreaturesWithTheAnnouncedManaValueAreOffered(string name, int x, int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var foe = game.Players[^1];
        var token = (Permanent)Majik.Core.Tokens.TokenFactory.CreateOnBattlefield(new Majik.Core.Tokens.TokenFactory.TokenSpec(1, 1, [Majik.Core.Cards.Types.CardSubtype.Goblin]), foe, game.Services.Zones);
        var one = Put(game, foe, "Llanowar Elves");
        var two = Put(game, game.Bob, "Grizzly Bears");
        var four = Put(game, foe, "Hill Giant");
        var six = Put(game, foe, "Craw Wurm");
        var land = Put(game, foe, "Forest");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var upTo = name == "Dominate";
        game.AddMana(game.Alice, upTo ? "5UU" : "4UU");
        ChooseNumber? number = null;
        game.Services.Decisions.Decided += entry => number = entry.Decision as ChooseNumber ?? number;
        var script = game.Script(game.Alice);
        script.QueueX(x);
        var pick = x == 0 ? token : two;
        script.QueueTargets([pick]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [])));

        Assert.NotNull(number);
        // X = 3 is payable but works only for Dominate. X = 6 can aim at Craw Wurm but cannot be paid.
        for (var value = 0; value <= 6; value++)
            Assert.Equal(value <= 4 && (upTo || value != 3), number.Check(value).IsLegal);
        var request = Assert.Single(script.TargetRequestsSeen);
        Assert.Equal(x == 0 || upTo, request.LegalCandidates.Contains(token));
        Assert.Equal(upTo && x == 2, request.LegalCandidates.Contains(one));
        Assert.Equal(x == 2, request.LegalCandidates.Contains(two));
        Assert.DoesNotContain(four, request.LegalCandidates);
        Assert.DoesNotContain(six, request.LegalCandidates);
        Assert.DoesNotContain(land, request.LegalCandidates);
        Assert.Equal(4 - x, game.Alice.ManaPool.Total);
        await game.ResolveAsync();
        Assert.Same(game.Alice, pick.Controller);
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(game.Alice, pick.Controller);
    }

    [Theory] // CR 608.2b: the mana value is compared again on resolution.
    [InlineData("Entrancing Melody", "UU")]
    [InlineData("Dominate", "1UU")]
    public async Task AFaceDownCreatureTurnedUpInResponseIsNoLongerALegalTarget(string name, string mana)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(2);
        var hidden = Put(game, game.Bob, "Willbender");
        hidden.MarkFaceDown();
        Assert.True(hidden.IsFaceDown);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueX(0);
        Assert.True(await game.CastAsync(game.Alice, spell, hidden));
        hidden.TurnFaceUp();
        await game.ResolveAsync();

        Assert.Same(game.Bob, hidden.Controller);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Fact] // CR 115.1, 601.2c: only its own controller's aim counts, whoever's creature it is.
    public async Task WillbreakerIgnoresAnotherPlayersAimAndReturnsEverythingWhenItChangesHands()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var willbreaker = Put(game, game.Alice, "Willbreaker");
        var bobs = Put(game, game.Bob, "Grizzly Bears");
        var carols = Put(game, game.Carol, "Grizzly Bears");
        var growth = game.Place(game.Carol, "Giant Growth", ZoneType.Hand);
        game.AddMana(game.Carol, "G");
        Assert.True(await game.CastAsync(game.Carol, growth, bobs));
        await game.ResolveAsync();
        Assert.Same(game.Bob, bobs.Controller);

        foreach (var creature in new[] { bobs, carols })
        {
            var mine = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
            game.AddMana(game.Alice, "G");
            Assert.True(await game.CastAsync(game.Alice, mine, creature));
            await game.ResolveAsync();
            Assert.Same(game.Alice, creature.Controller);
        }

        willbreaker.ChangeController(game.Bob);
        Assert.Same(game.Bob, bobs.Controller);
        Assert.Same(game.Carol, carols.Controller);
        willbreaker.ChangeController(game.Alice);
        Assert.Same(game.Bob, bobs.Controller);
        Assert.Same(game.Carol, carols.Controller);
    }

    [Fact] // The ruling of 2009-10-01: a borrowed Roil Elemental that takes itself stays.
    public async Task ABorrowedRoilElementalThatTakesItselfStaysAfterTheTurn()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(2);
        var roil = Put(game, game.Bob, "Roil Elemental");
        var spell = game.Place(game.Alice, "Mark of Mutiny", ZoneType.Hand);
        game.AddMana(game.Alice, "2R");
        Assert.True(await game.CastAsync(game.Alice, spell, roil));
        await game.ResolveAsync();
        game.Script(game.Alice).QueueTargets([roil]);
        game.Script(game.Alice).QueueYesNo(true);
        await game.EnterAsync(game.Alice, "Island");
        await game.ResolveAsync();
        game.Services.Effects.ExpireEndOfTurn();

        Assert.Same(game.Alice, roil.Controller);
        Assert.Equal(1, roil.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory] // CR 118.12: nothing changes hands unless the colourless mana is paid.
    [InlineData("1C", true, true)]
    [InlineData("1C", false, false)]
    [InlineData("2", true, false)]
    public async Task TheObligatorTakesOnlyForColorlessMana(string pool, bool accept, bool taken)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        game.SetTurn(game.Alice, turn: 2);
        var target = Put(game, game.Players[^1], "Hill Giant");
        target.Tap();
        var obligator = (Permanent)game.Place(game.Alice, "Eldrazi Obligator", ZoneType.Hand);
        game.AddMana(game.Alice, "2R");
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueueYesNo(accept);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(obligator, [])));
        Assert.Equal(0, game.Alice.ManaPool.Total);
        // "2" stands for coloured mana, which never pays {C} (CR 107.4c).
        game.AddMana(game.Alice, pool == "2" ? "RR" : pool);
        await game.ResolveAsync();

        Assert.Same(taken ? game.Alice : game.Players[^1], target.Controller);
        Assert.Equal(!taken, target.IsTapped);
        Assert.Equal(taken, target.HasEffectiveKeyword("Haste"));
        Assert.Equal(ZoneType.Battlefield, obligator.Zone);
        Assert.Empty(CardColors.GetColors(obligator));
        Assert.True(obligator.HasEffectiveKeyword("Haste"));
    }
}
