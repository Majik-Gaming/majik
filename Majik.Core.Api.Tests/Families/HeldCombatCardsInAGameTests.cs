using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class HeldCombatCardsInAGameTests
{
    [Theory, InlineData(2), InlineData(4)]
    [Validates("Shipwreck Singer", 1)]
    [Validates("Shipwreck Singer", 2)]
    [Validates("Shipwreck Singer", 3)]
    public async Task SingerRequiresTheAttackThenShrinksOnlyAttackers(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Bob;
        var singer = (Permanent)game.Place(you, "Shipwreck Singer");
        singer.ClearSummoningSickness();
        var attacker = new WatchedCreatureFixtures.Creature(Power: 3, Toughness: 5).Place(game, foe);
        var standing = new WatchedCreatureFixtures.Creature(Power: 4, Toughness: 6).Place(game, foe);
        attacker.ClearSummoningSickness();
        standing.ClearSummoningSickness();
        Assert.True(CombatAbilities.HasFlying(singer));

        game.SetTurn(foe);
        game.AddMana(you, "CUBC");
        var abilities = singer.Abilities.OfType<IActivatedAbility>().ToArray();
        Assert.True(await game.ActivateAsync(you, abilities[0], attacker));
        await game.ResolveAsync();
        AttackEachCombatInAGameTests.Required(AttackEachCombatInAGameTests.Request(game, foe), attacker, you);
        await Declare(game, foe, (attacker, you));

        Assert.True(await game.ActivateAsync(you, abilities[1]));
        await game.ResolveAsync();
        Assert.True(singer.IsTapped);
        Assert.Equal((2, 4), (attacker.GetEffectivePower(), attacker.GetEffectiveToughness()));
        Assert.Equal((4, 6), (standing.GetEffectivePower(), standing.GetEffectiveToughness()));
    }

    [Theory, InlineData(2), InlineData(4)]
    [Validates("Tangle Angler", 1)]
    [Validates("Tangle Angler", 2)]
    public async Task AnglersChosenBlockerGetsAnInfectCounter(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Bob;
        var angler = (Permanent)game.Place(you, "Tangle Angler");
        angler.ClearSummoningSickness();
        var blocker = Bear(game, foe);
        Bear(game, foe);
        game.SetTurn(you);
        game.AddMana(you, "G");
        Assert.True(await game.ActivateAsync(you, Assert.Single(angler.Abilities.OfType<IActivatedAbility>()), blocker));
        await game.ResolveAsync();
        Assert.Equal(1, DeclarationWitness.Blocks(game, blocker, angler));

        game.Script(you).QueueAttackers(new CombatPlan([new(angler, foe)]));
        game.Script(foe).QueueBlockers(new BlockPlan([new(blocker, angler)]));
        await game.RunTurnAsync(you, game.Context(you).TurnNumber);
        Assert.Equal(1, blocker.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(20, foe.LifeTotal);
    }

    [Theory, InlineData(2), InlineData(4)]
    [Validates("Taunting Arbormage", 1)]
    [Validates("Taunting Arbormage", 2)]
    public async Task OnlyKickedArbormageRequiresTheTargetsBlockers(int seats)
    {
        foreach (var kicked in new[] { false, true })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var attacker = Bear(game, you);
            var other = Bear(game, you);
            var blockers = new[] { Bear(game, game.Bob), Bear(game, game.Bob) };
            var card = game.Place(you, "Taunting Arbormage", ZoneType.Hand);
            game.AddMana(you, kicked ? "5G" : "2G");
            game.Script(you).QueueTargets([attacker]);
            Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [],
                AdditionalCosts: kicked ? [PrintedCastCosts.Kicker(card)!] : [])));
            await game.ResolveAsync();

            foreach (var blocker in blockers)
            {
                Assert.Equal(kicked ? 1 : 0, DeclarationWitness.Blocks(game, blocker, attacker));
                Assert.Equal(0, DeclarationWitness.Blocks(game, blocker, other));
            }
        }
    }

    [Theory, InlineData(2), InlineData(4)]
    [Validates("Incite War", 1, 1, 2)]
    [Validates("Incite War", 2)]
    public async Task EntwinedInciteWarAppliesBothModesToTheLiveGroups(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Bob;
        var youFirstStrike = Bear(game, you);
        var foeMustAttack = Bear(game, foe);
        foeMustAttack.ClearSummoningSickness();
        game.SetTurn(you);
        var spell = game.Place(you, "Incite War", ZoneType.Hand);
        game.AddMana(you, "{4}{R}");
        game.Script(you).QueueModes(1, 0);
        game.Script(you).QueueTargets([foe]);
        var context = game.Context(you);
        var entwined = Assert.Single(CastOptions.Candidates(you, context, spell)
            .Where(option => option.Additional?.OfType<OptionalCastPayment>().Any() == true));
        var offered = new OfferDryRun(context, game.Services.Effects);
        Assert.Null(offered.WhyNotCast(spell, entwined.Alternative, entwined.Additional));
        Assert.True(await game.ActAsync(you, OptionalCastPriceInAGameTests.Action(entwined)));
        await game.ResolveAsync();
        var late = Bear(game, foe);
        late.ClearSummoningSickness();

        Assert.True(CombatAbilities.HasFirstStrike(youFirstStrike));
        Assert.False(CombatAbilities.HasFirstStrike(foeMustAttack));
        var request = AttackEachCombatInAGameTests.Request(game, foe);
        Assert.Equal(2, request.RequirementsToObey);
        Assert.Equal(2, request.Repair(CombatPlan.None).Attackers.Count);
        await Declare(game, foe, (foeMustAttack, you), (late, you));
        Assert.True(foeMustAttack.IsAttacking());
        Assert.True(late.IsAttacking());
    }

    [Theory, InlineData(2), InlineData(4)]
    [Validates("Volatile Rig", 1)]
    [Validates("Volatile Rig", 2)]
    [Validates("Volatile Rig", 3)]
    [Validates("Volatile Rig", 4)]
    public async Task RigMustAttackAndLosingBothCoinsDamagesTheTable(int seats)
    {
        const int seed = 705;
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 20)]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, seed, dave: seats == 4 ? seat : null);
        var you = game.Alice;
        var foe = game.Bob;
        var rig = (Permanent)game.Place(you, "Volatile Rig");
        rig.ClearSummoningSickness();
        var creature = new WatchedCreatureFixtures.Creature(Power: 2, Toughness: 6).Place(game, foe);
        Assert.True(CombatAbilities.HasTrample(rig));
        AttackEachCombatInAGameTests.Required(AttackEachCombatInAGameTests.Request(game, you), rig, foe);
        await Declare(game, you, (rig, foe));

        var random = new GameRandom(seed);
        for (var index = 0; index < 2; index++)
            game.Script(you).QueueMode((int)(random.FlipCoin() ? CoinFace.Tails : CoinFace.Heads));
        var flips = game.Record<CoinFlippedEvent>();
        var shock = game.Place(foe, "Shock", ZoneType.Hand);
        game.AddMana(foe, "R");
        Assert.True(await game.CastAsync(foe, shock, rig));
        await game.ResolveAsync();

        Assert.Equal(2, flips.Count);
        Assert.All(flips, flip => Assert.False(flip.Won));
        Assert.Equal(ZoneType.Graveyard, rig.Zone);
        Assert.Equal(4, creature.MarkedDamage);
        Assert.All(game.Players, player => Assert.Equal(16, player.LifeTotal));
    }
}
