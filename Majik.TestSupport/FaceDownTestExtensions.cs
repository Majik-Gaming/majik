using Majik.Core.Cards;
using Majik.Core.Services;

namespace Majik.TestSupport;

public static class FaceDownTestExtensions
{
    /// <summary>An effect turns <paramref name="permanent"/> face up: the permanent, or null when it stays as it was.</summary>
    public static Permanent? TryTurnFaceUp(this Permanent permanent, ZoneService? zones = null)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        if (!permanent.IsFaceDown) return null;
        permanent.TurnFaceUp();
        return permanent.IsFaceDown ? null : permanent;
    }
}
