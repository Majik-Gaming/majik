using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Game;

// CR 506.1, 508.1b — what each player's creatures attacked in that player's last finished combat phase.
public sealed partial class Game
{
    // By attacking player: the players attacked, each with the creature that attacked them. No entry when nobody
    // was attacked, and no dictionary until somebody is. The arrays never change, so a copy shares them.
    private Dictionary<Guid, ImmutableArray<(ObjectRef Creature, Guid Attacked)>>? _lastCombats;

    /// <summary>A combat phase of <paramref name="attacking"/> ends: what was declared in it is that player's last
    /// combat, whatever it was before (CR 506.1). Called while the combat is still there to read.</summary>
    internal void RememberCombatPhaseOf(Player attacking)
    {
        var attacks = Combat?.DeclaredAttacksOnPlayers() ?? [];
        if (attacks.IsEmpty) _lastCombats?.Remove(attacking.Id);
        else (_lastCombats ??= [])[attacking.Id] = attacks;
    }

    /// <summary>Whether <paramref name="creature"/>, that object (CR 400.7), was declared attacking
    /// <paramref name="attacked"/> in <paramref name="attacking"/>'s last finished combat phase. An attack on a
    /// planeswalker or battle is none on its controller (CR 508.1b), and a creature put onto the battlefield
    /// attacking was not declared (CR 508.4).</summary>
    internal bool AttackedInLastCombatOf(Player attacking, ObjectRef creature, Player attacked)
    {
        if (_lastCombats is null || !_lastCombats.TryGetValue(attacking.Id, out var attacks)) return false;
        foreach (var attack in attacks)
            if (attack.Creature == creature && attack.Attacked == attacked.Id) return true;
        return false;
    }

    // A copy's cards and players have their source's ids, so the record needs no translation.
    private void CopyLastCombatsFrom(Game source)
    {
        if (source._lastCombats is { Count: > 0 } theirs) _lastCombats = new(theirs);
    }
}
