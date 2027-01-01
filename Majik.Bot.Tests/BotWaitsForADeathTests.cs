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

    /// <summary>CR 603.10a: "a permanent you controlled left" needs one of the bot's own to die, so it waits for combat
    /// only when a blocker could kill an attacker of its.</summary>
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnEntryThatAsksForADepartureWaitsOnlyForABlockerThatKills(bool clientBot, int seats)
    {
        foreach (var (blocker, waits) in new[] { ("Wall of Stone", false), ("Hill Giant", true) })
        {
            using var game = Table(clientBot, seats, "Forest");
            ((Permanent)game.Place(game.Alice, "Grizzly Bears")).ClearSummoningSickness();
            foreach (var opponent in game.Players.Skip(1)) game.Place(opponent, blocker);
            for (var i = 0; i < 3; i++) game.Place(game.Alice, "Forest");
            var elite = game.Place(game.Alice, "Silkweaver Elite", ZoneType.Hand);
            StepStateType? cast = null;
            game.Services.EventBus.Subscribe<SpellCastEvent>(_ => cast ??= game.Context().CurrentPhase);

            await game.RunTurnAsync(game.Alice);

            Assert.True(elite.Zone != ZoneType.Hand, blocker);
            Assert.Equal(waits ? StepStateType.PostCombatMain : StepStateType.PreCombatMain, cast);
        }
    }

    /// <summary>The mana is kept over combat: a cheaper creature does not take it from the one that waits.</summary>
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ACheaperCreatureDoesNotTakeTheManaBeforeCombat(bool clientBot, int seats)
    {
        using var game = Table(clientBot, seats, "Swamp");
        ((Permanent)game.Place(game.Alice, "Craw Wurm")).ClearSummoningSickness();
        foreach (var opponent in game.Players.Skip(1)) game.Place(opponent, "Wall of Stone");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Swamp");
        var corpse = game.Place(game.Alice, "Walking Corpse", ZoneType.Hand);
        var dancer = game.Place(game.Alice, "Wakedancer", ZoneType.Hand);
        var casts = new List<(string Card, StepStateType? Phase)>();
        game.Services.EventBus.Subscribe<SpellCastEvent>(e => casts.Add((e.Spell.Card.Name, game.Context().CurrentPhase)));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal([("Wakedancer", StepStateType.PostCombatMain)], casts);
        Assert.NotEqual(ZoneType.Hand, dancer.Zone);
        Assert.Equal(ZoneType.Hand, corpse.Zone);
    }

    private static TestGame Table(bool clientBot, int seats, string land)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat(land, 10)]);
        var game = new TestGame(alice: Seat(), bob: Seat(), carol: seats > 2 ? Seat() : null,
            dave: seats > 3 ? Seat() : null);
        foreach (var player in game.Players)
            game.SetAgent(player, clientBot ? new BotPlayerAgent(player, new BotConfig("Default")) : new HeuristicBotAgent());
        return game;
    }
}
