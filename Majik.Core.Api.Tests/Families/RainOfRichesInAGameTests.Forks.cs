using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// A copy of the game (the bot's search, a replay) and the turn's history: what has been cast with Treasure mana is
/// copied with its seats remapped, floating Treasure mana still is Treasure mana, and pending cascades are the copy's own
/// (CR 601.2i, 702.85a).
/// </summary>
public sealed partial class RainOfRichesInAGameTests
{
    private static SandboxGame Fork(IReadOnlyList<Player> players, GameServices services) =>
        SandboxGame.From(players, new GameRandom(3), _ => SayingYes(), services.Stack, services.TurnState, services.Cards);

    private static ScriptedAgent SayingYes()
    {
        var agent = new ScriptedAgent { PlainAnswers = true };
        for (var i = 0; i < 6; i++) agent.QueueYesNo(true);
        return agent;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyReadsTheTurnsCastsAndTheFloatingManaOfItsOwnSeats(bool alreadyCast)
    {
        using var game = NewTable(3, Lions, "Forest", "Plains");
        var you = game.Alice;
        game.Place(you, Rain);
        if (alreadyCast)
        {
            await CastBearWithTreasureAsync(game, you);
            await ResolveSayingYes(game, you, 1);
        }
        var bear = game.Place(you, Bear, ZoneType.Hand);
        await FloatTreasureAsync(game, you, ManaColor.Green);
        game.AddMana(you, "1");

        var copy = Fork(game.Players, game.Services);
        using (copy.Driver.Open())
        {
            var mine = copy.State.PlayerFor(you);
            copy.Game.Services.TurnState.HasCastWithTreasureMana(mine).Should().Be(alreadyCast);
            (await copy.Driver.ActAsync(mine, new PriorityAction.CastSpell(copy.State.CardMap[bear.InstanceId], [])))
                .Should().BeTrue();
            copy.Game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>()
                .Count(trigger => trigger.KeywordName == "Cascade").Should().Be(alreadyCast ? 0 : 1);
        }

        game.Services.TurnState.HasCastWithTreasureMana(you).Should().Be(alreadyCast, "the copy's cast is not this game's");
        you.ManaPool.Total.Should().Be(2);
    }

    // Two instances waiting and then on the stack are built again for the copy, which answers them on its own.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeveralCascadesResolveInACopyWithoutChangingTheGame(bool onTheStack)
    {
        using var game = NewTable(Bear, Lions, "Forest", "Plains");
        var you = game.Alice;
        game.Place(you, Rain);
        game.Place(you, Rain);
        await CastBearWithTreasureAsync(game, you);
        if (onTheStack)
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(
                you, game.Players.ToDictionary(p => p, p => (IPlayerAgent)game.Script(p)), game.Context());
        Cascades(game).Should().HaveCount(2);

        var copy = Fork(game.Players, game.Services);
        var casts = new List<SpellCastEvent>();
        copy.Bus.Subscribe<SpellCastEvent>(casts.Add);
        using (copy.Driver.Open())
            await copy.Driver.PriorityRoundAsync();

        casts.Should().HaveCount(1, "the first finds Savannah Lions below the Bear; Bears cost as much and are passed over");
        Cascades(game).Should().HaveCount(2, "the game the copy was made from has not resolved them");
        you.Zones.Library.Count.Should().Be(4);
    }
}
