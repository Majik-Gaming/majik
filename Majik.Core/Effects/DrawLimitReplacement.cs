using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>CR 121.2b, 614.17 — cap actual draws this turn for each affected player.</summary>
internal sealed class DrawLimitReplacement(Permanent source, int maximum, bool opponentsOnly)
    : IReplacementEffect<DrawCardIntent>
{
    public bool IsProhibition => true;
    public bool OneShot => false;
    public object? Tag => null;

    public bool Applies(DrawCardIntent intent, IReadOnlyList<object> history) =>
        intent.Player.CardsDrawnThisTurn + intent.Ahead >= maximum && !intent.Player.HasLost &&
        source.Zone == ZoneType.Battlefield && !source.IsFaceDown &&
        (!opponentsOnly || (source.Controller is { } controller && ContextOpponents.AreOpposed(controller, intent.Player)));

    public DrawCardIntent? Replace(DrawCardIntent intent, IReadOnlyList<object> history) => null;
}
