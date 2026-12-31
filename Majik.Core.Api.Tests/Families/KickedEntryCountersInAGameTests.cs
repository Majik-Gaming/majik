using Majik.Core.Api.Tests.NodePilot;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using SpellOnStack = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 614.1c and 702.33e: "If this creature was kicked, it enters with N +1/+1 counters on it [and with a keyword]."
/// Every card that line completes is cast with and without its kicker at two and four seats.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(KickedEntryCountersFamily.FamilyName)]
public sealed partial class KickedEntryCountersInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    /// <summary>The whole card kit's game of this line: the card is cast kicked and not kicked at both table sizes, and
    /// the counters and the keyword are what its own reading prints.</summary>
    public static IPlaysLine LineGame { get; } = new CardLineGame(async (card, lines) =>
    {
        foreach (var line in lines)
        {
            var fields = line.Parameters.Split(';');
            foreach (var seats in new[] { 2, 4 })
                await CastAndCheck(card, int.Parse(fields[0]), fields.Length == 2 ? fields[1] : null, seats, line.Reading.Rest);
        }
    });

    // The cards the kicked line completes: the counters it prints and the keyword, if any.
    public static TheoryData<string, int, string?, int> Cards()
    {
        var rows = new TheoryData<string, int, string?, int>();
        foreach (var (name, count, keyword) in Printed)
            foreach (var seats in new[] { 2, 4 })
                rows.Add(name, count, keyword, seats);
        return rows;
    }

    private static readonly (string Name, int Count, string? Keyword)[] Printed =
    [
        ("Academy Drake", 2, null), ("Aether Figment", 2, null), ("Ardent Soldier", 1, null), ("Baloth Gorger", 3, null),
        ("Ghastly Gloomhunter", 2, null), ("Kavu Aggressor", 1, null), ("Kavu Primarch", 4, null),
        ("Llanowar Elite", 5, null), ("Pincer Spider", 1, null), ("Shalai's Acolyte", 2, null),
        ("Stronghold Confessor", 2, null), ("Untamed Kavu", 3, null), ("Urborg Skeleton", 1, null),
        ("Viashino Branchrider", 2, null), ("Vodalian Serpent", 4, null), ("Benalish Lancer", 2, "first strike"),
        ("Duskwalker", 2, "fear"), ("Faerie Squadron", 2, "flying"), ("Kavu Titan", 3, "trample"),
        ("Pouncing Kavu", 2, "haste"), ("Pouncing Wurm", 3, "haste"),
    ];

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task ACardEntersWithItsCountersAndKeywordOnlyWhenKicked(string name, int count, string? keyword, int seats) =>
        CastAndCheck(name, count, keyword, seats);

    private static async Task CastAndCheck(string name, int count, string? keyword, int seats, string? linkedPrice = null)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var (power, toughness) = (int.Parse(row.Power!), int.Parse(row.Toughness!));
        foreach (var kicked in new[] { false, true })
        {
            using var game = Table.New(atLeast: seats);
            var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);
            if (PrintedCastCosts.Kicker(card) is { } kicker)
            {
                game.AddMana(game.Alice, row.ManaCost!);
                Offered(game, card).Should().BeFalse($"{name}: the kicker is not paid from the printed cost alone");
                if (kicked) game.AddMana(game.Alice, kicker.KickerCost.ToBraceString());
                IAdditionalCost[] additional = kicked ? [kicker] : [];
                Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AdditionalCosts: additional)));
                game.Alice.ManaPool.Total.Should().Be(0);
            }
            else
            {
                var second = linkedPrice is not null && card.PrintedKickers is [_, var other] && other.ManaText == linkedPrice;
                await LinkedKickerInAGameTests.PayPrintedKickers(game, card,
                    kicked ? second ? new(0, 1) : new(1) : default);
            }
            await game.ResolveAsync();

            var body = Assert.IsAssignableFrom<Creature>(card);
            body.Zone.Should().Be(ZoneType.Battlefield);
            var added = kicked ? count : 0;
            body.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(added, name);
            (body.GetEffectivePower(), body.GetEffectiveToughness()).Should().Be((power + added, toughness + added), name);
            if (keyword is not null) body.HasEffectiveKeyword(keyword).Should().Be(kicked, $"{name}: {keyword}");
        }
    }

    private static bool Offered(TestGame game, Card card) =>
        PriorityLegalActions.Build(game.Context(game.Alice)).CastOptions?
            .Any(option => option.CardInstanceId == card.InstanceId && option.Kind == "Kicked") == true;

    private static async Task<SpellOnStack> Cast(TestGame game, Player caster, Card card, bool kicked)
    {
        game.AddMana(caster, card.ManaCost + (kicked ? card.PrintedKickerCost!.ToBraceString() : ""));
        IAdditionalCost[] costs = kicked ? [Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(card))] : [];
        Assert.True(await game.ActAsync(caster, new PriorityAction.CastSpell(card, [], AdditionalCosts: costs)));
        return Assert.IsType<SpellOnStack>(game.Services.Stack.Top);
    }

    private static async Task<Creature> Kicked(TestGame game, string name)
    {
        var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);
        await Cast(game, game.Alice, card, kicked: true);
        await game.ResolveAsync();
        return Assert.IsAssignableFrom<Creature>(card);
    }

    private static void IsPrinted(Creature body)
    {
        body.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        (body.GetEffectivePower(), body.GetEffectiveToughness()).Should().Be((2, 2));
        body.HasEffectiveKeyword("Trample").Should().BeFalse();
    }
}
