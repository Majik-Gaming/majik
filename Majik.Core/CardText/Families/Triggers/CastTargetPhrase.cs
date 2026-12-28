using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using static Majik.Core.Definitions.TriggerDef.SpellCast;

namespace Majik.Core.CardText.Families;

/// <summary>A cast's targeted source, player or permanent, including a player-or-permanent choice (CR 115.9b–c).
/// The permanent part uses the noun and controller modifiers of the shared target reader.</summary>
internal static class CastTargetPhrase
{
    private const string Only = "only ";
    private const string OnlyASingle = "only a single ";
    private const string OneOrMore = "one or more ";
    private const string Target = "target ";
    private const string Or = " or ";

    internal static AnnouncedTargetTest.Matching? Read(string words, Phrase phrase, IGrammar grammar)
    {
        var (cardinality, noun) = words switch
        {
            _ when words.StartsWith(OnlyASingle, StringComparison.Ordinal) => (TargetCardinality.OnlyASingle, words[OnlyASingle.Length..]),
            _ when words.StartsWith(Only, StringComparison.Ordinal) => (TargetCardinality.Only, words[Only.Length..]),
            _ when words.StartsWith(OneOrMore, StringComparison.Ordinal) => (TargetCardinality.OneOrMore, words[OneOrMore.Length..]),
            _ => (TargetCardinality.Any, words),
        };

        if (cardinality is TargetCardinality.Any or TargetCardinality.Only && SelfReference.IsWholeReference(noun, phrase.Card))
            return new(null, null, cardinality, new Affected.ThisObject(noun));

        TriggerPlayer? player = null;
        var join = noun.IndexOf(Or, StringComparison.Ordinal);
        var first = join < 0 ? noun : noun[..join];
        if (first is "you" or "an opponent" or "a player")
        {
            player = first switch
            {
                "you" => TriggerPlayer.You,
                "an opponent" => TriggerPlayer.AnOpponent,
                _ => TriggerPlayer.APlayer,
            };
            if (join < 0)
                return cardinality is TargetCardinality.Any or TargetCardinality.Only
                    ? new(null, player, cardinality, null) : null;
            noun = noun[(join + Or.Length)..];
        }

        var noArticle = cardinality is TargetCardinality.OneOrMore or TargetCardinality.OnlyASingle;
        if (!noArticle)
        {
            var space = noun.IndexOf(' ');
            if (space < 0 || noun[..space] is not ("a" or "an")) return null;
            noun = noun[(space + 1)..];
        }

        var targetWords = cardinality == TargetCardinality.OneOrMore ? "one or two " + Target + noun : Target + noun;
        if (grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = targetWords }) is not
            { Filter: ZoneSelector { Zone: ZoneType.Battlefield, Filter: var filter } }) return null;
        var read = new AnnouncedTargetTest.Matching(filter, player, cardinality, null);
        return Print(read) == words ? read : null;
    }

    internal static string Print(AnnouncedTargetTest.Matching matching)
    {
        var player = matching.Player switch
        {
            TriggerPlayer.You => "you",
            TriggerPlayer.AnOpponent => "an opponent",
            TriggerPlayer.APlayer => "a player",
            _ => "",
        };
        string noun;
        if (matching.Permanent is { } filter)
        {
            var plural = matching.Cardinality == TargetCardinality.OneOrMore;
            var target = new TargetSpec(Selector.Permanents(filter), 1, plural ? 2 : 1, TargetRules.None);
            noun = TargetPhraseFamily.Print(target)[(plural ? "one or two target ".Length : Target.Length)..];
            if (matching.Cardinality is TargetCardinality.Any or TargetCardinality.Only)
                noun = LineText.Article(noun) + " " + noun;
            if (player.Length != 0) noun = player + Or + noun;
        }
        else noun = matching.Source is { } self ? self.PrintedReference ?? SelfReference.Mark : player;

        return matching.Cardinality switch
        {
            TargetCardinality.OneOrMore => OneOrMore + noun,
            TargetCardinality.Only => Only + noun,
            TargetCardinality.OnlyASingle => OnlyASingle + noun,
            _ => noun,
        };
    }
}
