using System.Globalization;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// The words that name the permanent an event is about: "a land you control", "another nontoken creature you control with power
/// 2 or less", "a Dragon an opponent controls", "an artifact", and in the plural "creatures you control". One reader for them,
/// the typed <see cref="ObjectFilter"/> of the permanent, whose it is (CR 109.5) and whether it is "another" (CR 603.2). The
/// filter holds no controller and no "another": they are the two other fields, so a phrase has one form and one reading.
/// </summary>
/// <remarks>
/// The noun, its modifiers and its qualifier are <see cref="AffectedGroupFamily"/>'s: the same words, read the same way, for the
/// group an effect acts on and for the permanent an event names. Only the words of a permanent that is fixed as it enters are
/// read: a status that changes ("tapped", "attacking", "equipped") is not.
/// <para><see cref="Read"/> returns null unless <see cref="Print"/> gives back the same words, so no word is dropped or widened.</para>
/// </remarks>
internal readonly record struct PermanentPhrase(ObjectFilter What, TriggerPlayer Whose, bool Another)
{
    private const string YouControl = "you control";
    private const string OpponentControls = "an opponent controls";
    private static readonly ObjectFilter ColorlessCreature =
        ObjectFilter.Is(CardType.Creature) & (!ObjectFilter.Monocolored & !ObjectFilter.Multicolored);

    /// <summary>The reading of <paramref name="words"/> ("another creature you control"; with <paramref name="plural"/>, "creatures
    /// you control"), or null when the words say more or less than a permanent phrase does. A phrase that names no controller is
    /// any player's (<see cref="TriggerPlayer.APlayer"/>).</summary>
    internal static PermanentPhrase? Read(string words, Majik.Core.CardData.CardEntity? card = null, bool plural = false,
        bool departure = false, bool either = false, bool atAttack = false)
    {
        var tokens = words.Split(' ');
        var i = 0;
        var another = false;
        if (!plural)
        {
            if (tokens.Length < 2 || tokens[0] is not ("a" or "an" or "another")) return null;
            another = tokens[0] == "another";
            i = 1;
        }

        var whose = TriggerPlayer.APlayer;
        var noun = new List<string>(tokens.Length);
        for (; i < tokens.Length; i++)
        {
            var controller = ControllerAt(tokens, i);
            if (controller is null) { noun.Add(tokens[i]); continue; }
            if (whose != TriggerPlayer.APlayer) return null;
            whose = controller.Value.Whose;
            i += controller.Value.Length - 1;
        }

        var phrase = new Phrase(words, card);
        ObjectFilter? toughness = null;
        if (departure && noun.Count > 4 && ReadToughness(string.Join(' ', noun.Skip(noun.Count - 5))) is { } limit)
        {
            toughness = limit;
            noun.RemoveRange(noun.Count - 5, 5);
        }

        var filter = noun.Count == 0 ? null
            // A token can enter or depart without a type in the printed phrase (CR 111.1, 603.6).
            : noun is ["token" or "tokens"] ? (noun[0].EndsWith('s') == plural ? ObjectFilter.Token : null)
            : atAttack && !plural && noun is ["commander"] ? new ObjectFilter.IsCommander()
            : !plural && noun is ["colorless", "creature"] ? ColorlessCreature
            : (either && !plural ? ReadEither(noun) : null) ?? AffectedGroupFamily.ReadEventNoun([.. noun], plural, phrase, atAttack || departure);
        if (filter is null) return null;
        if (toughness is not null) filter &= toughness;
        if (!atAttack && (departure ? !IsKnownAtDeparture(filter) : !IsFixedAtEntry(filter))) return null;
        var read = new PermanentPhrase(filter, whose, another);
        return Print(read, plural, departure: departure, either: either, atAttack: atAttack) == words ? read : null;
    }

    /// <summary>The words of <paramref name="phrase"/>, or null when its filter is not one these words say. With
    /// <paramref name="controller"/> false the controller is left out, for a phrase that says it elsewhere ("enters under your
    /// control").</summary>
    internal static string? Print(PermanentPhrase phrase, bool plural = false, bool controller = true,
        bool departure = false, bool either = false, bool atAttack = false)
    {
        if (plural && phrase.Another) return null;
        try
        {
            var whose = !controller ? null : phrase.Whose switch
            {
                TriggerPlayer.You => YouControl,
                TriggerPlayer.AnOpponent => OpponentControls,
                _ => null,
            };
            var what = phrase.What;
            var toughness = "";
            if (departure && what is ObjectFilter.And { B: ObjectFilter.ToughnessCompared limit } limited)
            {
                what = limited.A;
                toughness = " " + ToughnessWords(limit);
            }

            var noun = (atAttack && !plural && what is ObjectFilter.IsCommander
                ? "commander" + (whose is null ? "" : " " + whose)
                : what is ObjectFilter.IsAToken
                ? (plural ? "tokens" : "token") + (whose is null ? "" : " " + whose)
                : !plural && what == ColorlessCreature ? "colorless creature" + (whose is null ? "" : " " + whose)
                : either && !plural && EitherWords(what) is { } pair
                    ? pair + (whose is null ? "" : " " + whose)
                    : AffectedGroupFamily.PrintEventNoun(what, plural, whose, atAttack || departure)) + toughness;
            if (plural) return noun;
            var article = phrase.Another ? "another" : Majik.Core.CardText.LineText.Article(noun);
            return $"{article} {noun}";
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static (TriggerPlayer Whose, int Length)? ControllerAt(string[] tokens, int i)
    {
        if (tokens.AsSpan(i).StartsWith(["you", "control"])) return (TriggerPlayer.You, 2);
        if (tokens.AsSpan(i).StartsWith(["an", "opponent", "controls"])) return (TriggerPlayer.AnOpponent, 3);
        return null;
    }

    /// <summary>The terms a permanent has as it enters, which a trigger judges once (CR 603.6a): its types, its color, whether it is
    /// a token, a keyword it has and its power. A term of a changing status is no part of an event's noun.</summary>
    private static bool IsFixedAtEntry(ObjectFilter filter) => filter == ColorlessCreature || filter switch
    {
        ObjectFilter.And f => IsFixedAtEntry(f.A) && IsFixedAtEntry(f.B),
        ObjectFilter.Or f => IsFixedAtEntry(f.A) && IsFixedAtEntry(f.B),
        ObjectFilter.Not f => f.A is ObjectFilter.IsAToken or ObjectFilter.HasCardType or ObjectFilter.HasCardSupertype
            or ObjectFilter.IsHistoricObject or ObjectFilter.HasColor or ObjectFilter.HasCardSubtype,
        ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.HasCardSupertype
            or ObjectFilter.IsHistoricObject or ObjectFilter.HasColor or ObjectFilter.IsAToken
            or ObjectFilter.WithKeyword or ObjectFilter.PowerCompared or ObjectFilter.BaseSize => true,
        _ => false,
    };

    /// <summary>The terms asked of a permanent as it leaves (CR 603.10a): it is still there when asked, so its types, whether it
    /// is a token, its power and toughness and its +1/+1 counters are those it had.</summary>
    private static bool IsKnownAtDeparture(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And f => IsKnownAtDeparture(f.A) && IsKnownAtDeparture(f.B),
        ObjectFilter.Or f => IsKnownAtDeparture(f.A) && IsKnownAtDeparture(f.B),
        ObjectFilter.Not f => f.A is ObjectFilter.IsAToken or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype,
        ObjectFilter.WithCounters c => c.AtLeast == 1 && (c.Kind is null || c.Kind == CounterType.PlusOnePlusOne),
        ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.IsAToken
            or ObjectFilter.HasColor or ObjectFilter.HasCardSupertype or ObjectFilter.IsHistoricObject or ObjectFilter.WithKeyword
            or ObjectFilter.IsAttackingNow or ObjectFilter.IsModified or ObjectFilter.WithAttached
            or ObjectFilter.PowerCompared or ObjectFilter.ToughnessCompared => true,
        _ => false,
    };

    // "with toughness 4 or greater": the toughness bound of a departing permanent (CR 208.1), read here only.
    private static ObjectFilter? ReadToughness(string words)
    {
        const string Prefix = "with toughness ";
        if (!words.StartsWith(Prefix, StringComparison.Ordinal)
            || words[Prefix.Length..].Split(' ') is not [var digits, "or", var way] || way is not ("greater" or "less")
            || digits.Length == 0 || digits.Length > 1 && digits[0] == '0'
            || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return null;
        return way == "greater" ? ObjectFilter.ToughnessAtLeast(value) : ObjectFilter.ToughnessAtMost(value);
    }

    private static string ToughnessWords(ObjectFilter.ToughnessCompared bound) =>
        string.Create(CultureInfo.InvariantCulture, $"with toughness {bound.Value} or {(bound.AtLeast ? "greater" : "less")}");

    // Two nouns joined by "or" (CR 205.2a, 205.3), in the two forms whose words reach plainly: two subtypes, where a word
    // before them ("nontoken") or "creature" after them is said of both; and two card types with no word before them. A word
    // before the first of two unlike nouns ("nontoken artifact creature or Vehicle") could be said of one or of both, and
    // stays unread.
    private static ObjectFilter? ReadEither(List<string> noun)
    {
        var or = noun.IndexOf("or");
        if (or < 1) return null;
        var (left, right) = (noun[..or], noun[(or + 1)..]);
        if (left is [var one] && right is [var two] && CardTypePair(one, two) is { } types) return types;

        if (left is [var firstColor] && right is [var secondColor, "creature"]
            && Color(firstColor) is { } a && Color(secondColor) is { } b && a != b)
            return ObjectFilter.Is(CardType.Creature) & (ObjectFilter.Is(a) | ObjectFilter.Is(b));

        var nontoken = left is ["nontoken", _];
        var creature = right is [_, "creature"];
        if (left.Count != (nontoken ? 2 : 1) || right.Count != (creature ? 2 : 1)
            || AffectedGroupFamily.PermanentSubtype(left[^1]) is not { } first
            || AffectedGroupFamily.PermanentSubtype(right[0]) is not { } second || first == second) return null;
        var filter = ObjectFilter.Is(first) | ObjectFilter.Is(second);
        if (creature) filter = ObjectFilter.Is(CardType.Creature) & filter;
        return nontoken ? !ObjectFilter.Token & filter : filter;
    }

    // The words ReadEither reads as this filter; null for any other.
    private static string? EitherWords(ObjectFilter what)
    {
        if (what is ObjectFilter.Or { A: ObjectFilter.HasCardType a, B: ObjectFilter.HasCardType b })
        {
            var (one, two) = (a.Type.ToString().ToLowerInvariant(), b.Type.ToString().ToLowerInvariant());
            return CardTypePair(one, two) is null ? null : $"{one} or {two}";
        }

        if (what is ObjectFilter.And
            {
                A: ObjectFilter.HasCardType { Type: CardType.Creature },
                B: ObjectFilter.Or { A: ObjectFilter.HasColor firstColor, B: ObjectFilter.HasColor secondColor },
            } && firstColor.Color != secondColor.Color)
            return $"{firstColor.Color.ToString().ToLowerInvariant()} or {secondColor.Color.ToString().ToLowerInvariant()} creature";

        var nontoken = what is ObjectFilter.And { A: ObjectFilter.Not { A: ObjectFilter.IsAToken } };
        if (nontoken) what = ((ObjectFilter.And)what).B;
        var creature = what is ObjectFilter.And { A: ObjectFilter.HasCardType { Type: CardType.Creature } };
        if (creature) what = ((ObjectFilter.And)what).B;
        return what is ObjectFilter.Or { A: ObjectFilter.HasCardSubtype first, B: ObjectFilter.HasCardSubtype second }
            ? $"{(nontoken ? "nontoken " : "")}{first.Subtype} or {second.Subtype}{(creature ? " creature" : "")}"
            : null;
    }

    private static ValueObjects.ManaColor? Color(string word) =>
        Enum.TryParse<ValueObjects.ManaColor>(word, ignoreCase: true, out var color)
        && color is ValueObjects.ManaColor.White or ValueObjects.ManaColor.Blue or ValueObjects.ManaColor.Black
            or ValueObjects.ManaColor.Red or ValueObjects.ManaColor.Green && color.ToString().ToLowerInvariant() == word
            ? color : null;

    // The pairs of card types the pool prints of one permanent (CR 205.2a), in the order it prints them.
    private static ObjectFilter? CardTypePair(string one, string two) => (one, two) switch
    {
        ("creature", "planeswalker") => ObjectFilter.Is(CardType.Creature) | ObjectFilter.Is(CardType.Planeswalker),
        ("creature", "artifact") => ObjectFilter.Is(CardType.Creature) | ObjectFilter.Is(CardType.Artifact),
        ("artifact", "creature") => ObjectFilter.Is(CardType.Artifact) | ObjectFilter.Is(CardType.Creature),
        ("artifact", "enchantment") => ObjectFilter.Is(CardType.Artifact) | ObjectFilter.Is(CardType.Enchantment),
        _ => null,
    };

    /// <summary>"with power 2 or less": the words after a noun that bound its power (CR 208.1), as a filter; null for any other
    /// words. The one place a threshold is read.</summary>
    internal static ObjectFilter? ReadPower(string words)
    {
        const string Prefix = "with power ";
        if (!words.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var rest = words[Prefix.Length..].Split(' ');
        if (rest is not [var digits, "or", var way] || way is not ("greater" or "less")) return null;
        if (digits.Length == 0 || digits.Length > 1 && digits[0] == '0'
            || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return null;
        return way == "greater" ? ObjectFilter.PowerAtLeast(value) : ObjectFilter.PowerAtMost(value);
    }

    /// <summary>The words <see cref="ReadPower"/> reads as this bound.</summary>
    internal static string PowerWords(ObjectFilter.PowerCompared bound) =>
        string.Create(CultureInfo.InvariantCulture, $"with power {bound.Value} or {(bound.AtLeast ? "greater" : "less")}");
}
