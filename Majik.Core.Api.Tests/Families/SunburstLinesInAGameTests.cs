using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Sunburst in real games: one counter for each colour of mana spent to cast the card, a charge counter on a
/// noncreature permanent and a +1/+1 counter on a creature, and none when it was not cast (CR 702.44a).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(SunburstKeywordFamily.FamilyName)]
public sealed class SunburstLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static IPlaysLine LineGame => new CardLineGame(Play);

    [Theory]
    [InlineData("WU", 2)]
    [InlineData("WW", 1)]
    [InlineData("2", 0)]
    public async Task ExplosivesEnterWithACounterForEachColourSpent(string mana, int counters)
    {
        using var game = new TestGame();
        var explosives = await Cast(game, "Engineered Explosives", mana, x: 2);

        Assert.Equal(counters, explosives.Counters.Count(CounterType.Charge));
    }

    [Fact]
    public async Task APermanentThatWasNotCastEntersWithNone()
    {
        using var game = new TestGame();
        var explosives = (Permanent)game.Enter(game.Alice, "Engineered Explosives");
        await game.ResolveAsync();

        Assert.Equal(0, explosives.Counters.Count(CounterType.Charge));
    }

    private static async Task Play(string name, IReadOnlyList<FoundLine> lines)
    {
        Assert.Single(lines);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var cost = ManaCost.Parse(row.ManaCost!);
        var hasX = row.ManaCost!.Contains("{X}", StringComparison.Ordinal);
        using var game = Table.New();
        // As many colours as the generic part takes, beside the coloured symbols.
        var generic = hasX ? 2 : cost.Generic;
        var mana = "WUBRG"[..Math.Min(5, generic)] + new string('C', Math.Max(0, generic - 5));
        var coloured = string.Concat(row.ManaCost!.Split('}', StringSplitOptions.RemoveEmptyEntries)
            .Select(symbol => symbol.TrimStart('{')).Where(symbol => symbol is "W" or "U" or "B" or "R" or "G"));
        var card = await Cast(game, name, mana + coloured, hasX ? 2 : null);

        var counter = card.HasType(CardType.Creature) ? CounterType.PlusOnePlusOne : CounterType.Charge;
        Assert.Equal(Math.Max(Math.Min(5, generic), (mana + coloured).Where(c => c != 'C').Distinct().Count()),
            card.Counters.Count(counter));
    }

    private static async Task<Permanent> Cast(TestGame game, string name, string mana, int? x)
    {
        game.SetTurn(game.Alice);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        if (x is { } value) game.Script(game.Alice).QueueX(value);
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        return (Permanent)card;
    }
}
