using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Abilities;

/// <summary>CR 700.14 and 601.2h: the mana part of a spell's payment. The
/// trigger manager matches this occurrence directly. Only the firings of a
/// completed cast are published.</summary>
internal sealed class SpellManaPayment(Player payer, int before, int after) : GameEvent
{
    internal Player Payer { get; } = payer;

    internal int Before { get; } = before;

    internal int After { get; } = after;
}
