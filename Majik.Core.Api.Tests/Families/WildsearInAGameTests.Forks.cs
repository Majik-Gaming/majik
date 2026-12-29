using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// A copy of the game (the bot's search, a replay) and the cascade of a cast: the grant is read from the copy's own
/// battlefield, and a firing waiting or on the stack is built again for the copy's own spell and seat, with the mana value
/// the spell had as it was cast, so it resolves there as it would here (CR 702.85a, 608.2h).
/// </summary>
public sealed partial class WildsearInAGameTests
{
    private static SandboxGame Fork(IReadOnlyList<Player> players, GameServices services) =>
        SandboxGame.From(players, new GameRandom(3), _ => SayingYes(), services.Stack, services.TurnState, services.Cards);

    // Each seat of a copy says yes to the cascade offers it is asked.
    private static ScriptedAgent SayingYes()
    {
        var agent = new ScriptedAgent { PlainAnswers = true };
        for (var i = 0; i < 4; i++) agent.QueueYesNo(true);
        return agent;
    }

    private static Task<bool> StackWaiting(TestGame game) => game.Services.Triggers.PutPendingTriggersOnStackAsync(
        game.Alice, game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFiringWaitingOrOnTheStackResolvesInACopyWithTheManaValueItWasCastFor(bool onTheStack)
    {
        using var game = NewTable("Forest", Courser, Lions, "Plains");
        var you = game.Alice;
        game.Place(you, Wildsear);
        var spell = (Card)game.Place(you, Massacre, ZoneType.Hand);
        await ScenarioKit.CastForX(game, you, spell, 2, "2BB");
        if (onTheStack) await StackWaiting(game);
        Cascades(game).Should().ContainSingle();

        var copy = Fork(game.Players, game.Services);
        var casts = new List<SpellCastEvent>();
        copy.Bus.Subscribe<SpellCastEvent>(casts.Add);
        using (copy.Driver.Open())
        {
            await copy.Driver.PriorityRoundAsync();
            var mine = copy.State.PlayerFor(you);
            CastNames(casts).Should().Equal([Courser], "X = 2 made the spell's mana value 4, as it was cast, in the copy too");
            Names(mine.Zones.Battlefield.GetCards()).Should().Contain([Wildsear, Courser]);
        }

        Cascades(game).Should().ContainSingle("the game the copy was made from has not resolved it");
        LibraryOf(you).Should().Equal("Forest", Courser, Lions, "Plains");
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();
        BattlefieldOf(you).Should().Contain(Courser);
    }

    [Fact]
    public async Task ACopyAndItsNestedCopyReadTheirOwnBattlefieldForTheGrant()
    {
        using var game = NewTable("Forest", Lions, "Plains");
        var you = game.Alice;
        var wildsear = game.Place(you, Wildsear);
        var first = game.Place(you, Anthem, ZoneType.Hand);
        game.AddMana(you, "GW");

        var copy = Fork(game.Players, game.Services);
        ScenarioKit.Leave(game, wildsear);
        using (copy.Driver.Open())
        {
            var mine = copy.State.PlayerFor(you);
            var anthem = copy.State.CardMap[first.InstanceId];
            var registered = Assert.Single(copy.Game.Services.Effects.SpellKeywordGrants ?? []);
            Assert.Same(copy.State.CardMap[wildsear.InstanceId], registered.Source);
            Assert.True(registered.Source.HasAttachedAbility(registered.Ability));
            Assert.Same(copy.Game, mine.Game);
            (await copy.Driver.ActAsync(mine, new PriorityAction.CastSpell(anthem, []))).Should().BeTrue();
            copy.Game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>()
                .Should().ContainSingle(trigger => trigger.KeywordName == "Cascade", "the copy still has its Wildsear");

            var nested = Fork(copy.Game.Players, copy.Game.Services);
            using (nested.Driver.Open())
            {
                var nestedMine = nested.State.PlayerFor(mine);
                var casts = new List<SpellCastEvent>();
                nested.Bus.Subscribe<SpellCastEvent>(casts.Add);
                await nested.Driver.PriorityRoundAsync();
                CastNames(casts).Should().Equal([Lions], "the firing was carried from the copy into its copy");
                Names(nestedMine.Zones.Battlefield.GetCards()).Should().Contain([Wildsear, Anthem, Lions]);
            }
        }

        (await game.CastAsync(you, first)).Should().BeTrue();
        Cascades(game).Should().BeEmpty("the game itself has lost its Wildsear");
    }
}
