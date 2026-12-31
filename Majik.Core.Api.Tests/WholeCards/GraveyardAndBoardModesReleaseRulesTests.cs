using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class GraveyardAndBoardModesReleaseRulesTests
{
    [Fact]
    public void FarewellIsAdmitted()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Farewell")!;
        Assert.True(CardImplementation.IsPlayable(card, out var refusal), refusal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AModeNeedsOnlyItsOwnTargetsAndUnavailableModesAreIllegal(int seats)
    {
        foreach (var (name, mana, chosen, unavailable) in new[]
        {
            ("Break Ties", "CCW", 0, 1),
            ("Return to Nature", "CG", 0, 1),
            ("Jund Charm", "BRG", 0, 2),
        })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            var foe = game.Players[^1];
            var artifact = game.Place(foe, "Mind Stone");
            var ownCard = game.Place(you, "Forest", ZoneType.Graveyard);
            var rivalCard = game.Place(foe, "Grizzly Bears", ZoneType.Graveyard);
            var targetsPlayer = unavailable == 2;
            var log = new DecisionLog();
            log.Attach(game.Game);
            game.Script(you).QueueMode(chosen);
            await ScenarioKit.Cast(game, you, name, mana, targetsPlayer ? (object)foe : artifact);

            // Rules 601.2c and 700.2a: the chosen mode has one target. A mode with no legal target is unavailable.
            var prompt = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseOption>(),
                option => option.Context.Reason == DecisionReason.Modes);
            Assert.False(prompt.Check([unavailable]).IsLegal);
            Assert.True(prompt.Check([chosen]).IsLegal);
            var target = Assert.Single(game.Script(you).TargetRequestsSeen);
            Assert.Equal((1, 1), (target.MinTargets, target.MaxTargets));
            await game.ResolveAsync();

            Assert.Equal(targetsPlayer ? ZoneType.Battlefield : ZoneType.Graveyard, artifact.Zone);
            Assert.Equal(ZoneType.Graveyard, ownCard.Zone);
            Assert.Equal(targetsPlayer ? ZoneType.Exile : ZoneType.Graveyard, rivalCard.Zone);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Farewell", 1, 1, 2, 3, 4)]
    public async Task FarewellExilesInPrintedOrderAndMovesOverlappingObjectsOnce(int seats)
    {
        const string name = "Farewell";
        var deck = new TestSeat(Deck: ScenarioKit.Library);
        foreach (var modes in new[] { new[] { 0 }, new[] { 1 }, new[] { 3, 2, 1, 0 } })
        {
            using var game = new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
            var you = game.Alice;
            var foe = game.Players[^1];
            var artifact = game.Place(you, "Mind Stone");
            var creature = game.Place(foe, "Grizzly Bears");
            var overlap = game.Place(you, "Ornithopter");
            var enchantment = game.Place(you, "Glorious Anthem");
            var lateCard = game.Place(foe, "Forest", ZoneType.Hand);
            var graveyards = game.Players.Select(player => game.Place(player, "Forest", ZoneType.Graveyard)).ToArray();
            var moves = game.Record<CardMovedEvent>();
            var log = new DecisionLog();
            log.Attach(game.Game);
            game.Script(you).QueueModes(modes);
            var spell = game.Place(you, name, ZoneType.Hand);
            Assert.Equal("{4}{W}{W}", spell.ManaCost);
            Assert.True(spell.HasType(CardType.Sorcery));
            game.AddMana(you, "CCCCWW");
            Assert.True(await game.CastAsync(you, spell), string.Join(", ", game.Script(you).ActionsReversed));

            var modesPrompt = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseOption>(),
                option => option.Context.Reason == DecisionReason.Modes);
            Assert.False(modesPrompt.Check([]).IsLegal);
            Assert.False(modesPrompt.Check([0, 0]).IsLegal);
            Assert.True(modesPrompt.Check(modes).IsLegal);
            Assert.Empty(game.Script(you).TargetRequestsSeen);
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(lateCard, ZoneType.Hand, ZoneType.Graveyard, foe);
            await game.ResolveAsync();

            // Rules 608.2c and 700.2d: order follows the spell. A card in exile is outside the later modes.
            var exiled = moves.Where(move => move.ToZone == ZoneType.Exile).Select(move => move.Card).ToList();
            Assert.Single(exiled, card => card == overlap);
            if (modes.Length == 1)
            {
                Assert.Contains(modes[0] == 0 ? artifact : creature, exiled);
                Assert.Equal(2, exiled.Count);
            }
            else
            {
                Assert.True(exiled.IndexOf(artifact) < exiled.IndexOf(creature));
                Assert.True(exiled.IndexOf(creature) < exiled.IndexOf(enchantment));
                Assert.All(graveyards.Append(lateCard), card => Assert.True(exiled.IndexOf(enchantment) < exiled.IndexOf(card)));
                Assert.Equal(5 + seats, exiled.Count);
            }
        }
    }
}
