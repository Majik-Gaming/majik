using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed partial class AttackingTokenBatchBotTests
{
    [Fact]
    public void TheForecastStartsAnAttackWhenTheBotControlsTheRegisteredReward()
    {
        using var game = new TestGame();
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        bear.ClearSummoningSickness();
        game.Place(game.Bob, "Rite of Ascension");
        var request = new AttackRequest(game.Alice, [bear], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var context = game.Context(game.Alice).Declaring(request);
        var empty = new CombatPlan([]);

        Assert.Same(empty, AttackingTokenPolicy.Improve(context, empty));

        game.Place(game.Alice, "Rite of Ascension");
        var attack = Assert.Single(AttackingTokenPolicy.Improve(context, empty).Attackers);
        Assert.Same(bear, attack.Attacker);
        Assert.Same(game.Bob, attack.DefendingPlayerOrPlaneswalker);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAimTheBatchAtAnUnblockableKill(bool desktop)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Mountain", 12)]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        game.Place(game.Alice, "Rite of Ascension");
        ((Permanent)game.Place(game.Alice, "Grizzly Bears")).ClearSummoningSickness();
        ((Permanent)game.Place(game.Alice, "Grizzly Bears")).ClearSummoningSickness();
        game.Place(game.Bob, new Creature("Unhelpful Defender", "", 0, 6));
        game.Place(game.Carol, "Propaganda");
        game.Carol.LoseLife(18);
        game.SetAgent(game.Alice, desktop
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 19))
            : new HeuristicBotAgent());
        var aims = new List<Guid>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Battlefield && e.Card is Permanent { IsToken: true } token)
                aims.Add(Assert.IsType<Attack>(game.Game.Combat!.AttackOf(token)).Target.DefendingPlayer);
        });

        await game.RunTurnAsync(game.Alice);

        Assert.NotEmpty(aims);
        Assert.Equal(game.Carol.Id, aims[0]);
        Assert.True(game.Carol.HasLost);
    }
}
