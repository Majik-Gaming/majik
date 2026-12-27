using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed partial class AttackingTokenBatchBotTests
{
    // The tokens enter tapped (CR 110.5b), so they don't replace the blocker the attack takes away.
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, false, true)]
    public void TheForecastKeepsABlockerHomeWhileAnOpponentCanKill(bool vigilant, bool lethal, bool safe)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Mountain", 12)]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        game.Place(game.Alice, "Rite of Ascension");
        var wall = (Permanent)game.Place(game.Alice, new Creature("Held Blocker", "", 1, 5));
        if (vigilant) wall.AddAbility(new KeywordAbility("Vigilance", wall, game.Alice));
        wall.ClearSummoningSickness();
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        giant.ClearSummoningSickness();
        game.Alice.LoseLife(safe ? 0 : 18);
        if (lethal)
        {
            foreach (var other in new[] { game.Carol, game.Players[3] }) game.Game.Leave(other, LeaveReason.Conceded);
            game.Bob.LoseLife(19);
            giant.Tap();
        }
        var request = new AttackRequest(game.Alice, [wall], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var context = game.Context(game.Alice).Declaring(request);

        var plan = AttackingTokenPolicy.Improve(context, new CombatPlan([]));

        Assert.Equal(vigilant || lethal || safe ? 1 : 0, plan.Attackers.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NeitherBotSendsItsLastBlockerForTheTokens(bool desktop)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Mountain", 12)]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        game.Place(game.Alice, "Rite of Ascension");
        ((Permanent)game.Place(game.Alice, new Creature("Held Blocker", "", 1, 5))).ClearSummoningSickness();
        ((Permanent)game.Place(game.Bob, "Hill Giant")).ClearSummoningSickness();
        game.Alice.LoseLife(18);
        game.SetAgent(game.Alice, desktop
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 19))
            : new HeuristicBotAgent());
        var declared = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Empty(declared);
    }
}
