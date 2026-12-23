using FluentAssertions;
using Majik.Bot.Evaluation;
using Majik.Bot.Heuristic;
using Majik.Bot.Search;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// CR 116.2b, 701.40b — turning a manifested creature card face up is a special action the bot is offered
/// at priority (#3914). It takes it when the creature underneath is the bigger body, and leaves it when not.
/// </summary>
[Trait("Category", "Guard")]
public sealed class TurnFaceUpPolicyTests
{
    private static Permanent Manifest(BotTestScenario s)
    {
        using var scope = s.Game.Game.EnterScope();
        return ManifestEffect.Resolve(s.Self, s.Game.Services.Zones)!;
    }

    [Fact]
    public void ItTurnsUpAManifestedCreatureWhoseBodyIsBigger()
    {
        var s = new BotTestScenario(deck: ["Kalonian Tusker", "Forest"]);
        var faceDown = Manifest(s);
        s.Game.AddMana(s.Self, "GG");

        var action = new PriorityPolicy(ArchetypeWeights.Default).Pick(s.Game.Context(s.Self), s.Self);

        action.Should().BeOfType<PriorityAction.TurnFaceUp>("a 3/3 for {G}{G} beats the 2/2 it is");
        ((PriorityAction.TurnFaceUp)action).Permanent.Should().BeSameAs(faceDown);
    }

    [Fact]
    public async Task SearchKeepsItsChoiceInBothDirections_EvenWhenTheHeuristicWouldPass()
    {
        var s = new BotTestScenario(deck: ["Memnite", "Forest"]);
        var live = Manifest(s);
        var ctx = s.Game.Context(s.Self);
        var offer = LegalActionEnumerator.ForPriority(ctx, s.Self).OfType<PriorityAction.TurnFaceUp>().Single();
        var copy = GameStateCloner.Clone(ctx.AllPlayers, ctx.Stack);
        var seat = copy.PlayerMap[s.Self];
        var sandbox = new GameContext(seat, copy.Players, copy.PlayerMap[ctx.ActivePlayer],
            ctx.TurnNumber, ctx.CurrentPhase, copy.Stack!);
        var agent = new SearchAgent(seat, [SimMove.FromPriorityAction(offer)]);
        var scripted = (PriorityAction.TurnFaceUp)await agent.ChoosePriorityActionAsync(sandbox);
        scripted.Permanent.Should().BeSameAs(copy.CardMap[live.InstanceId]).And.NotBeSameAs(live);
        var strategy = new SearchStrategy(new BotConfig("Burn", Strategy: "mcts"));
        var move = SimMove.FromPriorityAction(scripted);
        var action = strategy.RemapPriorityAction(move, ctx, s.Self);
        action.Should().Be(offer);
        (await s.Game.ActAsync(s.Self, action)).Should().BeTrue();
        scripted.Permanent.IsFaceDown.Should().BeTrue();
        strategy.RemapPriorityAction(move, ctx, s.Self).Should().NotBeOfType<PriorityAction.TurnFaceUp>();
    }

    [Fact]
    public async Task WhatItTurnsUpIsTheSamePermanentWithEverythingOnIt()
    {
        var s = new BotTestScenario(deck: ["Kalonian Tusker", "Forest"]);
        var faceDown = Manifest(s);
        faceDown.Counters.Add(CounterType.PlusOnePlusOne, 1);
        using (s.Game.Game.EnterScope()) faceDown.Tap();
        s.Game.AddMana(s.Self, "GG");
        var action = new PriorityPolicy(ArchetypeWeights.Default).Pick(s.Game.Context(s.Self), s.Self);

        (await s.Game.ActAsync(s.Self, action)).Should().BeTrue();

        s.Self.Zones.Battlefield.GetCards().Should().ContainSingle().Which.Should().BeSameAs(faceDown);
        faceDown.IsFaceDown.Should().BeFalse();
        faceDown.IsTapped.Should().BeTrue("CR 708.8 — turning it face up changes nothing else");
        ((Creature)faceDown).Power.Should().Be(4);
    }

    [Fact]
    public void ItLeavesAManifestedCreatureWhoseBodyIsSmaller()
    {
        var s = new BotTestScenario(deck: ["Memnite", "Forest"]);
        Manifest(s);
        s.Game.AddMana(s.Self, "GG");

        var action = new PriorityPolicy(ArchetypeWeights.Default).Pick(s.Game.Context(s.Self), s.Self);

        action.Should().NotBeOfType<PriorityAction.TurnFaceUp>("a 1/1 is worse than the 2/2 it is");
    }
}
