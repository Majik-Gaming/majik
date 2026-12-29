using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>
/// Whether a group line reaches its own source: "other" in the printed line leaves it out, and without that word the source
/// has the bonus when its printed characteristics are the group's (CR 109.5, 611.3a). The word is read from the line and
/// not from the definition, so a reading that loses it is seen.
/// </summary>
internal static class SourceInItsGroup
{
    private static readonly Regex Other = new(@"\bother\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static void Check(string name, IReadOnlyList<FoundLine> lines)
    {
        Check(name, lines, entered: false);
        if (lines.Any(line => line.Text.Contains("that entered this turn", StringComparison.Ordinal)
            || line.Text.Contains("that entered the battlefield this turn", StringComparison.Ordinal)))
            Check(name, lines, entered: true);
    }

    private static void Check(string name, IReadOnlyList<FoundLine> lines, bool entered)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        using var game = new TestGame();
        var source = (Permanent)(entered ? game.Enter(game.Alice, name) : game.Place(game.Alice, name));
        var put = new CountedSizeGame.Put((Card)source, row, true, ZoneType.Battlefield, false, IsSource: true);
        var (power, toughness) = (0, 0);
        var given = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            var parts = StaticBonusFamily.Parse(line.Parameters)!;
            if (!parts.IsGroup && parts.Group is null) return;
            var defined = (AbilityDef.Static)StaticBonusLinesInAGameTests.Family.Define(line.Reading)!.Value.Single();
            var filter = ((ZoneSelector)defined.Effect.Affects).Filter;
            StaticBonusFamily.GroupTerms.Has(filter, ObjectFilter.Other).Should().Be(Other.IsMatch(line.Text),
                $"{name}: \"{line.Text}\" leaves its source out only when it says \"other\"");
            named.UnionWith(parts.Keywords);
            if (!Holds(filter, put, game.Alice, entered)) continue;
            power += parts.Change?.Power ?? 0;
            toughness += parts.Change?.Toughness ?? 0;
            given.UnionWith(parts.Keywords);
        }

        // A size of its own that a line sets or counts is that line's game.
        if (source is Creature && int.TryParse(row.Power, out var printedPower) && int.TryParse(row.Toughness, out var printedToughness))
            StaticBonusProof.Stats(source).Should().Be((printedPower + power, printedToughness + toughness), $"{name} and its own bonus");
        foreach (var keyword in given)
            source.HasEffectiveKeyword(keyword).Should().BeTrue($"{name} is in the group it gives {keyword}");
        foreach (var keyword in named.Except(given, StringComparer.OrdinalIgnoreCase).Where(k => !Prints(row, k)))
            source.HasEffectiveKeyword(keyword).Should().BeFalse($"{name} is not in the group it gives {keyword}");
    }

    // Alone on the battlefield it does not attack, holds no counter, has nothing attached and is no token.
    private static bool Holds(ObjectFilter filter, CountedSizeGame.Put put, Player you, bool entered) => filter switch
    {
        ObjectFilter.And(var a, var b) => Holds(a, put, you, entered) && Holds(b, put, you, entered),
        ObjectFilter.Or(var a, var b) => Holds(a, put, you, entered) || Holds(b, put, you, entered),
        ObjectFilter.Not(var inner) => !Holds(inner, put, you, entered),
        ObjectFilter.EnteredThisTurn => entered,
        ObjectFilter.IsAttackingNow or ObjectFilter.WithCounters or ObjectFilter.WithAttached => false,
        ObjectFilter.WithKeyword keyword => Prints(put.Row, keyword.Keyword),
        _ => CountedSizeGame.Matches(filter, put, you),
    };

    private static bool Prints(CardEntity row, string keyword) => PrintedLines.Of(row).Where(line => line.Number > 0)
        .Any(line => line.Text.Split(", ").Contains(keyword, StringComparer.OrdinalIgnoreCase));
}
