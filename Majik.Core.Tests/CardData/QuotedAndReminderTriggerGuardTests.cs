using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Simulation;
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

    private const string BorrowedTrigger = "Whenever this creature deals combat damage to a player, create that many tapped Treasure tokens.";
    private const string BorrowingLine = "When Probe enters, gain control of target creature an opponent controls until end of turn. "
        + "Untap it. Until end of turn, it gains trample, haste, and \"" + BorrowedTrigger + "\"";
    private const string TokenLine = "When Probe dies, create a 2/2 red Dragon creature token with flying "
        + "and \"{R}: This token gets +1/+0 until end of turn.\"";

    [Theory]
    [InlineData(BorrowingLine)]
    [InlineData(TokenLine)]
    public void TheGuardAccountsForTheOwnTriggerWhoseInstructionNeedsAQuotation(string oracle)
    {
        using var game = new TestGame();
        var row = QuotingCard(oracle);
        var bound = Bind(game, row, row.OracleText!);

        Assert.Single(bound);
        Assert.Null(UnexpectedBindings(game, row, bound, out var outerCount));
        Assert.Equal(1, outerCount);
    }

    [Fact]
    public void AnOwnTriggerDoesNotHideAPlantedBindingOfTheQuote()
    {
        using var game = new TestGame();
        var row = QuotingCard(BorrowingLine);
        // Build the wrong card with the quoted trigger also bound directly on the source.
        var wrong = Bind(game, row, BorrowingLine + "\n" + BorrowedTrigger);
        Assert.Equal(2, wrong.Count);
        var difference = UnexpectedBindings(game, row, wrong, out var outerCount);
        Assert.NotNull(difference);
        Assert.DoesNotContain("missing the outer trigger", difference, StringComparison.Ordinal);
        Assert.Equal(1, outerCount);
    }

    private static CardEntity QuotingCard(string oracle) => new()
    {
        Name = "Probe, the Borrower",
        TypeLine = "Creature",
        OracleText = oracle,
    };

    /// <summary>Whatever stands inside a quotation or a reminder, it contributes no top-level trigger.</summary>
    [Fact]
    public void NoCardOfThePool_BindsATriggerFromAQuotationOrAReminder()
    {
        using var game = new TestGame();
        var wrong = new List<string>();
        var (checkedCards, quoteFrames) = (0, 0);
        foreach (var row in EmbeddedCardRepository.Shared.Search(q: null, implementedOnly: false, limit: int.MaxValue))
        {
            if (row.OracleText is not { } oracle || !QuotedOrReminder().IsMatch(oracle)) continue;
            checkedCards++;
            var bound = Bind(game, row, oracle);
            if (UnexpectedBindings(game, row, bound, out var outerCount) is { } difference)
                wrong.Add($"{row.Name}: {difference}");
            quoteFrames += outerCount;
        }

        checkedCards.Should().BeGreaterThan(5000, "the pool was read");
        quoteFrames.Should().BePositive("some cards have their own trigger whose instruction includes a quote");
        wrong.Should().BeEmpty();
    }

    private static string? UnexpectedBindings(TestGame game, CardEntity row, IReadOnlyList<TriggeredAbility> bound, out int outerCount)
    {
        var remaining = bound.ToList();
        var outerFrames = new List<TriggeredAbilityDef>();
        var blanked = string.Join('\n', row.OracleText!.Split('\n').Select(line =>
        {
            if (OwnQuotedInstruction(row, line) is not { } frame) return Blank(line);
            // The whole instruction can require its quote. Account separately for its one top-level frame.
            outerFrames.Add(frame);
            return "";
        }));

        outerCount = outerFrames.Count;
        foreach (var frame in outerFrames)
        {
            var index = remaining.FindIndex(trigger => trigger.Program is TriggerProgram.FrameProgram typed && typed.Frame == frame);
            if (index < 0) return $"missing the outer trigger {frame.When}";
            remaining.RemoveAt(index);
        }

        var actual = Described(remaining);
        var expected = Described(Bind(game, row, blanked));
        return actual == expected ? null : $"{actual} / {expected}";
    }

    private static TriggeredAbilityDef? OwnQuotedInstruction(CardEntity row, string line)
    {
        if (!line.Contains('"') || LineText.UnconditionalParagraph(row, LineText.Bare(line)) is not { } printed
            || printed.Parts[0] is not { Quotations.Count: > 0, UnquotedText: { } own }
            || new TriggeredLineFamily().Read(row, printed) is not { } reading
            || TriggeredLineFamily.Frame(reading) is not { } frame) return null;

        // The event must be printed outside the quote (CR 113.2c). The family can use the quoted words for the effect.
        var head = Grammar.Engine.Start(row).Render(NodeKind.Trigger, frame.When);
        if (frame.Word is { } word) head = $"{word} — {head}";
        return own.StartsWith(head + ", ", StringComparison.Ordinal) ? frame : null;
    }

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
