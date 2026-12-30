using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The face of a pool card that prints a family's line, and how a family's game casts it. A one-face card is itself.
/// An adventurer card has each face's own name, cost and type (CR 716.2b, 721.2b): the front in every zone (CR 716.4,
/// 721.4), the inset only as the spell, cast by its alternative cost (CR 716.3, 721.3).
/// </summary>
internal sealed record FaceCast(string Name, string? ManaCost, string Text, string TypeLine, bool IsInset)
{
    internal SplitCardCast.Half? Half { get; init; }

    internal static FaceCast Front(CardEntity row) => IsAdventurer(row)
        ? Of(row.Faces[0], inset: false)
        : SplitSpellPrinting.CanGenerateSpellPair(row) ? Of(row.Faces[0], inset: false) with { Half = SplitCardCast.Half.Left }
        : new(row.Name, row.ManaCost, row.OracleText ?? "", row.TypeLine, false);

    internal static FaceCast Printing(CardEntity row, PrintedLine line) =>
        line.Face is null || row.Faces.Count != 2 || line.Face != row.Faces[1].Name ? Front(row)
        : IsAdventurer(row) ? Of(row.Faces[1], inset: true)
        : SplitSpellPrinting.CanGenerateSpellPair(row) ? Of(row.Faces[1], inset: false) with { Half = SplitCardCast.Half.Right }
        : Front(row);

    /// <summary>The cast of this face of <paramref name="card"/>.</summary>
    internal PriorityAction.CastSpell Cast(Card card) => Half == SplitCardCast.Half.Right
        ? new(card, [], AlternativeCost: new SplitCardCastCost(SplitCards.For(card)!, fused: false))
        : IsInset
        ? new(card, [], AlternativeCost: new AdventureAlternativeCost(card.AdventureSpec!))
        : new(card, []);

    internal Task<bool> CastAsync(TestGame game, Player caster, Card card, params object[] targets)
    {
        foreach (var target in targets) game.Script(caster).QueueTargets([target]);
        return game.ActAsync(caster, Cast(card));
    }

    internal bool Matches(CastOption option) => Half is { } half
        ? option.Kind == CastOptions.SplitHalfKind
            && option.Id.EndsWith(half == SplitCardCast.Half.Left ? CastOptions.SplitLeftId : CastOptions.SplitRightId, StringComparison.Ordinal)
        : (option.Alternative is AdventureAlternativeCost) == IsInset;

    internal static string PoolMana(string? cost) => ValueObjects.ManaCost.Parse(cost ?? "").HybridResolutions()[0].ToBraceString();

    private static bool IsAdventurer(CardEntity row) => row is { Layout: "adventure", Faces.Count: 2 };

    private static FaceCast Of(CardEntityFace face, bool inset) =>
        new(face.Name, face.ManaCost, face.OracleText ?? "", face.TypeLine ?? "", inset);
}
