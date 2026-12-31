using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class SplitCastOffersGuardTests
{
    [Fact]
    public void SplitCastOffersRequireDefinitionsAndFuseOnlyComesFromHand()
    {
        using var game = new TestGame();
        var player = game.Alice;
        game.Place(player, "Grizzly Bears");
        ((Permanent)game.Place(game.Bob, "Grizzly Bears")).Tap();
        game.Place(game.Bob, "Wind Drake");
        game.Place(game.Bob, "Mind Stone");
        game.Place(game.Bob, "Glorious Anthem");
        game.Place(game.Bob, "Taiga");
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(player, "Forest", ZoneType.Graveyard);
        foreach (var color in new[] { 'W', 'U', 'B', 'R', 'G' })
            game.AddMana(player, new string(color, 14));
        game.SetTurn(player);

        var rows = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => row.Layout == "split" && row.Faces.All(face => face.TypeLine is "Instant" or "Sorcery"));
        var placements = new List<(CardEntity Row, Card Card)>();
        foreach (var row in rows)
        {
            placements.Add((row, game.Place(player, row.Name, ZoneType.Hand)));
            var buried = game.Place(player, row.Name, ZoneType.Graveyard);
            buried.GrantRuntimeFlashback(PermittedCastPrice.ItsManaCost);
            placements.Add((row, buried));
            var exiled = game.Place(player, row.Name, ZoneType.Exile);
            ExilePlayPermission.Grant(exiled, player, PermittedCastPrice.ItsManaCost);
            placements.Add((row, exiled));
        }

        var context = game.Context(player);
        var candidates = CastOptions.Candidates(player, context).ToLookup(option => option.Card.InstanceId);
        var offers = PriorityLegalActions.Build(context, game.Services.Effects).CastOptions!
            .ToLookup(option => option.CardInstanceId);
        foreach (var (row, card) in placements)
        {
            // The legacy definitions must exist for both faces. Rule 702.127a
            // needs a separate route, and Rule 702.102a confines fuse to hand.
            var authored = NamedCardFactory.DeclaredDefinitionOf(row.Name)?.Faces.All(face => face.Spell is not null) == true;
            var defined = !row.ScryfallKeywords.Contains("Aftermath")
                && (authored || row.Faces.All(face => NamedSpellDefinitions.TryGet(face.Name, out _)));
            var fuse = defined && row.ScryfallKeywords.Contains("Fuse") && card.Zone == ZoneType.Hand;
            var ways = candidates[card.InstanceId];
            var why = $"{row.Name} in {card.Zone}";
            ways.Count(way => way.Kind == CastOptions.FuseKind).Should().Be(fuse ? 1 : 0, why);
            if (!defined)
            {
                ways.Should().NotContain(way => way.Kind == CastOptions.SplitHalfKind
                    || way.Alternative is SplitCardCastCost, why);
                offers[card.InstanceId].Should().BeEmpty(why);
            }
            else
            {
                var offeredIds = offers[card.InstanceId].Select(option => option.Id).ToArray();
                // A copy spell has no legal target with an empty stack.
                var needsStack = NamedCardFactory.DeclaredDefinitionOf(row.Name)?.Faces[0].Spell?.Targets
                    .Any(target => target.Filter is Majik.Core.Targeting.SpellSelector or Majik.Core.Targeting.StackObjectSelector) == true;
                offeredIds.Should().HaveCount(fuse ? 3 : needsStack ? 1 : 2, why);
                if (!needsStack)
                    offeredIds.Should().Contain(id => id.EndsWith(CastOptions.SplitLeftId, StringComparison.Ordinal), why);
                offeredIds.Should().Contain(id => id.EndsWith(CastOptions.SplitRightId, StringComparison.Ordinal), why);
                offeredIds.Contains(CastOptions.FuseId).Should().Be(fuse, why);
            }
        }
    }
}
