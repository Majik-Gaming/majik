using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

// Opal Acrolith may turn back into an enchantment for {0}; the bots use that only to escape (CR 608.2b).
public sealed class BotKeepsItsWokenCreatureTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheBotTurnsItsCreatureBackOnlyWhenSomethingThreatensIt(bool clientBot)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Wastes", 24)]);
        using var game = new TestGame(Seat(), Seat(), playersGame: false);
        var acrolith = (Permanent)game.Place(game.Alice, "Opal Acrolith");
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "1G");
        (await game.CastAsync(game.Bob, game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();
        acrolith.IsEffectivelyCreature().Should().BeTrue("an opponent cast a creature spell");

        var activations = game.Record<AbilityActivatedEvent>();
        game.SetAgent(game.Alice, clientBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default"))
            : new HeuristicBotAgent());
        await game.RunTurnAsync(game.Alice, 2).WaitAsync(HangGuard.Bound);
        activations.Should().BeEmpty("nothing threatens the creature");
        acrolith.IsEffectivelyCreature().Should().BeTrue();

        game.SetTurn(game.Bob, turn: 3);
        game.AddMana(game.Bob, "1B");
        (await game.CastAsync(game.Bob, game.Place(game.Bob, "Doom Blade", ZoneType.Hand), acrolith)).Should().BeTrue();
        await game.ResolveAsync();

        activations.Should().ContainSingle(activated => activated.Ability.Source == acrolith);
        acrolith.Zone.Should().Be(ZoneType.Battlefield, "an enchantment is no target for Doom Blade");
    }

    // CR 603.3, 608.2b: casting the spell wakes the only target it could take.
    [Theory]
    [InlineData(true, "Veiled Serpent", false)]
    [InlineData(false, "Veiled Serpent", false)]
    [InlineData(true, "Ghostly Prison", true)]
    [InlineData(false, "Ghostly Prison", true)]
    public async Task TheBotDoesNotSpendRemovalOnASleeperItsCastWakes(bool clientBot, string enchantment, bool casts)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Wastes", 24)]);
        using var game = new TestGame(Seat(), Seat(), playersGame: false);
        game.Place(game.Bob, enchantment);
        game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Plains");
        var disenchant = game.Place(game.Alice, "Disenchant", ZoneType.Hand);

        game.SetAgent(game.Alice, clientBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default"))
            : new HeuristicBotAgent());
        await game.RunTurnAsync(game.Alice, 2).WaitAsync(HangGuard.Bound);

        disenchant.Zone.Should().Be(casts ? ZoneType.Graveyard : ZoneType.Hand);
    }
}
