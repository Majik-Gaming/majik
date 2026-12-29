using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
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
        game.SetAgent(you, MakeBot(you, clientBot, 76));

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
        game.SetAgent(you, MakeBot(you, clientBot, 95));
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 40, stackDepthLimit: null);

        await game.RunTurnAsync(you);

        Assert.InRange(moves.Count(move => ReferenceEquals(move.Card, bearer) && move.ToZone == ZoneType.Graveyard), 0, 1);
        Assert.True(bearer.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BothBotsTradeOrChumpWithTheCreatureThatReturns(bool clientBot, bool chump)
    {
        using var game = Table(4);
        var you = game.Alice;
        var foe = game.Bob;
        if (chump)
        {
            you.LoseLife(you.LifeTotal - 3);
            game.Place(you, "Grizzly Bears");
        }
        var bearer = (Permanent)game.Place(you, "Safehold Elite");
        var attacker = (Permanent)game.Place(foe, chump ? "Vastwood Gorger" : "Isamaru, Hound of Konda");
        game.Script(foe).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, you)]));
        game.SetAgent(you, MakeBot(you, clientBot, 172));

        await game.RunTurnAsync(foe);

        Assert.True(bearer.IsPresentOnBattlefield);
        Assert.Equal(1, bearer.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(chump ? ZoneType.Battlefield : ZoneType.Graveyard, attacker.Zone);
        Assert.False(you.HasLost);
    }

    [Theory]
    [InlineData("Kitchen Finks", "Wyrm's Crossing Patrol", "Barging Sergeant", 31)]
    [InlineData("Safehold Elite", "Caller of the Pack", "Enraged Revolutionary", 82)]
    public async Task SeededFourSeatBotTableFinishes(string persist, string myriad, string attacker, int seed)
    {
        using var game = Table(4, seed);
        using var faults = EngineDiagnostics.Collect();
        var you = game.Alice;
        game.Place(you, persist);
        var source = (Permanent)game.Place(you, myriad);
        game.Place(you, attacker);
        var attacks = game.Record<CreatureAttacksEvent>();
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, MakeBot(player, i % 2 == 0, seed + i));
            if (player != you) player.LoseLife(player.LifeTotal - 5);
        }

        var result = await game.PlayOnAsync(you, turn: 3, lastTurn: 18).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.Same(you, result.Winner);
        Assert.Contains(attacks, attack => ReferenceEquals(attack.Attacker, source));
    }

    private static IPlayerAgent MakeBot(Player player, bool clientBot, int seed) => clientBot
        ? BotSeat.Create(player, "Default", seed, "heuristic")
        : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe());
}
