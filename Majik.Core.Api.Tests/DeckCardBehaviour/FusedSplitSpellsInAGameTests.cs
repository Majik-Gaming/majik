using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed partial class FusedSplitSpellsInAGameTests
{
    private const string Wear = "Wear // Tear";

    [Fact]
    public async Task AGeneratedFusedSpellForksWithItsTwoTargetsAndResolvesInPrintedOrder()
    {
        var result = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(Wear)!);
        Assert.Empty(result.Refusals);
        var definition = Assert.IsType<GeneratedCard>(result.Card).Definition;
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [Wear] = definition });
        var card = game.Place(game.Alice, Wear, ZoneType.Hand);
        var artifact = game.Place(game.Bob, "Mind Stone");
        var enchantment = game.Place(game.Bob, "Glorious Anthem");
        game.AddMana(game.Alice, "1RW");
        game.Script(game.Alice).QueueTargets([artifact]);
        game.Script(game.Alice).QueueTargets([enchantment]);
        var fuse = new SplitCardCastCost(SplitCards.For(card)!, fused: true);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: fuse)));

        var fork = SandboxGame.From(game.Game.Players, new GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState,
            EmbeddedCardRepository.Shared);
        var liveMoves = game.Record<CardMovedEvent>();
        var forkMoves = new List<CardMovedEvent>();
        fork.Game.Services.EventBus.Subscribe<CardMovedEvent>(forkMoves.Add);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        await game.ResolveAsync();

        var expected = new[] { "Mind Stone", "Glorious Anthem", Wear };
        Assert.Equal(expected, liveMoves.Where(move => move.ToZone == ZoneType.Graveyard).Select(move => move.Card.Name));
        Assert.Equal(expected, forkMoves.Where(move => move.ToZone == ZoneType.Graveyard).Select(move => move.Card.Name));
    }
}
