using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class ReleaseTriggerCompositionInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MonologueTaxCountsEachOpponentsActualCastsBeforeAndAfterEntry(int seats)
    {
        using var game = OpponentAttackThresholdInAGameTests.Table(seats);
        var you = game.Alice;
        var foes = game.Players.Skip(1).ToArray();
        game.SetTurn(you);

        // CR 601.2i, 707.10: the first spell counts although Tax has not entered. Its stack copy is not a cast.
        await Ritual(foes[0], copy: true);

        var tax = await MangaraInAGameTests.Cast(game, you, "Monologue Tax");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, tax.Zone);

        // The controller's second spell and each other opponent's first spell do not make a Treasure.
        await Ritual(you);
        foreach (var foe in foes.Skip(1)) await Ritual(foe);
        AssertTreasures(0);

        // Doubling Season can replace the creation because the controller, rather than the caster, gets the token.
        await ScenarioKit.PutReplacement(game, you, "Doubling Season");
        for (var index = 0; index < foes.Length; index++)
        {
            await Ritual(foes[index]);
            AssertTreasures(2 * (index + 1));
            await Ritual(foes[index]);
            AssertTreasures(2 * (index + 1));
        }

        await game.RunTurnAsync(foes[0], turn: 2);
        game.SetTurn(foes[0], turn: 2);
        await Ritual(foes[0], copy: true);
        AssertTreasures(2 * foes.Length);
        await MangaraInAGameTests.Cast(game, foes[0], "Dark Ritual");
        // CR 113.7a: an already-triggered ability survives the removal of its source.
        await MangaraInAGameTests.Cast(game, foes[0], "Disenchant", tax);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, tax.Zone);
        AssertTreasures(2 * (foes.Length + 1));

        async Task Ritual(Player caster, bool copy = false)
        {
            await MangaraInAGameTests.Cast(game, caster, "Dark Ritual");
            if (copy)
            {
                var spell = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top);
                using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, caster);
            }

            await game.ResolveAsync();
        }

        void AssertTreasures(int expected)
        {
            var treasures = Tokens(you, CardSubtype.Treasure).ToArray();
            Assert.Equal(expected, treasures.Length);
            Assert.All(treasures, token =>
            {
                Assert.Same(you, token.Owner);
                Assert.Same(you, token.Controller);
                Assert.Contains(CardType.Artifact, token.CardTypes);
            });
            Assert.All(foes, foe => Assert.Empty(Tokens(foe, CardSubtype.Treasure)));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GoblinAssaultsUpkeepTokenHasToAttackThatTurn(int seats)
    {
        using var game = OpponentAttackThresholdInAGameTests.Table(seats);
        game.Place(game.Alice, "Impact Tremors");
        var assault = game.Place(game.Alice, "Goblin Assault");
        var defender = game.Players[^1];
        var awayGoblin = (Permanent)game.Place(defender, "Goblin Piker");
        awayGoblin.ClearSummoningSickness();
        var optional = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        optional.ClearSummoningSickness();

        game.SetTurn(defender, StepStateType.Untap);
        await game.BeginStepAsync(StepStateType.Upkeep);
        await game.ResolveAsync();
        Assert.Empty(Tokens(game.Alice, CardSubtype.Goblin));
        AttackEachCombatInAGameTests.Required(AttackEachCombatInAGameTests.Request(game, defender), awayGoblin, game.Alice);

        var attacks = game.Record<CreatureAttacksEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            // CR 508.1a, 508.1d, 702.10b: this upkeep's Goblin may attack immediately and must do so.
            var token = Assert.IsAssignableFrom<Creature>(Assert.Single(Tokens(game.Alice, CardSubtype.Goblin)));
            Assert.Equal((1, 1), token.PrintedPowerToughness);
            Assert.Equal(ManaColor.Red, Assert.Single(token.GetEffectiveColors()));
            Assert.True(CombatAbilities.HasKeyword(token, "Haste"));
            var request = AttackEachCombatInAGameTests.Request(game, game.Alice);
            Assert.NotNull(request.Check(CombatPlan.None));
            Assert.Null(request.Check(AttackEachCombatInAGameTests.Attack(token, defender)));
            game.Script(game.Alice).QueueAttackers(AttackEachCombatInAGameTests.Attack(token, defender));
            return PriorityAction.Pass;
        });

        game.SetTurn(game.Alice, StepStateType.Untap);
        await game.RunTurnAsync(game.Alice);
        Assert.Same(Assert.Single(Tokens(game.Alice, CardSubtype.Goblin)), Assert.Single(attacks).Attacker);
        Assert.Equal(18, defender.LifeTotal);
        Assert.All(game.Players.Skip(1).Where(foe => foe != defender), foe => Assert.Equal(19, foe.LifeTotal));

        game.Leave(assault, ZoneType.Graveyard);
        Assert.Null(AttackEachCombatInAGameTests.Request(game, defender).Check(CombatPlan.None));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GrismoldTramplesMakesPlantsAndGrowsWhenTheyDie(int seats)
    {
        using var game = OpponentAttackThresholdInAGameTests.Table(seats);
        var grismold = (Permanent)game.Place(game.Alice, "Grismold, the Dreadsower");
        grismold.ClearSummoningSickness();
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");

        game.SetTurn(game.Bob, StepStateType.PostCombatMain);
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();
        Assert.All(game.Players, seat => Assert.Empty(Tokens(seat, CardSubtype.Plant)));

        // CR 702.19b: two damage is assigned to the Bear, one tramples over. Its death is not a token death.
        game.SetTurn(game.Alice, StepStateType.BeginningOfCombat);
        var combat = await KeywordLines.Fight(game, game.Alice, [grismold], (bear, grismold));
        Assert.Equal(2, combat.DealtBy(grismold, bear));
        Assert.Equal(1, combat.DealtBy(grismold, game.Bob));
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
        Assert.Equal(0, grismold.Counters.Count(CounterType.PlusOnePlusOne));

        // CR 513.1, 111.2, 614.16: each seat creates its own token and only Alice's creation is doubled.
        foreach (var seat in game.Players)
        {
            var plants = Tokens(seat, CardSubtype.Plant).ToArray();
            Assert.Equal(seat == game.Alice ? 2 : 1, plants.Length);
            Assert.All(plants, plant =>
            {
                Assert.Same(seat, plant.Owner);
                Assert.Same(seat, plant.Controller);
                Assert.Equal((1, 1), Assert.IsAssignableFrom<Creature>(plant).PrintedPowerToughness);
                Assert.Equal(ManaColor.Green, Assert.Single(plant.GetEffectiveColors()));
            });
        }

        // CR 603.2c, 603.10a: simultaneous deaths of your and their creature tokens fire once each.
        game.SetTurn(game.Alice, turn: 3);
        await MangaraInAGameTests.Cast(game, game.Alice, "Pyroclasm");
        await game.ResolveAsync();
        Assert.All(game.Players, seat => Assert.Empty(Tokens(seat, CardSubtype.Plant)));
        Assert.Equal(ZoneType.Battlefield, grismold.Zone);
        Assert.Equal(2 * (seats + 1), grismold.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static IEnumerable<Permanent> Tokens(Player player, CardSubtype subtype) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken && card.HasSubtype(subtype));
}
