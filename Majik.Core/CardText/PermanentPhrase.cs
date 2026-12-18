using System.Globalization;
using Majik.Core.CardText.Families;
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

    /// <summary>The reading of <paramref name="words"/> ("another creature you control"; with <paramref name="plural"/>, "creatures
    /// you control"), or null when the words say more or less than a permanent phrase does. A phrase that names no controller is
    /// any player's (<see cref="TriggerPlayer.APlayer"/>).</summary>
    internal static PermanentPhrase? Read(string words, Majik.Core.CardData.CardEntity? card = null, bool plural = false)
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
        var filter = noun.Count == 0 ? null : AffectedGroupFamily.ReadEventNoun([.. noun], plural, phrase, Grammar.Engine.Start());
        if (filter is null || !IsFixedAtEntry(filter)) return null;
        var read = new PermanentPhrase(filter, whose, another);
        return Print(read, plural) == words ? read : null;
    }

    /// <summary>The words of <paramref name="phrase"/>, or null when its filter is not one these words say. With
    /// <paramref name="controller"/> false the controller is left out, for a phrase that says it elsewhere ("enters under your
    /// control").</summary>
    internal static string? Print(PermanentPhrase phrase, bool plural = false, bool controller = true)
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
            var noun = AffectedGroupFamily.PrintEventNoun(phrase.What, plural, whose);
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
    private static bool IsFixedAtEntry(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And f => IsFixedAtEntry(f.A) && IsFixedAtEntry(f.B),
        ObjectFilter.Or f => IsFixedAtEntry(f.A) && IsFixedAtEntry(f.B),
        ObjectFilter.Not f => f.A is ObjectFilter.IsAToken or ObjectFilter.HasCardType or ObjectFilter.HasCardSupertype
            or ObjectFilter.HasColor or ObjectFilter.HasCardSubtype,
        ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.HasCardSupertype
            or ObjectFilter.HasColor or ObjectFilter.IsAToken or ObjectFilter.WithKeyword or ObjectFilter.PowerCompared => true,
        _ => false,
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
