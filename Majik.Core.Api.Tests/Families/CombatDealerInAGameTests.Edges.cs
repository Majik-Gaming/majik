using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatDealerInAGameTests
{
    /// <summary>A bot that will block the only attacker keeps the spell: no damage would reach it (CR 510.1c).</summary>
    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task BotsKeepTheSpellWhenTheyBlockTheOnlyAttacker(string strategy)
    {
        using var game = NewTable(2);
        var you = game.Alice;
        var foe = game.Bob;
        var attacker = Attacker(game);
        game.Place(you, "Colossal Dreadmaw");
        var spell = game.Place(you, Card, ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(you, "Plains");
        game.SetAgent(you, Majik.Bot.BotSeat.Create(you, "Burn", 1, strategy));
        game.Script(foe).QueueAttackers(new CombatPlan([new(attacker, you)]));

        await game.RunTurnAsync(foe);

        // The search may choose to take the hit instead, and then the spell is well spent.
        var blocked = you.LifeTotal == 20;
        if (strategy == "heuristic") Assert.True(blocked);
        Assert.Equal(blocked ? ZoneType.Hand : ZoneType.Graveyard, spell.Zone);
        Tokens(you, blocked ? 0 : 1);
    }

    /// <summary>One watcher already destroys every dealer, so a second copy is worth keeping (CR 603.7b).</summary>
    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task BotsKeepASecondCopyWhileOneIsWatching(string strategy)
    {
        using var game = NewTable(2);
        var you = game.Alice;
        var foe = game.Bob;
        var attacker = Attacker(game);
        Card[] spells = [game.Place(you, Card, ZoneType.Hand), game.Place(you, Card, ZoneType.Hand)];
        for (var i = 0; i < 8; i++) game.Place(you, "Plains");
        game.SetAgent(you, Majik.Bot.BotSeat.Create(you, "Burn", 1, strategy));
        game.Script(foe).QueueAttackers(new CombatPlan([new(attacker, you)]));

        await game.RunTurnAsync(foe);

        Assert.Equal(ZoneType.Graveyard, attacker.Zone);
        Assert.Single(spells, spell => spell.Zone == ZoneType.Hand);
        Tokens(you, 1);
    }

    /// <summary>Each damage step gives its own hits (CR 510.4). A spell that resolves after the first step watches only
    /// the second (CR 603.7a).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachDamageStepIsWatchedFromTheMomentTheSpellResolves(bool afterFirstStrike)
    {
        using var game = NewTable(4);
        var you = game.Alice;
        var foe = game.Bob;
        var early = Attacker(game, "First strike");
        var late = Attacker(game);
        var spell = game.Place(you, Card, ZoneType.Hand);
        game.Script(foe).QueueAttackers(new CombatPlan([new(early, you), new(late, you)]));
        game.Script(you).QueuePriorityAt(afterFirstStrike ? StepStateType.CombatDamage : StepStateType.DeclareBlockers, _ =>
        {
            Assert.Equal(afterFirstStrike ? 19 : 20, you.LifeTotal);
            game.AddMana(you, "CCCW");
            return new PriorityAction.CastSpell(spell, []);
        });

        await game.RunTurnAsync(foe);

        Assert.Equal(18, you.LifeTotal);
        Assert.Equal(afterFirstStrike ? ZoneType.Battlefield : ZoneType.Graveyard, early.Zone);
        Assert.Equal(ZoneType.Graveyard, late.Zone);
        Tokens(you, afterFirstStrike ? 1 : 2);
    }

    /// <summary>Regeneration replaces the destruction and the token still comes (CR 608.2c, 701.19a).</summary>
    [Fact]
    public async Task ARegeneratedDealerStaysAndTheTokenComes()
    {
        using var game = NewTable(4);
        var you = game.Alice;
        var dealer = (Creature)Attacker(game);
        dealer.AddRegenerationShield();
        await ScenarioKit.Cast(game, you, Card, "CCCW");
        await game.ResolveAsync();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(dealer, you)]));

        await game.RunTurnAsync(game.Bob);

        Assert.Equal(ZoneType.Battlefield, dealer.Zone);
        Assert.True(dealer.IsTapped);
        Assert.False(dealer.HasRegenerationShield);
        Tokens(you, 1);
    }

    /// <summary>A hit on a planeswalker you control isn't a hit on you (CR 508.1b, 510.1b).</summary>
    [Fact]
    public async Task AnAttackOnYourPlaneswalkerIsNotAHitOnYou()
    {
        using var game = NewTable(4);
        var you = game.Alice;
        var walker = (Permanent)game.Place(you, "Jace Beleren");
        var onWalker = Attacker(game);
        var onCarol = Attacker(game);
        var onYou = Attacker(game);
        await ScenarioKit.Cast(game, you, Card, "CCCW");
        await game.ResolveAsync();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(onWalker, walker), new(onCarol, game.Carol), new(onYou, you)]));

        await game.RunTurnAsync(game.Bob);

        Assert.Equal((19, 19), (you.LifeTotal, game.Carol.LifeTotal));
        Assert.Equal(ZoneType.Battlefield, onWalker.Zone);
        Assert.Equal(ZoneType.Battlefield, onCarol.Zone);
        Assert.Equal(ZoneType.Graveyard, onYou.Zone);
        Tokens(you, 1);
    }

    /// <summary>The attacker's player leaves with the firing on the stack: its creature is gone, the token still comes
    /// (CR 608.2c, 800.4a).</summary>
    [Fact]
    public async Task TheTokenComesWhenTheDealersPlayerHasLeft()
    {
        using var game = NewTable(4);
        var you = game.Alice;
        var dealer = Attacker(game);
        await ScenarioKit.Cast(game, you, Card, "CCCW");
        await game.ResolveAsync();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(dealer, you)]));
        game.Script(game.Bob).QueuePriorityAt(StepStateType.CombatDamage, view =>
        {
            Assert.IsType<RepeatingDelayedTriggeredAbility>(game.Services.Stack.Top);
            _ = game.Game.ConcedeWhenNextChecked(game.Bob);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Bob);

        Assert.True(game.Bob.HasLost);
        Assert.NotEqual(ZoneType.Battlefield, dealer.Zone);
        Tokens(you, 1);
    }
}
