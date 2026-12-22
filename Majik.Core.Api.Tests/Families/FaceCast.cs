using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The face of a pool card that prints a family's line, and how a family's game casts it. A one-face card is itself.
/// An adventurer card has each face's own name, cost and type (CR 715.2b, 720.2b): the front in every zone (CR 715.4,
/// 720.4), the inset only as the spell, cast by its alternative cost (CR 715.3, 720.3).
/// </summary>
internal sealed record FaceCast(string Name, string? ManaCost, string Text, string TypeLine, bool IsInset)
{
    internal static FaceCast Front(CardEntity row) => IsAdventurer(row)
        ? Of(row.Faces[0], inset: false)
        : new(row.Name, row.ManaCost, row.OracleText ?? "", row.TypeLine, false);

    internal static FaceCast Printing(CardEntity row, PrintedLine line) =>
        IsAdventurer(row) && line.Face == row.Faces[1].Name ? Of(row.Faces[1], inset: true) : Front(row);

    /// <summary>The cast of this face of <paramref name="card"/>.</summary>
    internal PriorityAction.CastSpell Cast(Card card) => IsInset
        ? new(card, [], AlternativeCost: new AdventureAlternativeCost(card.AdventureSpec!))
        : new(card, []);

    private static bool IsAdventurer(CardEntity row) => row is { Layout: "adventure", Faces.Count: 2 };

    private static FaceCast Of(CardEntityFace face, bool inset) =>
        new(face.Name, face.ManaCost, face.OracleText ?? "", face.TypeLine ?? "", inset);
}
