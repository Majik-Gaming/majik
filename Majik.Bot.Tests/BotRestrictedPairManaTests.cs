using FluentAssertions;
using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Two mana in any combination of colours spent only on Dragons (CR 106.4, 106.6): both bots cast a
/// Dragon with it and plan no other spell with it.</summary>
public class BotRestrictedPairManaTests
{
    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task TheBotCastsADragonWithTheOrbsMana_AndNeverAnotherSpell(string strategy)
    {
        using var game = new TestGame();
        var player = game.Alice;
        game.SetTurn(player, turn: 4);
        var definition = CardDefinition.Artifact("Orb of Dragonkind", "");
        definition.WithAbility(new PayAndTapForManaFamily()
            .Define(new LineReading("pay-and-tap-for-mana", PayAndTapForManaFamily.DragonPairs))!.Value.Single());
        game.Place(player, DefinitionBuild.Build(definition.Build(), player));
        game.Place(player, "Mountain");
        game.Place(player, "Grizzly Bears", ZoneType.Hand);
        var bot = new BotPlayerAgent(player, new BotConfig("Default", Strategy: strategy, RandomSeed: 7));

        (await bot.ChoosePriorityActionAsync(game.Context(player))).Should().NotBeOfType<PriorityAction.CastSpell>(
            "the Orb's mana cannot pay for a Bear and the Mountain makes no green");

        var dragon = game.Place(player, "Dragon Hatchling", ZoneType.Hand);
        (await bot.ChoosePriorityActionAsync(game.Context(player))).Should().BeOfType<PriorityAction.CastSpell>()
            .Which.Card.Should().BeSameAs(dragon);
    }
}
