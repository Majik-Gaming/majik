using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The rider when the entry itself is countered, when no end step comes, when the move is replaced, and what the
/// bots give up for it.</summary>
public sealed partial class HandEntryEndStepInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACounteredLandfallTriggerPutsNothingInAndLeavesNoDelayedAbility(int seats)
    {
        using var game = Open(seats);
        PlaceWatcher(game);
        var held = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var stifle = game.Place(game.Bob, "Stifle", ZoneType.Hand);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.AddMana(game.Bob, "U");
            game.Script(game.Bob).QueueTargets([Assert.Single(game.Services.Stack.TargetableEntries())]);
            return new PriorityAction.CastSpell(stifle, []);
        });
        game.Enter(game.Alice, "Forest");

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, stifle.Zone);
        Assert.Equal(ZoneType.Hand, held.Zone);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
    }

    /// <summary>CR 513.2, 603.7b, 725.1: a turn that ends without an end step leaves the ability waiting for the next one, of
    /// whichever turn follows.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ATurnWithoutAnEndStepLeavesItWaiting(int seats, bool extraTurn)
    {
        using var game = Open(seats);
        var you = game.Alice;
        PlaceWatcher(game);
        var land = game.Place(you, "Forest", ZoneType.Hand);
        var entrant = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var stop = game.Place(you, "Time Stop", ZoneType.Hand);
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.PlayLand(land));
        game.Script(you).QueueFromHand(entrant);
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ => PriorityAction.Pass);
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.AddMana(you, "CCCCUU");
            return new PriorityAction.CastSpell(stop, []);
        });

        await game.RunTurnAsync(you);
        Assert.Equal(ZoneType.Exile, stop.Zone);
        Assert.True(entrant.IsPresentOnBattlefield);
        Assert.True(entrant.HasEffectiveKeyword("Haste"));

        var draws = game.Record<CardDrawnEvent>();
        await game.RunTurnAsync(extraTurn ? you : game.Bob, 3);
        Assert.Same(entrant, you.Zones.Library.CardsView[^1]);
        // Their own turn also has its draw step.
        Assert.Equal(extraTurn ? 2 : 1, draws.Count(draw => draw.Player == you));
    }

    /// <summary>CR 603.12, 614.6: exiled instead, it was not put into a library.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnEntrantExiledInsteadEarnsNoDraw(int seats)
    {
        using var game = Open(seats);
        PlaceWatcher(game);
        var entrant = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(entrant);
        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        game.Services.Replacements.Register(new UnearthExileReplacement(entrant));
        var draws = game.Record<CardDrawnEvent>();

        await game.BeginStepAsync(StepStateType.End);

        Assert.Equal(ZoneType.Exile, entrant.Zone);
        Assert.Empty(draws);
    }

    /// <summary>The entrant is lost at the end step for one card. A creature that can do nothing before then stays in the hand
    /// unless it is worth no more than that card; one that can attack goes in.</summary>
    [Theory]
    [InlineData(false, false, "Craw Wurm", null)]
    [InlineData(true, false, "Craw Wurm", null)]
    [InlineData(true, true, "Craw Wurm", "Craw Wurm")]
    [InlineData(false, false, "Craw Wurm,Grizzly Bears", "Grizzly Bears")]
    [InlineData(true, false, "Hill Giant,Grizzly Bears", "Grizzly Bears")]
    public async Task TheBotsKeepACreatureThatWouldBeGivenUpForNothing(bool ownTurn, bool openAttack, string hand, string? expected)
    {
        foreach (var shipped in new[] { true, false })
        {
            using var game = Open(2);
            var you = game.Alice;
            game.SetTurn(ownTurn ? you : game.Bob);
            PlaceWatcher(game);
            if (!openAttack) game.Place(game.Bob, "Hill Giant");
            var held = hand.Split(',').Select(name => game.Place(you, name, ZoneType.Hand)).ToList();
            game.SetAgent(you, shipped ? BotSeat.Create(you, "Default", 618, "heuristic") : new HeuristicBotAgent());
            game.Enter(you, "Forest");

            await game.ResolveAsync();

            Assert.Equal(expected, held.SingleOrDefault(card => card.IsPresentOnBattlefield)?.Name);
        }
    }
}
