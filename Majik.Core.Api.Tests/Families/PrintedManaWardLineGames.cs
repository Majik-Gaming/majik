using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(PrintedManaWardFamily.FamilyName)]
public sealed class PrintedManaWardLineGames
{
    private static readonly PrintedManaWardFamily Family = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) =>
        NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces
            .Any(face => face.Abilities.Any(ability => ability is PrintedManaWardDef)) == true;

    public static IPlaysLine LineGame { get; } = CardLineGame.OfCard(PlayCard, containedFaults: true);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [ExpectsContainedFault]
    public Task ThePrintedWardAndItsCompanionsWork(string name) => PlayCard(name);

    private static async Task PlayCard(string name)
    {
        var reading = Family.LinesOf(name);
        var abilities = reading.SelectMany(line => Family.Define(line.Reading)!.Value).ToArray();
        var prices = abilities.OfType<PrintedManaWardDef>().Select(ward => ward.Price.Cost).ToArray();
        Assert.NotEmpty(prices);
        foreach (var pay in new[] { false, true })
        {
            using var game = Table.New(Variant.Plain);
            game.Place(game.Bob, "Forest");
            var bearer = game.Place(game.Bob, name);
            await AssertWard(game, bearer, prices, pay);
        }

        foreach (var companion in abilities.OfType<AbilityDef.Keyword>())
            await CombatKeywordLinesInAGameTests.Plays(name, companion.Name.ToLowerInvariant(), Variant.Plain);
    }

    [Fact]
    public void TheBuiltManaWardsMatchTheirPrintedCostsAcrossTheOrdinaryPermanentPool()
    {
        var repo = EmbeddedCardRepository.Shared;
        using var game = new TestGame();
        var mismatches = new List<string>();
        foreach (var row in repo.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => row.Faces.Count == 0 && row.OracleText?.Contains("ard {", StringComparison.Ordinal) == true))
        {
            var prices = PrintedKeywordLines.Parse(row.OracleText)
                .Where(keyword => keyword.Name == "Ward" && keyword.Parameter is { } price && ManaCostFamily.IsFixedCost(price))
                .Select(keyword => ManaCost.Parse(keyword.Parameter!)).ToArray();
            if (prices.Length == 0) continue;

            var built = game.Place(game.Bob, row.Name, ZoneType.Hand);
            var actual = built.Abilities.OfType<TriggeredAbility>().Where(trigger => !trigger.IsGranted)
                .Select(trigger => trigger.Program).OfType<TriggerProgram.WardProgram>()
                .Where(ward => ward.Kind == WardTriggerWiring.WardTriggerKind.SpellOrAbility
                    && ward.Payment == WardTriggerWiring.WardPayment.Mana)
                .Select(ward => ward.Mana).ToArray();
            if (!Enumerable.SequenceEqual<ManaCost?>(prices, actual))
                mismatches.Add($"{row.Name}: printed {string.Join(", ", prices.Select(p => p.ToBraceString()))}, "
                    + $"built {string.Join(", ", actual.Select(p => p?.ToBraceString()))}");
        }

        Assert.Empty(mismatches);
    }

    // A face that prints a mana ward the engine doesn't build keeps its card out of play (CR 712.6, 716.3).
    [Fact]
    public void ACardWithSeveralFacesIsOnlyPlayableWithTheWardsItsFacesPrint()
    {
        using var game = new TestGame();
        var seen = 0;
        var wrong = new List<string>();
        foreach (var row in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => row.Faces.Count > 0))
        {
            var prices = row.Faces.SelectMany(face => PrintedKeywordLines.Parse(face.OracleText))
                .Select(PrintedManaWardDef.Read).OfType<PrintedManaWardDef>().Select(ward => ManaCost.Parse(ward.Price.Cost).ToBraceString())
                .Order(StringComparer.Ordinal).ToArray();
            if (prices.Length == 0) continue;
            seen++;
            if (!row.IsImplemented) continue;
            var built = game.Place(game.Bob, row.Name, ZoneType.Hand).AbilitiesOfEveryFace.OfType<TriggeredAbility>()
                .Select(trigger => (trigger.Program as TriggerProgram.WardProgram)?.Mana?.ToBraceString()).OfType<string>()
                .Order(StringComparer.Ordinal);
            if (!prices.SequenceEqual(built)) wrong.Add($"{row.Name}: printed {string.Join(", ", prices)}, built {string.Join(", ", built)}");
        }

        Assert.True(seen > 5, $"{seen} cards print a mana ward on a face");
        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData("Creature", "Flying, ward {2}{U}", "{2}{U}")]
    [InlineData("Artifact", "Ward {C}{S}", "{C}{S}")]
    [InlineData("Enchantment", "Ward {W/U}{B/P}", "{W/U}{B/P}")]
    [InlineData("Land", "Ward {0}", "{0}")]
    [InlineData("Planeswalker", "Ward {2/W}", "{2/W}")]
    [InlineData("Battle", "Ward {R/G/P}", "{R/G/P}")]
    public void TheReaderKeepsTheWholeFixedCostOnAnyPermanentType(string type, string line, string cost)
    {
        var row = new CardEntity { Name = "Ward fixture", TypeLine = type, OracleText = line };
        var reading = Assert.IsType<LineReading>(Family.Read(row, line));
        Assert.Equal(line, Family.TryRender(reading));
        var citation = Family.Cite(reading);
        Assert.DoesNotContain(",", citation, StringComparison.Ordinal);
        Assert.Equal(reading, Family.Uncite(citation));
        Assert.Equal(cost, Assert.Single(Family.Define(reading)!.Value.OfType<PrintedManaWardDef>()).Price.Cost);
    }

    [Theory]
    [InlineData("Instant", "Ward {2}")]
    [InlineData("Creature", "Ward {X}")]
    [InlineData("Artifact", "Ward—Pay 2 life.")]
    [InlineData("Enchantment", "Enchanted creature has ward {2}.")]
    [InlineData("Creature", "Banding, ward {2}")]
    public void TheReaderLeavesLinesItCannotBuildWhole(string type, string line)
    {
        var row = new CardEntity { Name = "Ward fixture", TypeLine = type, OracleText = line };
        Assert.Null(Family.Read(row, line));
    }

    internal static async Task AssertWard(TestGame game, ICard bearer, string[] prices, bool pay)
    {
        var spell = game.Place(game.Alice, "Beast Within", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{2}{G}");
        foreach (var price in prices) KeywordLines.Give(game, game.Alice, KeywordLines.Mana(price));
        foreach (var price in prices) game.Script(game.Alice).QueueYesNo(pay);
        var countered = game.Record<SpellCounteredEvent>();
        var offers = new List<YesNo>();
        game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision is YesNo { Offer.IfUnpaid: Players.Agents.UnpaidConsequence.SpellCountered } offer)
                offers.Add(offer);
        };

        Assert.True(await game.CastAsync(game.Alice, spell, bearer));
        await game.ResolveAsync();

        Assert.All(offers, offer => Assert.Same(game.Alice, offer.Offer!.Payer));
        if (pay)
        {
            Assert.Equal(prices.Order(StringComparer.Ordinal),
                offers.Select(offer => offer.Offer!.Mana.ToBraceString()).Order(StringComparer.Ordinal));
            Assert.Empty(countered);
        }
        else
        {
            Assert.Contains(Assert.Single(offers).Offer!.Mana.ToBraceString(), prices);
            Assert.Same(spell, Assert.Single(countered).CounteredSpell.Card);
        }
    }
}
