using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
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
        // A God is the creature it is printed as only with its devotion (CR 700.5).
        foreach (var devotion in StaticsOf(name).Select(ability => (ability.Effect.Affects as SourceSelector)?.Filter)
            .OfType<ObjectFilter.DevotionBelow>())
            game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Enchantment("Devotion fixture",
                ManaCost.OfType(devotion.Colors[0], devotion.Threshold).ToBraceString()).Build(), game.Alice));
        var put = new CountedSizeGame.Put((Card)source, row, true, ZoneType.Battlefield, false, IsSource: true);
        var (power, toughness) = (0, 0);
        var given = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            var parts = StaticBonusFamily.Parse(line.Parameters)!;
            if (!parts.IsGroup && parts.Group is null) return;
            var definition = StaticBonusLinesInAGameTests.Family.Define(line.Reading)!.Value[0];
            var filter = definition is GroupBonusWithConditionalKeywordsDef conditional
                ? conditional.Members : ((ZoneSelector)((AbilityDef.Static)definition).Effect.Affects).Filter;
            StaticBonusFamily.GroupTerms.Has(filter, ObjectFilter.Other).Should().Be(SubjectSaysOther(line.Text),
                $"{name}: \"{line.Text}\" leaves its source out only when it says \"other\"");
            named.UnionWith(parts.Keywords);
            if (!Holds(filter, put, game.Alice, entered, game, source)) continue;
            power += parts.Change?.Power ?? 0;
            toughness += parts.Change?.Toughness ?? 0;
            given.UnionWith(parts.Keywords);
        }

        // A size of its own that a line sets or counts is that line's game.
        if (source is Creature && int.TryParse(row.Power, out var printedPower) && int.TryParse(row.Toughness, out var printedToughness))
            StaticBonusProof.Stats(source).Should().Be((printedPower + power, printedToughness + toughness), $"{name} and its own bonus");
        var facts = StaticBonusProof.GrantFacts(source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var keyword in StaticBonusProof.GrantFacts(given))
            facts.Should().Contain(keyword, $"{name} is in the group it gives {keyword}");
        var selfGrants = SelfGrants(game, source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var keyword in StaticBonusProof.GrantFacts(named.Except(given, StringComparer.OrdinalIgnoreCase))
            .Where(k => !Prints(row, k) && !selfGrants.Contains(k)))
            facts.Should().NotContain(keyword, $"{name} is not in the group it gives {keyword}");
    }

    private static IEnumerable<AbilityDef.Static> StaticsOf(string name) =>
        NamedCardFactory.DefinitionOf(name)?.Faces is [var face] ? face.Abilities.OfType<AbilityDef.Static>() : [];

    // A different printed static ability can give this keyword to the source independently.
    private static IEnumerable<string> SelfGrants(TestGame game, Permanent source)
    {
        foreach (var ability in StaticsOf(source.Name))
        {
            if (ability.Effect.Affects is not SourceSelector { Filter: var condition }
                || !StaticGroupConditionGame.Holds(game, source, condition)) continue;
            foreach (var part in ability.Effect.Parts)
                if (part is LayerPart.Abilities { Change: AbilityChange.AddAbilities added })
                    foreach (var keyword in added.Added.OfType<AbilityDef.Keyword>()) yield return keyword.Name;
        }
    }

    private static bool SubjectSaysOther(string line)
    {
        if (StaticClause.TryStripLabel(line, out var stripped, out _)) line = stripped;
        var (_, body) = StaticClause.SplitGuard(line).FirstOrDefault();
        return Other.IsMatch(body ?? line);
    }

    // Alone on the battlefield it does not attack, holds no counter, has nothing attached and is no token.
    private static bool Holds(ObjectFilter filter, CountedSizeGame.Put put, Player you, bool entered, TestGame game, Permanent source) => filter switch
    {
        ObjectFilter.And(var a, var b) => Holds(a, put, you, entered, game, source) && Holds(b, put, you, entered, game, source),
        ObjectFilter.Or(var a, var b) => Holds(a, put, you, entered, game, source) || Holds(b, put, you, entered, game, source),
        ObjectFilter.Not(var inner) => !Holds(inner, put, you, entered, game, source),
        ObjectFilter.SourceMatches(var condition) => StaticGroupConditionGame.Holds(game, source, condition),
        ObjectFilter.PermanentManaValue mana => mana.Includes(source.GetEffectiveManaValue()),
        ObjectFilter.ColorsCounted colors => colors.Several ? source.GetEffectiveColors().Count > 1 : source.GetEffectiveColors().Count == 1,
        ObjectFilter.EnteredThisTurn => entered,
        ObjectFilter.IsAttackingNow or ObjectFilter.WithCounters or ObjectFilter.WithAttached
            or ObjectFilter.IsCommander or ObjectFilter.IsModified or ObjectFilter.HasChosenCreatureType => false,
        ObjectFilter.WithKeyword keyword => Prints(put.Row, keyword.Keyword),
        _ => CountedSizeGame.Matches(filter, put, you),
    };

    private static bool Prints(CardEntity row, string keyword) => PrintedLines.Of(row).Where(line => line.Number > 0)
        .Any(line => line.Text.Split(", ").Contains(keyword, StringComparer.OrdinalIgnoreCase));
}
