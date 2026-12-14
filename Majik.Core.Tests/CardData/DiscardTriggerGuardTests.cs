using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Events;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #5881 — CR 701.9a: a "whenever … discards" ability watches the discard (<see cref="DiscardedEvent"/>), never
/// the card's move from hand to graveyard, which a madness discard (CR 702.35a) or a replaced one (CR 614.1a)
/// does not make; "one or more" fires once for the discard's event (CR 603.2c).
/// </summary>
[Trait("Category", "Guard")]
public sealed class DiscardTriggerGuardTests(ITestOutputHelper output)
{
    private static readonly EmbeddedCardRepository Repo = new();

    /// <summary>Hand-to-graveyard predicates that are not a "discards" ability, with the reason. Shrink-only.</summary>
    private static readonly Dictionary<string, string> NotATrigger = new(StringComparer.Ordinal)
    {
        ["MadnessReplacement.cs"] = "CR 702.35a: madness replaces the discard itself",
    };

    /// <summary>Implemented cards whose discard trigger is not yet right, with the item. Shrink-only.</summary>
    private static readonly Dictionary<string, string> Known = new(StringComparer.Ordinal)
    {
        ["Conspiracy Theorist"] = "#4314: \"one or more\" still triggers once for each card",
    };

    // A predicate on a move read from outside (an event or an intent): both ends named, in either order.
    private const string From = @"(?:\w\.FromZone\s*(?:==|!=|is(?:\s+not)?)|\bFromZone\s*:)\s*ZoneType\.Hand\b";
    private const string To = @"(?:\w\.ToZone\s*(?:==|!=|is(?:\s+not)?)|\bToZone\s*:)\s*ZoneType\.Graveyard\b";
    private static readonly Regex HandToGraveyard =
        new($"{From}.{{0,200}}?{To}|{To}.{{0,200}}?{From}", RegexOptions.Singleline);

    private static readonly Regex DiscardLine = new(
        @"^(?:[^—\n]*— )?(?:When|Whenever) (?<who>you|a player|an opponent|one or more players) (?:cycle or )?discards? (?<many>one or more )?",
        RegexOptions.Multiline);

    [Fact]
    public void NoAbilityWatchesTheMoveFromHandToGraveyard()
    {
        var core = Path.Combine(RepoRoot(), "Majik.Core");
        var sites = Directory.EnumerateFiles(core, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => HandToGraveyard.IsMatch(Code(File.ReadAllText(f))))
            .Select(f => Path.GetFileName(f))
            .ToList();

        sites.Except(NotATrigger.Keys).Should().BeEmpty(
            "a discard ability watches DiscardedEvent (Triggers.YouDiscard, Triggers.AnOpponentDiscards or a \"one or more\" helper), not the card's move (CR 701.9a)");
        NotATrigger.Keys.Except(sites).Should().BeEmpty("the list only shrinks");
    }

    [Theory]
    [InlineData("if (e.FromZone != ZoneType.Hand) return false;\n// x\nif (e.ToZone != ZoneType.Graveyard) return false;", true)]
    [InlineData("return intent.ToZone == ZoneType.Graveyard && intent.FromZone == ZoneType.Hand;", true)]
    [InlineData("if (e is { FromZone: ZoneType.Hand, ToZone: ZoneType.Graveyard })", true)]
    [InlineData("zones.MoveCard(card, ZoneType.Hand, ZoneType.Graveyard);", false)]
    [InlineData("if (e.FromZone != ZoneType.Battlefield || e.ToZone != ZoneType.Graveyard) return false;", false)]
    public void TheScan_ReadsAHandToGraveyardPredicate(string source, bool found) =>
        HandToGraveyard.IsMatch(Code(source)).Should().Be(found);

    [Fact]
    public void EveryImplementedDiscardTrigger_WatchesTheDiscard()
    {
        var cards = Repo.Search(null, implementedOnly: true, limit: int.MaxValue)
            .Select(e => (e.Name, Lines: DiscardLine.Matches(e.OracleText ?? "")))
            .Where(c => c.Lines.Count > 0)
            .ToList();
        output.WriteLine($"{cards.Count} implemented cards print a discard trigger: {string.Join(", ", cards.Select(c => c.Name))}");
        cards.Count.Should().BeGreaterThan(10, "the survey finds the discard triggers");

        var wrong = new List<string>();
        foreach (var (name, lines) in cards)
        {
            using var game = new TestGame();
            var watching = game.Game.CreateCard(game.Alice, name).Abilities.OfType<ITriggeredAbility>()
                .Where(a => a.Condition.EventType == typeof(DiscardedEvent))
                .ToList();
            var needsBatched = lines.Any(m => m.Groups["many"].Success);
            if (watching.Count == 0 || needsBatched && !watching.Any(a => a.Condition is IBatchedTriggerCondition))
                wrong.Add(name);
        }

        wrong.Except(Known.Keys).Should().BeEmpty(
            "a printed \"discards\" trigger is built on DiscardedEvent, a \"one or more\" one batched (CR 603.2c, 701.9a)");
        Known.Keys.Except(wrong).Should().BeEmpty("a Known card that is now right leaves the list (shrink-only)");
    }

    /// <summary>The source without its comment lines.</summary>
    private static string Code(string source) =>
        string.Join("\n", source.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
