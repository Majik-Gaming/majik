using Majik.Core.Cards;

namespace Majik.Core.Events;

/// <summary>
/// Rules 116.2b, 708.7, 708.8. A face-down permanent was turned face up, by the special action or by an effect:
/// the same permanent, now with its card's characteristics. It is no zone change and enters nothing.
/// "When this permanent is turned face up" abilities read this event.
/// </summary>
/// <param name="permanent">The permanent, face up, as the card it represented.</param>
/// <param name="faceDownId">The id the face-down object was known by until now (<see cref="Card.FaceDownId"/>).</param>
/// <param name="cardId">The id of the card it is now (<see cref="ICard.InstanceId"/>).</param>
public sealed class PermanentTurnedFaceUp(Permanent permanent, Guid faceDownId, Guid cardId) : GameEvent
{
    public Permanent Permanent { get; } = permanent;

    /// <summary>The id the permanent had while it was face down.</summary>
    public Guid FaceDownId { get; } = faceDownId;

    /// <summary>The id the permanent has now.</summary>
    public Guid CardId { get; } = cardId;
}
