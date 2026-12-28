using Majik.Bot;
using Majik.Bot.Probes;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedEntryOrAttackInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void StrictCommanderAdmissionAcceptsJanice(int seats)
    {
        var deck = new CommanderGateDeck("Commander fixture",
            [new(Janice, 1, IsCommander: true), new("Forest", 99)]);
        Assert.Empty(CommanderAdmission.Problems(deck, EmbeddedCardRepository.Shared, seats));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsUseThePublicCounterToAttackThroughABlocker(int seats, bool clientBot)
    {
        using var game = CommanderTable(seats, ["Forest", "Grizzly Bears"]);
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        Enter(game, commander, game.Alice);
        commander.ClearSummoningSickness();
        foreach (var opponent in game.Players.Skip(1))
        {
            var blocker = (Permanent)game.Place(opponent, "Hill Giant");
            game.Services.Effects.Register(PtEffects.BecomesPt(blocker, 2, 3));
        }

        IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
        var request = new AttackRequest(game.Alice, [commander], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var context = game.Context(game.Alice).Declaring(request);
        var unboosted = await bot.DeclareAttackersAsync(context, request.Eligible);
        Assert.Empty(unboosted.Attackers);

        game.Place(game.Alice, Janice);
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var boosted = await bot.DeclareAttackersAsync(context, request.Eligible);
        Assert.Same(commander, Assert.Single(boosted.Attackers).Attacker);
        Assert.Contains(boosted.Attackers[0].DefendingPlayerOrPlaneswalker, request.DefendersFor(commander));
        Assert.Null(request.Check(boosted));
        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        Assert.Equal(0, Count(commander));
    }
}
