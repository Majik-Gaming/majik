using FluentAssertions;
using Majik.Core.CardData;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #3991 — CR 615.12 inventory: every implemented card whose Oracle text says
/// damage "can't be prevented" either registers the suppression (and has a
/// real-game test in <see cref="CantBePreventedInAGameTests"/>) or is on the
/// shrink-only list of cards that do not yet, each with its issue.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class CantBePreventedInventoryTests
{
    private static readonly ICardRepository Repo = new EmbeddedCardRepository();

    /// <summary>Cards that register the suppression.</summary>
    private static readonly HashSet<string> Wired = new(StringComparer.Ordinal)
    {
        "Call In a Professional", // turn-wide and its own damage (DamageHInAGameTests)
        "Flaring Pain",     // turn-wide and flashback (DamageHInAGameTests)
        "Leyline of Punishment", // all damage while on the battlefield (DamageHInAGameTests)
        "Skullcrack",        // this turn (CantBePreventedInAGameTests)
        "Wild Slash",        // this turn, with ferocious (CantBePreventedInAGameTests)
        "Excruciator",      // this source (DamageHInAGameTests)
        "Frenzied Baloth",  // all combat damage (DamageHInAGameTests)
        "Sunspine Lynx",     // static, while on the battlefield (CantBePreventedInAGameTests)
        "Combust",          // the individual hit (DamageHInAGameTests)
        "Pinpoint Avalanche", // the individual hit (DamageHInAGameTests)
        "Bonecrusher Giant", // Stomp: this turn
        "Impractical Joke",  // this turn, with or without a target (OrderedStepsSpellInAGameTests)
        "Unstable Footing",  // this turn, kicked or unkicked (KickedSpellGame)
        "Urza's Rage",       // the kicked hit (KickedSpellGame)
    };

    /// <summary>Shrink-only: cards that say it and do not register it yet.</summary>
    private static readonly Dictionary<string, string> NotYet = new(StringComparer.Ordinal)
    {
        // Its restriction line is built now (CR 509.1b); the prevention suppression of its third line is the item's PR 3.
        ["Questing Beast"] = "Majik-Gaming/majik#6138",
    };

    [Fact]
    public void EveryImplementedCard_ThatSaysDamageCantBePrevented_IsWiredOrListed()
    {
        var saying = Repo.SearchWithRules()
            .Where(c => c.HasRules && (c.OracleText ?? "").Contains("can't be prevented", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Name)
            .ToHashSet(StringComparer.Ordinal);

        saying.Except(Wired).Except(NotYet.Keys).Should().BeEmpty(
            "a card that says damage can't be prevented registers the suppression (CR 615.12) or is listed with its issue");
        NotYet.Keys.Except(saying).Should().BeEmpty("the list is shrink-only: remove a card once it is wired");
        NotYet.Keys.Intersect(Wired).Should().BeEmpty();
    }

    /// <summary>A card listed here is listed because its prevention line is not built. It stays refused, with that line unproved,
    /// until the suppression is registered and proved: its other lines being proved (Questing Beast's restriction line is) must
    /// not let it into a deck, nor let its record claim the line.</summary>
    [Fact]
    public void EveryListedCard_StaysRefusedWithItsPreventionLineUnproved()
    {
        foreach (var name in NotYet.Keys)
        {
            var row = Repo.GetByName(name)!;
            var record = CardRecords.All[name];
            var preventionLines = record.Lines.Where(l => l.Text.Contains("can't be prevented", StringComparison.OrdinalIgnoreCase)).ToList();
            preventionLines.Should().NotBeEmpty($"{name}: the record has the line");
            preventionLines.Should().OnlyContain(l => !l.IsProved, $"{name}: nothing proves the prevention line yet");
            CardRecords.Judge(row, record).Should().NotBeNull($"{name} is refused while a printed line is unproved");
            CardRecords.Judge(row, record)!.Lines.Should().Contain(preventionLines.Select(l => l.Line), $"{name}: the refusal names the prevention line");
        }
    }
}
