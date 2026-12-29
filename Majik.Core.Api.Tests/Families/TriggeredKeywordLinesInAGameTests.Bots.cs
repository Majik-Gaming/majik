using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TriggeredKeywordLinesInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAttackWithMentorMyriadAndDethrone(bool clientBot)
    {
        using var game = Table(4);
        var you = game.Alice;
        var mentor = (Permanent)game.Place(you, "Barging Sergeant");
        var myriad = (Permanent)game.Place(you, "Wyrm's Crossing Patrol");
        var dethrone = (Permanent)game.Place(you, "Enraged Revolutionary");
        var attacks = game.Record<CreatureAttacksEvent>();
        var moves = game.Record<CardMovedEvent>();
        game.SetAgent(you, clientBot
            ? BotSeat.Create(you, "Default", 76, "heuristic")
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe()));

        await game.RunTurnAsync(you);

        Assert.Contains(attacks, attack => ReferenceEquals(attack.Attacker, mentor));
        Assert.Contains(attacks, attack => ReferenceEquals(attack.Attacker, myriad));
        Assert.Contains(attacks, attack => ReferenceEquals(attack.Attacker, dethrone));
        Assert.True(dethrone.Counters.Count(CounterType.PlusOnePlusOne) >= 1);
        Assert.Equal(2, dethrone.Counters.Count(CounterType.PlusOnePlusOne) + myriad.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, moves.Count(move => move.ToZone == ZoneType.Exile && move.Card is Permanent { IsToken: true }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsFinishTheirTurnWithARepeatablePersistSacrifice(bool clientBot)
    {
        using var game = Table(4);
        var you = game.Alice;
        var bearer = (Permanent)game.Place(you, "Safehold Elite");
        game.Place(you, "Viscera Seer");
        game.Place(you, "Solemnity");
        CountersService.Add(bearer, CounterType.MinusOneMinusOne);
        Assert.Equal(0, bearer.Counters.Count(CounterType.MinusOneMinusOne));
        var moves = game.Record<CardMovedEvent>();
        game.SetAgent(you, clientBot
            ? BotSeat.Create(you, "Default", 95, "heuristic")
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe()));
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 40, stackDepthLimit: null);

        await game.RunTurnAsync(you);

        Assert.InRange(moves.Count(move => ReferenceEquals(move.Card, bearer) && move.ToZone == ZoneType.Graveyard), 0, 1);
        Assert.True(bearer.IsPresentOnBattlefield);
    }
}
