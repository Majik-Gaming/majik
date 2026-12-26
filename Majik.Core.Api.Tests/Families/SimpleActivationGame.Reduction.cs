using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial record PrintedActivation
{
    private const string ReductionPrefix = " This ability costs {";

    internal (int Each, string Noun)? Reduction { get; init; }

    [GeneratedRegex(@" This ability costs \{([0-9]+)\} less to activate for each ([^.]+)\.\z")]
    private static partial Regex CountedCost();

    private static (int Each, string Noun)? ReadReduction(string effect)
    {
        if (!effect.Contains(ReductionPrefix, StringComparison.Ordinal)) return null;
        var match = CountedCost().Match(effect);
        if (!match.Success) throw new ArgumentException("The game's printed reduction has no count.", nameof(effect));
        return (int.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture), match.Groups[2].Value);
    }
}

internal sealed partial class SimpleActivationGame
{
    private string ArrangeReducedPrice()
    {
        if (_printed.Reduction is not { } reduced) return _printed.Mana;

        // One matching witness in addition to the source. An Island witness cannot also supply the mana.
        var (witness, sourceCounts) = reduced.Noun switch
        {
            "other artifact you control" => ("Ornithopter", false),
            "Island you control" => ("Island", CurrentCharacteristics.HasSubtype(_source, CardSubtype.Island)),
            "Shrine you control" => ("Honden of Infinite Rage", CurrentCharacteristics.HasSubtype(_source, CardSubtype.Shrine)),
            _ => throw new ArgumentException($"No game for a reduction that counts '{reduced.Noun}'."),
        };
        ((Permanent)_game.Place(_you, witness)).Tap();
        var mana = ManaCost.Parse(_printed.Mana);
        var reduction = (int)Math.Min(mana.PlainGeneric, (long)reduced.Each * (sourceCounts ? 2 : 1));
        return mana.WithGeneric(mana.Generic - reduction).ToBraceString();
    }
}
