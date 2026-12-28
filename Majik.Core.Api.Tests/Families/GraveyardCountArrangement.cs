using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal static class GraveyardCountArrangement
{
    private static readonly string[] Types = ["Forest", "Ornithopter", "Opt", "Introduction to Prophecy",
        "Glorious Anthem", "Garruk Wildspeaker"];

    private static readonly string[] Values = ["Forest", "Opt", "Grizzly Bears", "Introduction to Prophecy",
        "Llanowar Elves", "Garruk Wildspeaker", "Air Elemental", "Colossal Dreadmaw"];

    internal static Action Enable(TestGame game, Player you, ConditionDef.GraveyardCount condition)
    {
        if (condition.Comparison == ConditionDef.CountComparison.None)
        {
            var group = CountNoun.GraveyardGroup(condition.Measure)!;
            using var scope = game.Game.EnterScope();
            var scopeForCount = new LiveScope(null, you, null);
            var affected = you.Zones.Graveyard.CardsView.OfType<Card>()
                .Where(card => LiveDefinition.Matches(group.Filter, scopeForCount, card)).ToArray();
            foreach (var card in affected) Move(game, you, card, ZoneType.Exile);
            return () =>
            {
                foreach (var card in affected) Move(game, you, card, ZoneType.Graveyard);
            };
        }

        var cards = Setup(game, you, condition, condition.Count);
        return () =>
        {
            foreach (var card in cards) Move(game, you, card, ZoneType.Exile);
        };
    }

    internal static void PrepareFalse(TestGame game, Player you, ConditionDef.GraveyardCount condition)
    {
        if (condition.Comparison == ConditionDef.CountComparison.None) Setup(game, you, condition, 1);
    }

    private static Card[] Setup(TestGame game, Player you, ConditionDef.GraveyardCount condition, int count)
    {
        var cards = condition.Measure switch
        {
            Quantity.CardTypesOf => TypeCards(count),
            Quantity.ManaValuesOf => Values.DistinctBy(name =>
                CurrentCharacteristics.ManaValue(game.Game.CreateCard(you, name))).Take(count),
            Quantity.CountOf { Selector: ZoneSelector zone } => Enumerable.Repeat(FindCard(game, you, zone.Filter), count),
            _ => throw new NotSupportedException($"No arrangement for {condition.Measure}."),
        };
        return cards.Select(name => game.Place(you, name, ZoneType.Graveyard)).ToArray();
    }

    // Ornithopter adds both artifact and creature. Leave it out when fewer than three types are wanted.
    private static IEnumerable<string> TypeCards(int count) => count <= 2 ? new[] { "Forest", "Opt" }.Take(count)
        : Types.Take(count - 1);

    private static string FindCard(TestGame game, Player you, ObjectFilter filter)
    {
        var scope = new LiveScope(null, you, null);
        var noun = filter is ObjectFilter.And(ObjectFilter.OwnedByTheController, var rest) ? rest
            : filter is ObjectFilter.OwnedByTheController ? ObjectFilter.Any : filter;
        return Types.Concat(["Grizzly Bears"]).First(name =>
            LiveDefinition.Matches(noun, scope, (Card)game.Game.CreateCard(you, name)));
    }

    internal static void Move(TestGame game, Player you, Card card, ZoneType destination)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(card, card.Zone, destination, you);
    }
}
