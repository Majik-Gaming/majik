using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;

namespace Majik.Core.Combat;

/// <summary>
/// Pure functions answering "is this attack / block declaration legal?"
/// per CR 508/509 + keyword interactions. CombatFlow consults these
/// before accepting a CombatPlan / BlockPlan.
/// </summary>
public static class BlockLegality
{
    /// <summary>CR 702.3b — defender stops this attack unless a rule grants permission.</summary>
    public static bool DefenderStopsAttack(Permanent creature, ContinuousEffectsService? effects = null) =>
        CombatAbilities.HasDefender(creature)
        && (effects ?? creature.ActiveEffects)?.CanIgnoreDefender(creature) != true;

    /// <summary>
    /// CR 508.1a / 508.1c — a creature can attack unless it has defender or
    /// summoning sickness (without haste), is tapped, or is under a "can't
    /// attack" effect (Pacifism, Orim's Chant). <paramref name="effects"/> is
    /// the game's continuous-effects service; null reads the creature's own.
    /// </summary>
    public static bool CanAttack(Permanent creature, out string reason, ContinuousEffectsService? effects = null)
    {
        var single = default(DeclarationAnswers);
        return CanAttack(creature, out reason, effects, ref single);
    }

    internal static bool CanAttack(Permanent creature, out string reason, ContinuousEffectsService? effects,
        ref DeclarationAnswers answers, bool afterUntap = false, bool withHaste = false, bool asCreature = false)
    {
        if (creature.IsBattle)
        {
            reason = "a battle can't attack";
            return false;
        }
        if (!asCreature && !creature.IsEffectivelyCreature())
        {
            reason = "it is not a creature";
            return false;
        }
        if ((effects ?? creature.ActiveEffects)?.HasRestriction(creature, CombatRestriction.CannotAttack, ref answers) == true)
        {
            reason = "an effect says it can't attack";
            return false;
        }
        if (DefenderStopsAttack(creature, effects))
        {
            reason = "creature has defender";
            return false;
        }
        if (!afterUntap && creature.IsTapped)
        {
            reason = "creature is tapped";
            return false;
        }
        if (!withHaste && creature.HasSummoningSickness && !CombatAbilities.HasHaste(creature))
        {
            reason = "creature has summoning sickness";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    // Use the same declaration rules when the bot considers a spell that untaps the attacker, and may give it haste.
    internal static bool CanAttackAfterUntap(Permanent creature, ContinuousEffectsService? effects, bool withHaste = false,
        bool asCreature = false)
    {
        var answers = default(DeclarationAnswers);
        return CanAttack(creature, out _, effects, ref answers, afterUntap: true, withHaste, asCreature);
    }

    /// <summary>
    /// CR 509.1a / 509.1b — whether <paramref name="blocker"/> may block
    /// <paramref name="attacker"/>: the blocker is an untapped creature that
    /// can block, and every restriction between the two is obeyed (flying and
    /// reach, "can block only creatures with flying", "can't be blocked except
    /// by …", protection, "can't block" and "can't be blocked" effects).
    /// Restrictions on the whole declaration (menace, "can't block alone",
    /// must-block requirements) are checked by
    /// <see cref="CombatDeclarationRules.ValidateBlocks"/>.
    /// <paramref name="effects"/> is the game's continuous-effects service;
    /// null reads the creatures' own.
    /// </summary>
    public static bool CanBlock(Permanent blocker, Permanent attacker, out string reason, ContinuousEffectsService? effects = null)
    {
        var refusal = Refusal(blocker, attacker, effects);
        // The words of a restriction between the two carry the rule they come from; a fixed reason is as it was written.
        reason = refusal is { Rule: not null } ? $"{refusal.Value.Describe(blocker, attacker)} (CR 509.1b)" : refusal?.Describe(blocker, attacker) ?? string.Empty;
        return refusal is null;
    }

    /// <summary>CR 509.1a / 509.1b — <see cref="CanBlock"/> without its reason: what an offer asks for each blocker and
    /// attacker, so that nothing is written for the pairs it leaves out.</summary>
    public static bool CanBlock(Permanent blocker, Permanent attacker, ContinuousEffectsService? effects) =>
        Refusal(blocker, attacker, effects) is null;

    // CR 509.1b. A bot can ask after a proposed attack has changed flying or reach.
    internal static bool CanBlock(Permanent blocker, Permanent attacker, ContinuousEffectsService? effects,
        bool attackerFlying, bool blockerCanBlockFlying) =>
        Refusal(blocker, attacker, effects, attackerFlying, blockerCanBlockFlying) is null;

    internal static bool CanBlockAfterUntap(Permanent blocker, Permanent attacker, ContinuousEffectsService? effects) =>
        Refusal(blocker, attacker, effects, afterUntap: true) is null;

    /// <summary>The first thing that forbids the pair, or null. The restriction between the two (CR 509.1b) is returned as the
    /// rule itself: its words are written by <see cref="BlockRefusal.Describe"/> when the refusal is reported, not here.</summary>
    internal static BlockRefusal? Refusal(Permanent blocker, Permanent attacker, ContinuousEffectsService? effects,
        bool? attackerFlying = null, bool? blockerCanBlockFlying = null, bool afterUntap = false)
    {
        var fx = effects ?? blocker.ActiveEffects ?? attacker.ActiveEffects;
        var single = default(DeclarationAnswers);
        return BlockerRefusal(blocker, fx, ref single, afterUntap)
            ?? (CannotBeBlocked(attacker, fx, ref single)
                ? new BlockRefusal("attacker can't be blocked")
                : PairRefusal(blocker, attacker, fx, ref single, attackerFlying, blockerCanBlockFlying));
    }

    // CR 509.1a–b — the part of Refusal that is about the blocker alone, whatever it would block, and the part about the
    // attacker alone. An offer asks each once for each creature (BlockBoard), so a restriction with a condition ("can't
    // block unless you control ...") is read once, not once for every pair.
    internal static BlockRefusal? BlockerRefusal(Permanent blocker, ContinuousEffectsService? fx, ref DeclarationAnswers answers,
        bool afterUntap = false)
    {
        if (blocker.IsBattle) return new("a battle can't block");
        if (!blocker.IsEffectivelyCreature()) return new("blocker is not a creature");
        if (!afterUntap && blocker.IsTapped) return new("blocker is tapped");
        if (CombatAbilities.HasCantBlock(blocker)) return new("blocker can't block");
        return fx is not null && fx.HasRestriction(blocker, CombatRestriction.CannotBlock, ref answers)
            ? new("an effect says the blocker can't block")
            : null;
    }

    // The caller has already checked the blocker against its own service. With no explicit service,
    // detached creatures can disagree about which one to use. Preserve Refusal's per-pair fallback
    // and never reuse an attacker answer from a different service.
    internal static bool OfferedPair(Permanent blocker, Permanent attacker, ContinuousEffectsService? effects,
        ref bool? unblockable, ref DeclarationAnswers answers)
    {
        if (effects is null && !ReferenceEquals(blocker.ActiveEffects, attacker.ActiveEffects))
            return CanBlock(blocker, attacker, effects);
        var fx = effects ?? blocker.ActiveEffects;
        return !(unblockable ??= CannotBeBlocked(attacker, fx, ref answers)) && PairRefusal(blocker, attacker, fx, ref answers) is null;
    }

    private static bool CannotBeBlocked(Permanent attacker, ContinuousEffectsService? fx, ref DeclarationAnswers answers) =>
        fx is not null && fx.HasRestriction(attacker, CombatRestriction.CannotBeBlocked, ref answers)
        || CombatAbilities.CantBeBlocked(attacker)
        || CombatDeclarationRules.MaxBlockers(attacker, fx) is { } maximum && maximum < CombatDeclarationRules.MinBlockers(attacker);

    // The part about the two together, for a blocker and an attacker the two parts above let through.
    private static BlockRefusal? PairRefusal(Permanent blocker, Permanent attacker, ContinuousEffectsService? fx,
        ref DeclarationAnswers answers, bool? attackerFlying = null, bool? blockerCanBlockFlying = null)
    {
        if (AttackerProtectedFrom(attacker, blocker, fx)) return new("attacker has protection from the blocker");
        if (EvasionForbids(blocker, attacker, fx, ref answers) is { } evasion) return evasion;
        var flies = attackerFlying ?? CombatAbilities.HasFlying(attacker);
        if (flies && !(blockerCanBlockFlying ?? CombatAbilities.CanBlockFlying(blocker)))
            return new("attacker has flying; blocker lacks flying or reach");

        // CR 509.1b — "This creature can block only creatures with flying" (Brazen Borrower, Shacklegeist, Pinnacle
        // Emissary's Drone token). The symmetric counterpart to the flyer check above: such a blocker may be declared only
        // against a flying attacker.
        if (CombatAbilities.CanBlockOnlyCreaturesWithFlying(blocker) && !flies)
            return new("blocker can block only creatures with flying; attacker has no flying");

        // CR 509.1b — a restriction between the two ("can't be blocked by F", "can't be blocked except by F", "can't
        // block F") is data held by the game's effects, asked once for this pair. Restrictions intersect: any one that
        // forbids the pair forbids it, besides flying, protection and the rest.
        return fx?.ForbiddenBlock(attacker, blocker) is { } rule ? new(Rule: rule) : null;
    }

    /// <summary>CR 702.16f — an attacker with protection from a quality the
    /// blocker has can't be blocked by it. The one predicate (#3892).</summary>
    private static bool AttackerProtectedFrom(Permanent attacker, Permanent blocker, ContinuousEffectsService? fx) =>
        Majik.Core.Rules.Protection.IsProtectedFrom(attacker, blocker);

    /// <summary>
    /// The evasion ability that forbids this blocker from blocking this
    /// attacker, or null when none does. The defending player is the
    /// blocker's controller (CR 506.2).
    /// </summary>
    private static BlockRefusal? EvasionForbids(Permanent blocker, Permanent attacker, ContinuousEffectsService? fx,
        ref DeclarationAnswers answers)
    {
        // CR 702.28b — a creature with shadow can block or be blocked by only
        // creatures with shadow.
        var attackerShadow = CombatAbilities.HasShadow(attacker);
        var blockerShadow = CombatAbilities.HasShadow(blocker);
        if (attackerShadow && !blockerShadow) return new("attacker has shadow; blocker doesn't (CR 702.28b)");
        if (blockerShadow && !attackerShadow) return new("blocker has shadow, so it can block only creatures with shadow (CR 702.28b)");

        // CR 702.31b — horsemanship: can't be blocked except by creatures with
        // horsemanship (a creature with horsemanship may block one without).
        if (CombatAbilities.HasHorsemanship(attacker) && !CombatAbilities.HasHorsemanship(blocker))
            return new("attacker has horsemanship; blocker doesn't (CR 702.31b)");

        var blockerIsArtifact = (fx ?? blocker.ActiveEffects)?.HasSettledType(blocker, CardType.Artifact)
            ?? CurrentCharacteristics.Types(blocker).Contains(CardType.Artifact);

        // CR 702.36b — fear: only artifact creatures and/or black creatures.
        if (CombatAbilities.HasFear(attacker) && !blockerIsArtifact
            && !CurrentCharacteristics.Colors(blocker).Contains(ManaColor.Black))
            return new("attacker has fear; blocker is neither an artifact nor black (CR 702.36b)");

        // CR 702.13b — intimidate: only artifact creatures and/or creatures
        // that share a colour with it.
        if (CombatAbilities.HasIntimidate(attacker) && !blockerIsArtifact
            && !CurrentCharacteristics.Colors(blocker).Overlaps(CurrentCharacteristics.Colors(attacker)))
            return new("attacker has intimidate; blocker is not an artifact and shares no colour with it (CR 702.13b)");

        // CR 702.118b — skulk: can't be blocked by creatures with greater power.
        if (CombatAbilities.HasSkulk(attacker) && blocker.GetEffectivePower() > attacker.GetEffectivePower())
            return new("attacker has skulk; blocker has greater power (CR 702.118b)");

        // The offer only pairs this attacker with its defending seat's blockers (CR 506.2, 802.4).
        return (blocker.Controller ?? blocker.Owner) is { } defender
            && LandwalkEvasion.Forbids(attacker, defender, fx, ref answers) is { } walk
            ? new BlockRefusal(Walk: walk)
            : null;
    }

    /// <summary>
    /// CR 702.110a — menace: can't be blocked except by two or more creatures.
    /// Returns true iff this attacker's menace restriction is satisfied by
    /// the declared blocker count (or it has no menace).
    /// </summary>
    public static bool MenaceSatisfied(Permanent attacker, int blockerCount)
    {
        if (!CombatAbilities.HasMenace(attacker)) return true;
        if (blockerCount == 0) return true; // unblocked is fine; menace only restricts who CAN block
        return blockerCount >= 2;
    }

    /// <summary>
    /// CR 509.1b — parameterised "can't be blocked except by N or more
    /// creatures" restriction (e.g. Troll of Khazad-dûm requires N≥3).
    /// Returns true iff no such restriction exists on the attacker, or the
    /// <paramref name="blockerCount"/> is zero (going unblocked is always
    /// legal — the restriction only governs who may participate in a block),
    /// or <paramref name="blockerCount"/> ≥ N.
    /// </summary>
    public static bool MinBlockersSatisfied(Permanent attacker, int blockerCount)
    {
        var n = CombatAbilities.GetMinBlockerRestriction(attacker);
        if (n == null) return true;
        if (blockerCount == 0) return true; // unblocked is always legal
        return blockerCount >= n.Value;
    }
}
