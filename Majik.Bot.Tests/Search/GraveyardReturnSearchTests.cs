using FluentAssertions;
using Majik.Bot.Evaluation;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

public sealed class GraveyardReturnSearchTests
{
    [Fact]
    public async Task AResponseToAPaidReturnUsesTheLiveStack()
    {
        using var game = Table();
        var you = game.Alice;
        var source = you.Zones.Battlefield.GetCards().Single(c => c.Name == "Corpse Hauler");
        var target = you.Zones.Graveyard.GetCards().Single();
        var ability = source.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActivateAsync(you, ability, target)).Should().BeTrue();
        var context = PrioritySearchTestCtx.AtMain(you, game.Bob);
        LegalActionEnumerator.ForPriority(context, you).Should().Contain(a => a is PriorityAction.CastSpell);

        var gate = new SearchGate(permits: 1, timeout: HangGuard.Bound);
        var strategy = new SearchStrategy(new BotConfig("Burn", Strategy: "mcts", MaxMctsIterations: 1), gate);
        var action = strategy.PickPriorityAction(context, you);
        gate.EnterCount.Should().Be(0, "a search from the players alone forgets the paid return");
        action.Should().NotBeOfType<PriorityAction.PlayLand>();
        target.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public void AResponseWindowIsReplayedFromBeforeTheSacrifice()
    {
        using var game = Table();
        var you = game.Alice;
        var root = SimState.Capture(game.Players, you, 3, PhaseStateType.PreCombatMain, you);
        var sim = new EngineSimulator(ArchetypeWeights.ForArchetype("Burn"));
        var players = EngineSimulator.ResolveCloneSource(root);
        var at = ResumeCtx.ForRoot(root);
        var (first, _) = sim.AdvanceFrom(players, at, [], you.Id);
        var activation = first.LegalMoves.Single(m => m.PriorityAction is PriorityAction.ActivateAbility);
        var (waiting, cached) = sim.AdvanceFrom(players, at, [activation], you.Id);
        waiting.LegalMoves.Should().Contain(m => m.Key == "Cast:Lightning Bolt");
        waiting.LegalMoves.Should().NotContain(m => m.Key == "Land:Mountain");
        cached.Should().BeNull("the cost is paid but the return is still waiting on the stack");

        var pass = waiting.LegalMoves.Single(m => m.IsPass);
        var (next, resolved) = sim.AdvanceFrom(players, at, [activation, pass], you.Id);
        next.LegalMoves.Should().Contain(m => m.Key == "Land:Mountain");
        resolved.Should().NotBeNull();
        var copy = resolved!.Players.Single(p => p.Id == you.Id);
        copy.Zones.Hand.GetCards().Should().Contain(c => c.Name == "Wurmcoil Engine");
        copy.Zones.Graveyard.GetCards().Should().Contain(c => c.Name == "Corpse Hauler");
        you.Zones.Graveyard.GetCards().Single().Name.Should().Be("Wurmcoil Engine");
    }

    [Fact]
    public async Task AResponseToALibraryReturnUsesTheLiveStack()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), bob: new(Deck: ["Island"]));
        var you = game.Alice;
        game.SetTurn(you);
        var spell = game.Place(you, "Reclaim", ZoneType.Hand);
        var target = game.Place(you, "Wurmcoil Engine", ZoneType.Graveyard);
        game.Place(you, "Lightning Bolt", ZoneType.Hand);
        game.Place(you, "Mountain", ZoneType.Hand);
        game.Place(you, "Mountain");
        game.AddMana(you, "G");
        (await game.CastAsync(you, spell, target)).Should().BeTrue();
        var context = PrioritySearchTestCtx.AtMain(you, game.Bob);
        var legal = LegalActionEnumerator.ForPriority(context, you);
        legal.Should().Contain(a => a is PriorityAction.CastSpell);
        legal.Should().NotContain(a => a is PriorityAction.PlayLand);

        var gate = new SearchGate(permits: 1, timeout: HangGuard.Bound);
        var strategy = new SearchStrategy(new BotConfig("Burn", Strategy: "mcts", MaxMctsIterations: 1), gate);
        var action = strategy.PickPriorityAction(context, you);
        action.Should().NotBeOfType<PriorityAction.PlayLand>();
        gate.EnterCount.Should().Be(0, "a players-only search drops the pending spell and opens a land play");
        target.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();
        you.Zones.Library.GetCards().First().Should().BeSameAs(target);
    }

    private static TestGame Table()
    {
        var game = new TestGame(alice: new(Deck: ["Forest"]), bob: new(Deck: ["Island"]));
        var you = game.Alice;
        game.Place(you, "Corpse Hauler");
        game.Place(you, "Wurmcoil Engine", ZoneType.Graveyard);
        game.Place(you, "Lightning Bolt", ZoneType.Hand);
        game.Place(you, "Mountain", ZoneType.Hand);
        game.Place(you, "Mountain");
        game.AddMana(you, "2B");
        return game;
    }
}
