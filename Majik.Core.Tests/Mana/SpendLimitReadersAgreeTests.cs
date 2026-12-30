using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Mana;

/// <summary>
/// "Spend this mana only to …" (CR 106.6) has two readers while text-built cards remain: <see cref="SpendLimitPhrase"/>
/// for definitions and <see cref="PrintedSpendRestriction"/> for the text binders. A wording both read must mean one
/// thing, or a card would change what its mana pays for on the day it gets a definition.
/// </summary>
[Trait("Category", "Guard")]
public sealed class SpendLimitReadersAgreeTests
{
    private const string Head = "Spend this mana only to ";

    private static readonly string[] Objects =
    [
        "Ornithopter", "Juggernaut", "Darksteel Ingot", "Grizzly Bears", "Nest Invader", "Matter Reshaper", "Eldrazi Displacer",
        "Skeletal Changeling", "Isamaru, Hound of Konda", "Jhoira, Weatherlight Captain", "Lightning Helix", "Opt", "Divination",
        "Glorious Anthem", "Karn Liberated", "Bonecrusher Giant", "Llanowar Elves", "Goblin Guide", "Mutavault", "Smokebraider",
    ];

    [Fact]
    public void AWordingThatBothRead_PaysForTheSameSpellsAndAbilities()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Wastes");
        var spends = Objects.SelectMany(name => new[] { ZoneType.Hand, ZoneType.Battlefield }.SelectMany(zone =>
        {
            var card = game.Place(game.Alice, name, zone);
            return new[]
            {
                ($"cast {name}", ManaSpendContext.ForProspectiveCast(card, game.Alice)),
                ($"activate {name} in {zone}", ManaSpendContext.ForAbilityCost(card)),
            };
        })).ToList();
        var words = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .SelectMany(card => (card.OracleText ?? "").Split('\n'))
            .Select(line => (line, at: line.IndexOf(Head, StringComparison.Ordinal)))
            .Where(found => found.at >= 0 && found.line.IndexOf('.', found.at) > 0)
            .Select(found => found.line[(found.at + Head.Length)..found.line.IndexOf('.', found.at)])
            .Distinct(StringComparer.Ordinal).ToList();
        var compared = 0;
        var differences = new List<string>();
        foreach (var wording in words)
        {
            if (SpendLimitPhrase.Read(wording) is not { } read
                || PrintedSpendRestriction.Parse($"{Head}{wording}.", source) is not { } printed) continue;
            compared++;
            if (printed.Uncounterable != read.Uncounterable) differences.Add($"{wording}: can't be countered");
            var limit = SpendRestriction.For(read.Only, source);
            differences.AddRange(spends.Where(spend => spend.Item2.Permits(limit) != spend.Item2.Permits(printed.Restriction))
                .Select(spend => $"{wording}: {spend.Item1}"));
        }

        Assert.Empty(differences);
        Assert.True(compared > 40, $"only {compared} of {words.Count} wordings were compared");
    }
}
