using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>CR 603.4: a creature whose entry asks whether something died or left this turn is cast after combat when
/// combat can still make that so, and at once when it cannot, for both bots in real games.</summary>
public sealed class BotWaitsForADeathTests
{
    public static TheoryData<bool, int> Bots => new() { { true, 2 }, { true, 4 }, { false, 2 }, { false, 4 } };

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnEntryThatAsksForADeathIsCastAfterCombatOnlyWhenCombatCanBringOne(bool clientBot, int seats)
    {
        foreach (var blockers in new[] { true, false })
        {
            TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Swamp", 10)]);
            using var game = new TestGame(alice: Seat(), bob: Seat(), carol: seats > 2 ? Seat() : null,
                dave: seats > 3 ? Seat() : null);
            foreach (var player in game.Players)
                game.SetAgent(player, clientBot ? new BotPlayerAgent(player, new BotConfig("Default")) : new HeuristicBotAgent());
            ((Permanent)game.Place(game.Alice, "Craw Wurm")).ClearSummoningSickness();
            if (blockers)
                foreach (var opponent in game.Players.Skip(1))
                    game.Place(opponent, "Wall of Stone");
            for (var i = 0; i < 3; i++) game.Place(game.Alice, "Swamp");
            var dancer = game.Place(game.Alice, "Wakedancer", ZoneType.Hand);
            StepStateType? cast = null;
            game.Services.EventBus.Subscribe<SpellCastEvent>(_ => cast ??= game.Context().CurrentPhase);

            await game.RunTurnAsync(game.Alice);

            Assert.True(dancer.Zone != ZoneType.Hand, $"blockers: {blockers}");
            Assert.Equal(blockers ? StepStateType.PostCombatMain : StepStateType.PreCombatMain, cast);
        }
    }
}
