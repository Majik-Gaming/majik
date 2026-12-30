using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>Qualifiers on a controlled permanent (CR 105, 109.5, 111.1, 205, 903.3d).</summary>
internal static partial class ControlledPermanentWords
{
    private const string Multi = "another multicolored permanent";
    private const string Nonbasic = "a nonbasic land";
    private const string Commander = "a commander that's a creature or planeswalker";
    private static readonly ObjectFilter OtherMulticolored = ObjectFilter.Multicolored & ObjectFilter.Other;
    private static readonly ObjectFilter NonbasicLand = ObjectFilter.Is(CardType.Land) & !ObjectFilter.Is(CardSupertype.Basic);
    private static readonly ObjectFilter CreatureOrPlaneswalkerCommander = new ObjectFilter.IsCommander()
        & (ObjectFilter.Is(CardType.Creature) | ObjectFilter.Is(CardType.Planeswalker));

    [GeneratedRegex(@"^a (?<first>white|blue|black|red|green) or (?<second>white|blue|black|red|green) (?<kind>creature|permanent)$")]
    private static partial Regex ColorPair();
    [GeneratedRegex(@"^a nontoken (?<color>white|blue|black|red|green) permanent$")]
    private static partial Regex NontokenColor();

    internal static ObjectFilter? Read(string noun)
    {
        switch (noun)
        {
            case Multi: return OtherMulticolored;
            case Nonbasic: return NonbasicLand;
            case Commander: return CreatureOrPlaneswalkerCommander;
        }
        if (noun.Contains(" or ", StringComparison.Ordinal) && ColorPair().Match(noun) is { Success: true } pair)
        {
            var colors = Color(pair.Groups["first"].Value) | Color(pair.Groups["second"].Value);
            return pair.Groups["kind"].Value == "creature" ? ObjectFilter.Is(CardType.Creature) & colors : colors;
        }
        return noun.StartsWith("a nontoken ", StringComparison.Ordinal) && NontokenColor().Match(noun) is { Success: true } nontoken
            ? Color(nontoken.Groups["color"].Value) & !ObjectFilter.Token : null;
    }

    internal static string? Print(ObjectFilter filter)
    {
        if (filter == OtherMulticolored) return Multi;
        if (filter == NonbasicLand) return Nonbasic;
        if (filter == CreatureOrPlaneswalkerCommander) return Commander;
        return filter switch
        {
            ObjectFilter.Or(ObjectFilter.HasColor a, ObjectFilter.HasColor b) => Pair(a, b, "permanent"),
            ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature },
                ObjectFilter.Or(ObjectFilter.HasColor a, ObjectFilter.HasColor b)) => Pair(a, b, "creature"),
            ObjectFilter.And(ObjectFilter.HasColor c, ObjectFilter.Not(ObjectFilter.IsAToken)) =>
                $"a nontoken {Word(c.Color)} permanent",
            _ => null,
        };
    }

    private static ObjectFilter Color(string word) => ObjectFilter.Is(Enum.Parse<ManaColor>(word, ignoreCase: true));
    private static string Word(ManaColor color) => color.ToString().ToLowerInvariant();
    private static string Pair(ObjectFilter.HasColor a, ObjectFilter.HasColor b, string noun) =>
        $"a {Word(a.Color)} or {Word(b.Color)} {noun}";
}
