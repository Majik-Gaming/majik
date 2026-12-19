using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Xunit;

namespace Majik.Core.Tests.Mana;

/// <summary>
/// CR 601.2h — the mana spent to cast a spell has one record
/// (<see cref="ManaSpent"/>), made from the payment's receipt by the payment
/// stage and stamped by the cast (#5665, shared with #5555). Every other read
/// of "mana spent" derives from it: no second count is kept, and none is
/// computed from the cost's mana value (a spell paid with life, convoke or
/// delve spends less mana than its cost's value).
/// </summary>
[Trait("Category", "Guard")]
public sealed class ManaSpentGuardTests
{
    [Fact]
    public void TheTotalOnASpellAndACard_IsDerived_NeverSet()
    {
        typeof(Majik.Core.Spells.Spell).GetProperty(nameof(Majik.Core.Spells.Spell.TotalManaSpentThisCast))!
            .CanWrite.Should().BeFalse();
        typeof(Card).GetProperty(nameof(Card.TotalManaSpentThisCast))!.CanWrite.Should().BeFalse();
        typeof(Card).GetProperty(nameof(Card.ManaSpent))!.CanWrite.Should().BeFalse();
    }

    [Fact]
    public void OnlyThePaymentStage_MakesARecord()
    {
        Uses(@"\bManaSpent\.Of\(").Should().BeEquivalentTo("PayCosts.cs");
    }

    [Fact]
    public void OnlyTheCast_StampsARecord_OnASpellAndItsCard()
    {
        // BecomeCast stamps the cast (Card.SetManaSpent writes the card's); the copy of a stack for a
        // simulated game carries it over; ObjectState declares the card's with its default. Any other write is a second stamp.
        Uses(@"\bSetManaSpent\(|\bManaSpent\s*=(?![=>])")
            .Should().BeEquivalentTo("BecomeCast.cs", "Card.cs", "ObjectState.cs", "Stack.cs");
    }

    // CR 700.14 — the tally of mana spent on spells this turn is the sum of those records, added once by the cast.
    [Fact]
    public void TheTallyOnAPlayer_IsAddedByTheCastAlone_AndHasNoPublicSetter()
    {
        typeof(Majik.Core.Players.Player).GetProperty(nameof(Majik.Core.Players.Player.ManaSpentOnSpellsThisTurn))!
            .SetMethod!.IsPublic.Should().BeFalse();
        Uses(@"\bRecordManaSpentOnSpell\(").Should().BeEquivalentTo("BecomeCast.cs", "Player.cs");
        Uses(@"\bManaSpentOnSpellsThisTurn\s*(\+=|-=|=(?![=>]))").Should().BeEquivalentTo("Player.cs");
    }

    [Fact]
    public void ARecord_IsMadeOfValuesOnly()
    {
        // A copy of a game shares it (SimRebinder), so it may hold nothing of a game:
        // no restriction, rider or object.
        typeof(SpentMana).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Public)
            .Select(f => f.FieldType).Should().OnlyContain(t => t.IsValueType);
    }

    private static List<string> Uses(string pattern, [CallerFilePath] string here = "")
    {
        var core = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "Majik.Core"));
        var regex = new Regex(pattern);
        return Directory.EnumerateFiles(core, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => File.ReadLines(f).Any(line =>
                !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && regex.IsMatch(line)))
            .Select(Path.GetFileName)
            .Where(name => name is not "ManaSpent.cs")
            .OfType<string>()
            .Distinct()
            .ToList();
    }
}
