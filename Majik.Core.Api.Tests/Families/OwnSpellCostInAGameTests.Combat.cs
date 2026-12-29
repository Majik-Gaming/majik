using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OwnSpellCostInAGameTests
{
    [Theory]
    [InlineData(1, "{2}{R}")]
    [InlineData(2, "{1}{R}")]
    [InlineData(4, "{R}")]
    public async Task AttackersChangeThePriceAndTheSpellDealsFive(int attackers, string mana)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island", "Island"]), carol: new(), dave: new());
        var spell = game.Place(game.Alice, "Witchstalker Frenzy", ZoneType.Hand);
        var target = game.Place(game.Carol, "Spined Wurm");
        var crew = Enumerable.Range(0, attackers).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([.. crew.Select(card => new AttackerDeclaration(card, game.Bob))]));
        Assert.Equal("{3}{R}", Quote(game, spell));
        var damage = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            Assert.Equal(mana, Quote(game, spell));
            game.AddMana(game.Alice, SpellLines.Mana(mana));
            game.Script(game.Alice).QueueTargets([target]);
            return new PriorityAction.CastSpell(spell, []);
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Equal(5, Assert.Single(damage, hit => hit.TargetCard == target).Amount);
        Assert.Equal(4, Majik.Core.Cards.CurrentCharacteristics.ManaValue(spell));
        // Starting the next turn clears the attackers even if their cards are still around.
        await game.RunTurnAsync(game.Alice, turn: 3);
        var next = game.Place(game.Alice, "Witchstalker Frenzy", ZoneType.Hand);
        Assert.Equal("{3}{R}", Quote(game, next));
    }

    // "Each creature that attacked this turn" is anyone's; "each creature you attacked with this turn" is the caster's.
    [Fact]
    public async Task AnotherPlayersAttackersLowerOnlyThePriceThatCountsEveryCreature()
    {
        using var game = new TestGame(new TestSeat(), bob: new TestSeat(Deck: ["Island", "Island"]), carol: new(), dave: new());
        var anyones = game.Place(game.Alice, "Witchstalker Frenzy", ZoneType.Hand);
        var yours = game.Place(game.Alice, "Search Party Captain", ZoneType.Hand);
        var crew = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToArray();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([.. crew.Select(card => new AttackerDeclaration(card, game.Carol))]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Equal("{1}{R}", Quote(game, anyones));
            Assert.Equal("{3}{W}", CostReduction.GetEffectiveCost(yours, game.Alice).ToBraceString());
            game.AddMana(game.Alice, "1R");
            game.Script(game.Alice).QueueTargets([crew[0]]);
            return new PriorityAction.CastSpell(anyones, []);
        });

        await game.RunTurnAsync(game.Bob);

        Assert.Equal(ZoneType.Graveyard, anyones.Zone);
        Assert.Equal(ZoneType.Graveyard, crew[0].Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsCastFrenzyAfterCombatWithTheManaTheyActuallyHave(bool clientBot)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest", "Forest"]), carol: new(), dave: new(), seed: 412);
        var spell = game.Place(game.Alice, "Witchstalker Frenzy", ZoneType.Hand);
        game.Place(game.Alice, "Juggernaut");
        game.Place(game.Alice, "Juggernaut");
        var firstLand = (Land)game.Place(game.Alice, "Mountain");
        var secondLand = (Land)game.Place(game.Alice, "Mountain");
        ((Permanent)game.Place(game.Carol, "Spined Wurm")).Tap();
        StepStateType? step = null, castAt = null;
        string? afterCombat = null;
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            step = e.StepType;
            if (step == StepStateType.BeginningOfCombat)
            {
                firstLand.Tap();
                secondLand.Tap();
            }
            if (step == StepStateType.PostCombatMain)
            {
                firstLand.Untap();
                secondLand.Untap();
                afterCombat = Quote(game, spell);
            }
        });
        game.Services.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (e.Spell.Card == spell) castAt = step;
        });
        game.SetAgent(game.Alice, clientBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Burn", PrioritySearchEnabled: false))
            : new HeuristicBotAgent());

        await game.RunTurnAsync(game.Alice);

        Assert.Equal("{1}{R}", afterCombat);
        Assert.Equal(StepStateType.PostCombatMain, castAt);
        Assert.True(firstLand.IsTapped);
        Assert.True(secondLand.IsTapped);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }
}
