using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #5983 — CR 113.1-113.3, 207.2a: the text of a quoted ability, of reminder
/// text and of a line of a section never becomes a trigger of the card that
/// prints it. Checked for every trigger shape the text binder reads and for
/// every card of the pool that prints a quotation or a reminder.
/// </summary>
[Trait("Category", "Guard")]
public sealed partial class QuotedAndReminderTriggerGuardTests
{
    [GeneratedRegex(@"""[^""]*""|\([^()]*\)")]
    private static partial Regex QuotedOrReminder();

    [GeneratedRegex(@" (?:with|and) ""[^""]*""$")]
    private static partial Regex TokenQuote();

    [GeneratedRegex(@"\b(When|Whenever|At the beginning)\b", RegexOptions.IgnoreCase)]
    private static partial Regex TriggerWord();

    /// <summary>One line of each shape the binder reads.</summary>
    public static readonly TheoryData<string> Shapes = new()
    {
        "When this creature enters, draw a card.",
        "When this creature dies, draw a card.",
        "Whenever this creature deals combat damage to a player, draw a card.",
        "Whenever this creature attacks, draw a card.",
        "Whenever this creature attacks, defending player reveals the top card of their library. If it's a land card, that player puts it into their hand.",
        "At the beginning of your upkeep, draw a card.",
        "At the beginning of your end step, draw a card.",
        "At the beginning of the end step, if you control no artifacts, sacrifice this permanent.",
        "Landfall — Whenever a land you control enters, you gain 1 life.",
        "Whenever another creature you control enters, you gain 1 life.",
        "Whenever this creature becomes tapped, scry 1. If its power is 4 or greater, instead draw a card.",
        "Whenever this land becomes tapped, it deals 1 damage to you.",
        "Whenever you tap this land for mana, target opponent creates a 1/1 colorless Spirit creature token.",
        "Whenever this land deals combat damage to a creature, tap that creature and it doesn't untap during its controller's next untap step.",
        "Whenever a player casts a spell with mana value 3 or less, this creature deals 2 damage to that player.",
        "Whenever you cast a colorless spell with mana value 7 or greater, you may sacrifice this land. If you do, search your library for a colorless creature card, reveal it, put it into your hand, then shuffle.",
        "Whenever a Mountain you control enters, if you control at least five other Mountains, you may have this land deal 3 damage to any target.",
        "When this land enters untapped, you may put target creature card from your graveyard on top of your library.",
    };

    private static IReadOnlyList<TriggeredAbility> Bind(TestGame game, string oracle, string typeLine = "Creature")
    {
        var row = new CardEntity { Name = "Probe", TypeLine = typeLine, OracleText = oracle };
        var card = (Card)DeckCardShellBuilder.Build(row);
        card.SetOwner(game.Alice);
        return OracleTriggeredAbilityBinder.Bind(card, row, game.Alice).ToList();
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void AShapeTheCardPrintsAsItsOwnBinds_AndNeverFromAQuotationAReminderOrASection(string line)
    {
        using var game = new TestGame();
        var type = line.Contains("land", StringComparison.OrdinalIgnoreCase) ? "Land" : "Creature";

        Bind(game, line, type).Should().NotBeEmpty("the standalone line is the card's own");
        Bind(game, $"Flying\n{line}", type).Should().NotBeEmpty("beside another paragraph it still is");

        Bind(game, $"Creatures you control have \"{line}\"", type).Should().BeEmpty("a quoted ability is its bearer's");
        Bind(game, $"Flying (This creature can't be blocked. {line})", type).Should().BeEmpty("reminder text is no ability");
        Bind(game, $"To solve — You control no creatures.\nSolved — {line}", type).Should().BeEmpty("a Case part");
        Bind(game, $"{{2}}: Level 2\n{line}", "Enchantment — Class").Should().BeEmpty("a later Class level");
        Bind(game, $"LEVEL 2+\n4/4\n{line}", type).Should().BeEmpty("a level band");
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void TheCardsOwnLineBesideAGrantOfTheSameShape_BindsOnce(string line)
    {
        using var game = new TestGame();
        var type = line.Contains("land", StringComparison.OrdinalIgnoreCase) ? "Land" : "Creature";

        Bind(game, $"Other creatures you control have \"{line}\"\n{line}", type)
            .Should().HaveCount(Bind(game, line, type).Count);
    }

    /// <summary>Whatever stands inside a quotation or a reminder, the card binds the same triggers.</summary>
    [Fact]
    public void NoCardOfThePool_BindsATriggerFromAQuotationOrAReminder()
    {
        using var game = new TestGame();
        var wrong = new List<string>();
        var (checkedCards, tokenLines) = (0, 0);
        foreach (var row in EmbeddedCardRepository.Shared.Search(q: null, implementedOnly: false, limit: int.MaxValue))
        {
            if (row.OracleText is not { } oracle || !QuotedOrReminder().IsMatch(oracle)) continue;
            checkedCards++;
            var blanked = string.Join('\n', oracle.Split('\n').Select(line => IsOwnTokenInstruction(row, line) ? line : Blank(line)));
            var bound = Described(Bind(game, row, oracle));
            var withoutThem = Described(Bind(game, row, blanked));
            if (bound != withoutThem) wrong.Add($"{row.Name}: {bound} / {withoutThem}");
            // A line left as printed is compared with itself above, so what its quote says is asked here: the same line with
            // no quoted ability has the same triggers.
            if (!oracle.Split('\n').Any(line => IsOwnTokenInstruction(row, line))) continue;
            tokenLines++;
            var plain = string.Join('\n', oracle.Split('\n').Select(line =>
                IsOwnTokenInstruction(row, line) ? TokenQuote().Replace(line, ".") : Blank(line)));
            var withoutTheQuote = Described(Bind(game, row, plain));
            if (bound != withoutTheQuote) wrong.Add($"{row.Name}: {bound} / {withoutTheQuote} without the token's ability");
        }

        checkedCards.Should().BeGreaterThan(5000, "the pool was read");
        tokenLines.Should().BePositive("a token created with an ability is in the pool");
        wrong.Should().BeEmpty();
    }

    // CR 111.3: the ability a token is created with is quoted inside the card's own instruction, so the trigger that
    // creates the token is the card's. Only a line the triggered line family reads whole is left as printed.
    private static bool IsOwnTokenInstruction(CardEntity row, string line) =>
        line.Contains("creature token", StringComparison.Ordinal)
        && (line.EndsWith(".\"", StringComparison.Ordinal) || line.EndsWith(".'\"", StringComparison.Ordinal))
        && new TriggeredLineFamily().Read(row, line) is not null;

    private static string Blank(string line) => QuotedOrReminder().Replace(line, match => match.Value[0] == '('
        ? "(x)"
        : match.Value.EndsWith(".\"", StringComparison.Ordinal) ? "\"x.\"" : "\"x\"");

    /// <summary>A card whose only trigger words are quoted or reminder text binds no trigger of its own from its
    /// text, on the whole binder chain.</summary>
    [Fact]
    public void ACardWhoseOnlyTriggerWordsAreQuotedOrReminder_HasNoTextTrigger()
    {
        using var game = new TestGame();
        var factory = new ScryfallCardFactory(EmbeddedCardRepository.Shared);
        var wrong = new List<string>();
        var checkedCards = 0;
        foreach (var row in EmbeddedCardRepository.Shared.Search(q: null, implementedOnly: false, limit: int.MaxValue))
        {
            if (row.OracleText is not { } oracle || !TriggerWord().IsMatch(oracle)
                || TriggerWord().IsMatch(QuotedOrReminder().Replace(oracle, ""))) continue;
            checkedCards++;
            // A keyword's own trigger is named after it (CR 702): not text of the card's.
            var text = factory.Create(row.Name, game.Alice).Abilities.OfType<TriggeredAbility>()
                .Count(trigger => trigger.KeywordName is null);
            if (text > 0) wrong.Add($"{row.Name}: {text}");
        }

        checkedCards.Should().BeGreaterThan(100, "the pool was read");
        wrong.Should().BeEmpty();
    }

    private static IReadOnlyList<TriggeredAbility> Bind(TestGame game, CardEntity row, string oracle)
    {
        var card = (Card)DeckCardShellBuilder.Build(row);
        card.SetOwner(game.Alice);
        var text = new CardEntity { Name = row.Name, TypeLine = row.TypeLine, OracleText = oracle };
        return OracleTriggeredAbilityBinder.Bind(card, text, game.Alice).ToList();
    }

    private static string Described(IReadOnlyList<TriggeredAbility> triggers) => string.Join(" | ", triggers
        .Select(t => string.Join("+", t.Effects.Select(e => e.Description)) + " t" + t.TargetRequests.Count));
}
