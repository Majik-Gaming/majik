using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The per-card games of <see cref="ConditionalSelfStaticFamily"/>: every card with a definition or a factory, whose line
/// the family reads, has the printed change and keywords only while the condition is true for its own controller
/// (CR 109.5, 611.3a). A permanent of the right kind under an opponent's control changes nothing. The scenarios seat the
/// same game with a controller who does not own the card, at three seats, and with a token copy.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(ConditionalSelfStaticFamily.FamilyName)]
public sealed class ConditionalSelfStaticLinesInAGameTests
{
    public static IPlaysLine LineGame => new CardLineGame(async (name, lines) =>
    {
        await Play(name, Variant.Plain);
        // An ability the line quotes does what it says while the condition holds, and is not there without it.
        foreach (var quote in lines.Select(line => ConditionalSelfStaticFamily.Parse(line.Parameters)!.Quote).OfType<string>())
            await (name switch
            {
                "Tyrant's Familiar" => TheFamiliarsAbility(),
                "Goddric, Cloaked Reveler" => new GoddricInAGameTests().TheAbilityPumpsEveryDragonYouControlAsItResolves(2),
                _ => throw new NotSupportedException($"{name}: no game plays the ability its line quotes: {quote}"),
            });

        static async Task TheFamiliarsAbility()
        {
            var games = new DefendingPlayerDamageInAGameTests();
            await games.WithTheCommanderItIsSevenSevenAndDealsSevenToTheDefendersCreature();
            await games.ItAttacksTheTurnItEntersAndHasTheAbilityOnlyWithTheCommander(commanded: false);
            await games.EachTriggerOffersItsOwnDefendingPlayersCreaturesAtFourSeats();
        }
    });

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(ConditionalSelfStaticFamily.FamilyName);

    /// <summary>A card built from its text alone has no static ability of this line, so it is neither played nor claimed.</summary>
    // A hand-written factory keeps its own citation: it installs its own static, not the family's definition.
    public static bool Plays(CardEntity card, PrintedLine line) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static TheoryData<string> Cards() => Family.Cards();

    [Theory]
    [MemberData(nameof(Cards))]
    public Task EveryLine_HoldsOnlyWhileItsConditionDoes(string name) => Play(name, Variant.Plain);

    internal static Task Play(string name, Variant variant)
    {
        foreach (var line in Family.LinesOf(name))
        {
            var parts = ConditionalSelfStaticFamily.Parse(line.Parameters)!;
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            var condition = ConditionPhrases.Condition(parts.Condition, row)!;
            string[] mine = ["Isamaru, Hound of Konda"];
            using var game = Table.New(variant, commanders: condition.AsFilter() == Core.Targeting.ObjectFilter.YouControlYourCommander
                ? [mine, mine, mine] : null);
            var table = Table.Of(game);
            var card = table.Arrive(name);
            var before = Read(card);
            // An animation sets the base power and toughness; a change adds to the printed ones (CR 613.4b, 613.4c).
            var has = (Power: parts.Becomes?.Power ?? before.Power + (parts.Change?.Power ?? 0),
                Toughness: parts.Becomes?.Toughness ?? before.Toughness + (parts.Change?.Toughness ?? 0),
                Keywords: before.Keywords.Union(parts.Keywords.Select(k => k.ToLowerInvariant())).Order(StringComparer.Ordinal).ToArray());

            // "It's enchanted" asks the creature, whoever controls the Aura; the others ask for your permanents.
            if (condition.AsFilter() is Core.Targeting.ObjectFilter.YouControlOne or Core.Targeting.ObjectFilter.YouControlSeveral
                or Core.Targeting.ObjectFilter.NonlandEntriesForYou)
            {
                ConditionArrangement.Satisfy(game, table.Foe, card, condition.AsFilter());
                Expect(card, before, $"{name}: an opponent's permanents do not count");
            }
            var undo = ConditionArrangement.Satisfy(game, table.You, card, condition.AsFilter());
            Expect(card, has, $"{name}: {parts.Condition} is true");
            undo();
            Expect(card, before, $"{name}: {parts.Condition} is false again");
            game.Leave(card, ZoneType.Graveyard);
        }
        return Task.CompletedTask;
    }

    private static (int Power, int Toughness, string[] Keywords) Read(Permanent card)
    {
        var (power, toughness) = StaticBonusProof.Stats(card);
        return (power, toughness, [.. StaticBonusProof.Keywords(card)]);
    }

    private static void Expect(Permanent card, (int Power, int Toughness, string[] Keywords) expected, string because)
    {
        var (power, toughness, keywords) = Read(card);
        (power, toughness).Should().Be((expected.Power, expected.Toughness), because);
        keywords.Should().Equal(expected.Keywords, because);
    }
}
