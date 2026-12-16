using Majik.Core.Cards;
using Majik.Core.Domain.Exceptions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Core.Combat;

/// <summary>
/// Service for validating combat actions according to Magic: The Gathering rules (Rule 508, 509).
/// </summary>
public class CombatValidator
{
    private readonly ContinuousEffectsService? _effects;

    public CombatValidator(ContinuousEffectsService? effects = null)
    {
        _effects = effects;
    }

    /// <summary>
    /// Check if a permanent can attack. Typed <see cref="Permanent"/> (not
    /// <see cref="Creature"/>) so an animated NON-creature C# instance — a
    /// manland (a <see cref="Land"/> effectively a creature via a Layer-4 grant,
    /// CR 613.1c) — can be declared as an attacker (deferral
    /// <c>animated-noncreature-as-combatant</c>, 4B). A real
    /// <see cref="Creature"/> is a <see cref="Permanent"/> and routes unchanged.
    /// </summary>
    public bool CanAttack(Permanent creature, Player activePlayer)
    {
        if (creature == null || activePlayer == null)
        {
            return false;
        }

        // CR 508.1a — only creatures attack. An animated land qualifies via its
        // EFFECTIVE type (CR 613.1c); a plain land / non-creature permanent does
        // not. A real Creature is always effectively a creature.
        if (!creature.IsEffectivelyCreature())
        {
            return false;
        }

        // Creature must be controlled by active player (Rule 508.1a)
        if (creature.Controller != activePlayer)
        {
            return false;
        }

        // Creature must be on the battlefield (Rule 508.1b)
        if (creature.Zone != ZoneType.Battlefield)
        {
            return false;
        }

        // Creature must be untapped (unless has vigilance) (Rule 508.1c)
        if (creature.IsTapped && !CombatAbilities.HasVigilance(creature))
        {
            return false;
        }

        // Creature must not have summoning sickness (unless has haste) (Rule 302.6)
        if (creature.HasSummoningSickness && !CombatAbilities.HasHaste(creature))
        {
            return false;
        }

        // CR 702.3b — a creature with defender can't attack, UNLESS an effect
        // lets it attack this turn "as though it didn't have defender"
        // (CR 508.1a relaxation — Nivix Cyclops). The grant is a per-turn
        // permission flag, not a keyword removal.
        if (CombatAbilities.HasDefender(creature)
            && !creature.CanAttackAsThoughItDidntHaveDefenderThisTurn)
        {
            return false;
        }

        // Per-turn CannotAttack restriction (CR 508.1c) — installed by
        // spells like Orim's Chant / "<X> creatures can't attack this turn".
        if (_effects?.HasRestriction(creature, CombatRestriction.CannotAttack) == true)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Check if a permanent can block an attacker. Typed <see cref="Permanent"/>
    /// so an animated manland can block (deferral
    /// <c>animated-noncreature-as-combatant</c>, 4B); a real <see cref="Creature"/>
    /// routes unchanged.
    /// </summary>
    public bool CanBlock(Permanent creature, Attacker attacker, Player defendingPlayer)
    {
        if (creature == null || attacker == null || defendingPlayer == null)
        {
            return false;
        }

        // CR 509.1a — only the defending player's untapped battlefield creatures can block.
        return creature.Controller == defendingPlayer && creature.Zone == ZoneType.Battlefield
            && !creature.IsTapped && BlockLegality.CanBlock(creature, attacker.Creature, _effects);
    }

    /// <summary>
    /// Check if a player can be attacked.
    /// </summary>
    public bool CanAttackPlayer(Player target, Player attacker)
    {
        if (target == null || attacker == null)
        {
            return false;
        }

        // Cannot attack yourself
        if (target == attacker)
        {
            return false;
        }

        // Target must not have lost
        if (target.HasLost)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Check if a (possibly effective) planeswalker can be attacked. Typed
    /// <see cref="Permanent"/> so a creature-front DFC flipped to its
    /// planeswalker back (CR 711) is a legal target: it must currently carry a
    /// loyalty body (<see cref="Permanent.IsEffectivePlaneswalker"/>) — a real
    /// <see cref="Planeswalker"/> always does — be on the battlefield, not
    /// controlled by the attacker, and not at 0 loyalty.
    /// </summary>
    public bool CanAttackPlaneswalker(Permanent target, Player attacker)
    {
        if (target == null || attacker == null)
        {
            return false;
        }

        // Must currently be a planeswalker (real, or a flipped creature-front
        // DFC carrying a transient loyalty body — CR 711).
        if (!target.IsEffectivePlaneswalker())
        {
            return false;
        }

        // Planeswalker must be on the battlefield
        if (target.Zone != ZoneType.Battlefield)
        {
            return false;
        }

        // Planeswalker must not be controlled by attacker
        if (target.Controller == attacker)
        {
            return false;
        }

        // Planeswalker must not be dead (0 effective loyalty)
        if (target.IsLoyaltyDead())
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Validate a collection of attacker declarations.
    /// </summary>
    public bool IsValidAttackDeclaration(IEnumerable<Permanent> attackers, Player activePlayer, Player? targetPlayer, Permanent? targetPlaneswalker)
    {
        if (attackers == null || activePlayer == null)
        {
            return false;
        }

        var attackerList = attackers.ToList();

        // Must have valid target
        if (targetPlayer == null && targetPlaneswalker == null)
        {
            return false;
        }

        // Validate each attacker
        foreach (var attacker in attackerList)
        {
            if (!CanAttack(attacker, activePlayer))
            {
                return false;
            }

            // Check target validity
            if (targetPlayer != null && !CanAttackPlayer(targetPlayer, activePlayer))
            {
                return false;
            }

            if (targetPlaneswalker != null && !CanAttackPlaneswalker(targetPlaneswalker, activePlayer))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Validate a collection of blocker declarations.
    /// </summary>
    public bool IsValidBlockDeclaration(IEnumerable<(Permanent blocker, Attacker attacker)> blocks, Player defendingPlayer)
    {
        if (blocks == null || defendingPlayer == null)
        {
            return false;
        }

        var blockList = blocks.ToList();
        var blockersUsed = new HashSet<Permanent>();

        foreach (var (blocker, attacker) in blockList)
        {
            // Each blocker can only block once (Rule 509.1)
            if (blockersUsed.Contains(blocker))
            {
                return false;
            }

            // Validate block
            if (!CanBlock(blocker, attacker, defendingPlayer))
            {
                return false;
            }

            blockersUsed.Add(blocker);
        }

        return true;
    }

    /// <summary>
    /// Validate a whole block declaration, restrictions and requirements included (CR 509.1a–c), and its total
    /// cost (509.1d–f). <see cref="BlockRequest"/> is the one judge of a declaration; this asks it, with the
    /// game's costs to block and the creatures of <paramref name="availableBlockers"/> that are untapped
    /// battlefield creatures (509.1a).
    /// </summary>
    public bool IsValidBlockDeclaration(
        IEnumerable<(Permanent blocker, Attacker attacker)> blocks,
        Player defendingPlayer,
        IEnumerable<Attacker> attackers,
        IEnumerable<Permanent> availableBlockers)
    {
        if (blocks == null || defendingPlayer == null || attackers == null || availableBlockers == null)
        {
            return false;
        }

        var declarations = new List<BlockerDeclaration>();
        foreach (var (blocker, attacker) in blocks)
        {
            if (blocker is null || attacker is null) return false;
            declarations.Add(new BlockerDeclaration(blocker, attacker.Creature));
        }

        // As in CombatFlow, offer only attacks on this seat and its permanents (CR 802.4a).
        var request = new BlockRequest(defendingPlayer,
            attackers.Where(a => a != null && AttackTarget.From((object?)a.TargetPlayer ?? a.TargetPlaneswalker)
                ?.DefendingPlayer == defendingPlayer.Id).Select(a => a.Creature).ToArray(),
            availableBlockers.Where(c => c is { Zone: ZoneType.Battlefield } && c.Controller == defendingPlayer).ToArray(),
            _effects, defendingPlayer.Game?.Services.AttackRestrictions);
        return request.Check(new BlockPlan(declarations)) is null;
    }

    // -----------------------------------------------------------------------
    // Creature-tuple forwarding overloads. ValueTuple element types are
    // INVARIANT (a List<(Creature, Attacker)> does NOT convert to an
    // IEnumerable<(Permanent, Attacker)>), so callers that build creature
    // tuples — the bulk of the engine + tests — need an overload that accepts
    // (Creature, Attacker) and projects up to the Permanent core. A real
    // Creature is a Permanent, so the projection is allocation-light and
    // behaviour-identical. (Deferral animated-noncreature-as-combatant, 4B.)
    // -----------------------------------------------------------------------

    /// <summary>Creature-tuple overload of
    /// <see cref="IsValidBlockDeclaration(IEnumerable{ValueTuple{Permanent, Attacker}}, Player)"/>.</summary>
    public bool IsValidBlockDeclaration(IEnumerable<(Creature blocker, Attacker attacker)> blocks, Player defendingPlayer)
        => IsValidBlockDeclaration(
            blocks?.Select(b => ((Permanent)b.blocker, b.attacker))!, defendingPlayer);

    /// <summary>Creature-tuple overload of the must-block-aware
    /// <see cref="IsValidBlockDeclaration(IEnumerable{ValueTuple{Permanent, Attacker}}, Player, IEnumerable{Attacker}, IEnumerable{Permanent})"/>.</summary>
    public bool IsValidBlockDeclaration(
        IEnumerable<(Creature blocker, Attacker attacker)> blocks,
        Player defendingPlayer,
        IEnumerable<Attacker> attackers,
        IEnumerable<Creature> availableBlockers)
        => IsValidBlockDeclaration(
            blocks?.Select(b => ((Permanent)b.blocker, b.attacker))!,
            defendingPlayer,
            attackers,
            availableBlockers);
}
