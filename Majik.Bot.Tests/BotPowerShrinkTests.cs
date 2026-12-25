using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>"Target creature gets -2/-0 until end of turn" in a bot's hands (<see cref="TurnChangePolicy"/>, project
/// 352984886): it is for an opposing creature the bot fights, never for its own.</summary>
public sealed class BotPowerShrinkTests
{
    private static readonly string[] Deck = [.. Enumerable.Repeat("Forest", 12)];

    private static IPlayerAgent Bot(TestGame game, Player player, bool client) =>
        client ? new BotPlayerAgent(player, new BotConfig("Default")) : new HeuristicBotAgent();

    private static TestGame Table(string card, out Permanent source)
    {
        var game = new TestGame(new TestSeat(Deck: Deck), new TestSeat(Deck: Deck));
        source = (Permanent)game.Place(game.Alice, card);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island");
        return game;
    }

    // The attacker has hexproof, so the only creature it could shrink is the bot's own creature.
    [Theory]
    [InlineData("Saltfield Recluse", true)]
    [InlineData("Aquus Steed", true)]
    [InlineData("Wilderness Hypnotist", true)]
    [InlineData("Saltfield Recluse", false)]
    [InlineData("Aquus Steed", false)]
    [InlineData("Wilderness Hypnotist", false)]
    public async Task ItsOwnBlockerIsNotShrunk(string card, bool client)
    {
        using var game = Table(card, out var source);
        var elf = (Creature)game.Place(game.Alice, "Garruk's Companion");
        foreach (var mine in new[] { source, elf }) mine.ClearSummoningSickness();
        AttackedByABogle(game);
        game.SetAgent(game.Alice, Bot(game, game.Alice, client));
        var used = Uses(game, source);

        await game.RunTurnAsync(game.Bob);

        used.Should().BeEmpty();
        game.Bob.Zones.Graveyard.GetCards().Should().ContainSingle(card => card.Name == "Slippery Bogle", "it was fought at full power");
    }

    // A creature that stays home fights nobody, so nothing is spent on it.
    [Theory]
    [InlineData("Saltfield Recluse", true)]
    [InlineData("Wilderness Hypnotist", true)]
    [InlineData("Saltfield Recluse", false)]
    [InlineData("Wilderness Hypnotist", false)]
    public async Task ACreatureOutsideTheCombatIsLeftAlone(string card, bool client)
    {
        using var game = Table(card, out var source);
        var elf = (Creature)game.Place(game.Alice, "Garruk's Companion");
        foreach (var mine in new[] { source, elf }) mine.ClearSummoningSickness();
        var home = (Creature)game.Place(game.Bob, "Llanowar Elves");
        home.Tap();
        AttackedByABogle(game);
        game.SetAgent(game.Alice, Bot(game, game.Alice, client));
        var used = Uses(game, source);

        await game.RunTurnAsync(game.Bob);

        used.Should().BeEmpty();
    }

    // The attacker that would hit the bot is the one worth a tap (CR 510.1a).
    [Theory]
    [InlineData("Saltfield Recluse", true)]
    [InlineData("Wilderness Hypnotist", true)]
    [InlineData("Saltfield Recluse", false)]
    [InlineData("Wilderness Hypnotist", false)]
    public async Task AnAttackerIsShrunkAsItAttacksTheBot(string card, bool client)
    {
        using var game = Table(card, out var source);
        source.ClearSummoningSickness();
        var attacker = (Creature)game.Place(game.Bob, "Garruk's Companion");
        game.Place(game.Bob, "Colossal Dreadmaw");
        attacker.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Alice)]));
        game.SetAgent(game.Alice, Bot(game, game.Alice, client));
        var used = Uses(game, source);

        await game.RunTurnAsync(game.Bob);

        used.Should().ContainSingle().Which.Should().Be(StepStateType.DeclareBlockers);
        game.Alice.LifeTotal.Should().Be(19);
    }

    private static void AttackedByABogle(TestGame game)
    {
        var bogle = (Creature)game.Place(game.Bob, "Slippery Bogle");
        bogle.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(bogle, game.Alice)]));
    }

    private static List<StepStateType?> Uses(TestGame game, Permanent source)
    {
        var steps = new List<StepStateType?>();
        game.Services.EventBus.Subscribe<AbilityActivatedEvent>(e =>
        {
            if (ReferenceEquals(e.Ability.Source, source)) steps.Add(game.Context().CurrentPhase);
        });
        return steps;
    }
}
