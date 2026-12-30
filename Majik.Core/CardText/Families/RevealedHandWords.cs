using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The reveal and the choice share a target and a card (CR 608.2d, 701.20a).</summary>
internal static class RevealedHandWords
{
    private const string Player = "target player reveals their hand. You choose ";
    private const string Opponent = "target opponent reveals their hand. You choose ";
    private const string From = " from it";
    private const string ManaValue = " with mana value ";
    private const string AtMost = " or less";
    private const string AtLeast = " or greater";
    private static readonly string[] Destinations =
        [". That player discards that card", " and exile that card", ". Exile that card"];

    internal static bool Starts(string words) =>
        words.StartsWith(Player, StringComparison.OrdinalIgnoreCase)
        || words.StartsWith(Opponent, StringComparison.OrdinalIgnoreCase);

    internal static (ObjectFilter Quality, TargetSpec Target, HandCardGoes To)? Read(string words)
    {
        var target = words.StartsWith(Player, StringComparison.Ordinal) ? TargetSpec.Player()
            : words.StartsWith(Opponent, StringComparison.Ordinal) ? TargetSpec.Opponent() : null;
        if (target is null) return null;
        var rest = words[(target == TargetSpec.Player() ? Player.Length : Opponent.Length)..];
        var from = rest.IndexOf(From, StringComparison.Ordinal);
        if (from < 0) return null;
        var description = rest[..from];
        if (description.Length == 0
            || (!description.StartsWith("a ", StringComparison.Ordinal) && !description.StartsWith("an ", StringComparison.Ordinal))
            || !description.EndsWith(" card", StringComparison.Ordinal) && description != "a card") return null;
        var noun = description == "a card" ? "" : description[(description[1] == 'n' ? 3 : 2)..^" card".Length];
        if (GraveyardTargetPhrase.ReadHandNoun(noun) is not { } quality) return null;
        rest = rest[(from + From.Length)..];
        for (var i = 0; i < Destinations.Length; i++)
        {
            if (!rest.EndsWith(Destinations[i], StringComparison.Ordinal)) continue;
            var bound = rest[..^Destinations[i].Length];
            if (bound.Length != 0)
            {
                if (!bound.StartsWith(ManaValue, StringComparison.Ordinal)) return null;
                var max = bound.EndsWith(AtMost, StringComparison.Ordinal);
                var end = max ? AtMost : AtLeast;
                if (bound.Length <= ManaValue.Length + end.Length || !bound.EndsWith(end, StringComparison.Ordinal)
                    || !int.TryParse(bound.AsSpan(ManaValue.Length, bound.Length - ManaValue.Length - end.Length), out var n)
                    || n < 0) return null;
                quality &= max ? ObjectFilter.CardManaValueAtMost(n) : !ObjectFilter.CardManaValueAtMost(n - 1);
            }
            return (quality, target, (HandCardGoes)i);
        }
        return null;
    }

    internal static string? Write(EffectDef.ChooseFromRevealedHand choice, TargetSpec target)
    {
        var head = target == TargetSpec.Player() ? Player : target == TargetSpec.Opponent() ? Opponent : null;
        if (head is null) return null;
        var filter = choice.Quality;
        var bound = "";
        if (filter is ObjectFilter.And(var noun, ObjectFilter.CardManaValue(var most)))
        {
            filter = noun;
            bound = ManaValue + DefinitionLiterals.Number(most) + AtMost;
        }
        else if (filter is ObjectFilter.And(var nounWithMinimum, ObjectFilter.Not(ObjectFilter.CardManaValue(var below))))
        {
            filter = nounWithMinimum;
            bound = ManaValue + DefinitionLiterals.Number(below + 1) + AtLeast;
        }
        if (GraveyardTargetPhrase.PrintHandNoun(filter) is not { } kind) return null;
        return head + (kind.Length == 0 ? "a card"
            : (char.ToLowerInvariant(kind[0]) is 'a' or 'e' or 'i' or 'o' or 'u' ? "an " : "a ") + kind + " card")
            + From + bound + Destinations[(int)choice.To];
    }
}
