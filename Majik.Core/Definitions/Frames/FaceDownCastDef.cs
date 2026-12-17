using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Parsing;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

/// <summary>The keyword that lets a card be cast face down (CR 702.37). Megamorph (CR 702.37b) and disguise
/// (CR 702.168) join here; each says what its face-down object and its turn-up do.</summary>
public enum FaceDownKind
{
    Morph,
}

/// <summary>"Morph [cost]" (CR 702.37a): the card may be cast face down and turned face up later by paying
/// <see cref="TurnUpCost"/> (CR 702.37e). The frame holds the price as data; the face-down cast (#5979) and the
/// turn-up action (#5980) read it from the ability the frame makes. The price is fixed mana: X (CR 702.37f) and a
/// price that is not mana are #5982.</summary>
public sealed partial record FaceDownCastDef : FrameDef
{
    public FaceDownCastDef(FaceDownKind kind, CostDef.Mana turnUpCost)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown face-down keyword.");
        ArgumentNullException.ThrowIfNull(turnUpCost);
        if (!IsTurnUpCost(turnUpCost.Cost))
            throw new ArgumentException($"A face-down keyword needs a fixed mana price, not '{turnUpCost.Cost}'.", nameof(turnUpCost));
        Kind = kind;
        TurnUpCost = turnUpCost;
    }

    public FaceDownKind Kind { get; }

    /// <summary>The price as printed, braces and all; "{0}" is a price.</summary>
    public CostDef.Mana TurnUpCost { get; }

    internal string KeywordName => Kind switch
    {
        FaceDownKind.Morph => "Morph",
        _ => throw new InvalidOperationException($"No keyword for {Kind}."),
    };

    // One generic symbol at most, as every printed price has (ManaCost.Parse would take two).
    internal static bool IsTurnUpCost(string cost) =>
        cost.EndsWith('}') && ManaCostFamily.IsFixedCost(cost) && GenericSymbol().Count(cost) <= 1;

    /// <summary>The frame of a keyword read off a printed keyword line (CR 702.1), or null for another keyword or
    /// for a price this frame does not hold.</summary>
    internal static FaceDownCastDef? Read(PrintedKeyword keyword) =>
        keyword.Name.Equals("Morph", StringComparison.OrdinalIgnoreCase)
            && keyword.Parameter is { } cost && IsTurnUpCost(cost)
            ? new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana(cost))
            : null;

    /// <summary>The static ability this frame gives <paramref name="card"/> (CR 702.37a): the one both a
    /// definition card and a card bound from its printed text carry.</summary>
    internal FaceDownCastAbility CreateAbility(ICard card, Player controller) => new(card, controller, this);

    internal override void Materialize(FrameBuildContext context)
    {
        context.AddMarker(new KeywordAbility(KeywordName, context.Card, context.Owner));
        context.Add(CreateAbility(context.Card, context.Owner));
    }

    [GeneratedRegex(@"\{\d+\}", RegexOptions.CultureInvariant)]
    private static partial Regex GenericSymbol();
}
