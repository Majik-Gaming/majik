using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>
/// The pool guard of the initiative, venturing and dungeons (CR 309, 701.49, 727): every mention in a
/// card's rules text has an engine use, and a card with an unproved line of that kind stays refused.
/// A wording nothing here reads fails the guard, so a new card is looked at.
/// </summary>
[Trait("Category", "Guard")]
public sealed partial class DungeonInventoryTests
{
    private const string Waiting = "waits on #5310";

    // Applied in order: each takes its wording out of the line, so a later one does not count it again.
    private static readonly (string Use, Regex Wording)[] Uses =
    [
        // CR 603.2d — "trigger an additional time" has no mechanism yet.
        (Waiting, Wording(@"room abilities of dungeons you own trigger an additional time")),
        // RuleEffects.StaticVentureLimit
        ("venture limit", Wording(@"can't venture into the dungeon more than once each turn")),
        // AttackTheInitiativeHolderCondition
        ("attack-the-holder trigger", Wording(@"attack the player who has the initiative")),
        // InitiativeConditions
        ("holder read", Wording(@"(you or a player you're attacking has|if you have) the initiative")),
        // TakeInitiativeEffect
        ("acquisition", Wording(@"\byou take the initiative")),
        // DungeonCompletedCondition
        ("completion trigger", Wording(@"whenever you complete a dungeon")),
        // DungeonConditions.DifferentlyNamedCompleted
        ("distinct count", Wording(@"for each differently named dungeon you've completed")),
        // DungeonConditions.Completed
        ("named completion", Wording(@"(haven't|'ve) completed tomb of annihilation")),
        // DungeonConditions.CompletedAny
        ("completed read", Wording(@"(if|as long as) you've completed a dungeon")),
        // VentureEffect
        ("venture action", Wording(@"venture into the dungeon")),
    ];

    [Fact]
    public void EveryDungeonLineHasAnIdentifiedUseAndUnprovedLinesKeepTheCardRefused()
    {
        var used = new HashSet<string>();
        var names = new HashSet<string>();
        var waiting = new HashSet<string>();
        foreach (var card in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue))
        foreach (var line in PrintedLines.Of(card))
        {
            if (line.Number == 0) continue;
            // A card's own name is not a mention (Venture Forth).
            var text = line.Text.Replace(line.Face ?? card.Name, "~", StringComparison.Ordinal);
            if (!Mention().IsMatch(text)) continue;
            names.Add(card.Name);

            var uses = new List<string>();
            foreach (var (use, wording) in Uses)
            {
                if (!wording.IsMatch(text)) continue;
                uses.Add(use);
                text = wording.Replace(text, "~");
            }

            Assert.True(uses.Count > 0 && !Mention().IsMatch(text),
                $"{card.Name}, line {line.Number}: {line.Text}");
            used.UnionWith(uses);
            if (uses.Contains(Waiting)) waiting.Add(card.Name);

            if (CardRecords.All.TryGetValue(card.Name, out var record)
                && record.Lines.Any(proof => proof.Line == line.Number && proof.IsProved && proof.Text == line.RecordText))
                continue;
            Assert.False(CardImplementation.IsPlayable(card.Name, out _),
                $"{card.Name}, line {line.Number}: {line.Text}");
        }

        Assert.Equal(["Dungeon Delver", "Hama Pashar, Ruin Seeker"], waiting.Order(StringComparer.Ordinal));
        // Every use has a card: a wording that stops matching is noticed.
        Assert.Equal(Uses.Select(u => u.Use).Order(StringComparer.Ordinal), used.Order(StringComparer.Ordinal));
        Assert.Contains("Acererak the Archlich", names);
        Assert.Contains("Keen-Eared Sentry", names);
    }

    private static Regex Wording(string pattern) =>
        new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // "Adventure" is not venturing.
    [GeneratedRegex(@"initiative|\bventur|dungeon", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Mention();
}
