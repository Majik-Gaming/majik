using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Players;
using Majik.Core.Stack;

namespace Majik.Core.Players.Agents;

/// <summary>
/// #3667 — keeps a bot's label-based default target inside the engine's legal
/// pool. The bots guess a target from the request's label ("any target" → the
/// opponent, "spell" → the top of the stack); with a synthesized pool on the
/// request (<see cref="TargetRequest.CandidatesSynthesized"/>) the guess is
/// kept only when it is legal, and otherwise replaced by a legal one.
/// </summary>
public static class TargetPoolDefaults
{
    /// <summary>The label's <paramref name="guess"/> when it is in the pool and
    /// not already picked; otherwise, for a pool of spells or abilities, the
    /// opponent's topmost one (CR 405.1: last in is first out); otherwise the
    /// first pool member <paramref name="self"/> does not control. Null when
    /// only <paramref name="self"/>'s spells and abilities remain (a bot does
    /// not counter its own). Without a synthesized pool the guess is returned
    /// unchanged.</summary>
    public static object? WithinPool(object? guess, TargetRequest request, IReadOnlyCollection<object> picked, Player self)
    {
        if (!request.CandidatesSynthesized) return guess;
        var pool = request.LegalCandidates
            .Where(c => !picked.Contains(c, ReferenceEqualityComparer.Instance))
            .ToList();
        // CR 608.2b, 608.2g: aimed at the object resolving now, it would find its target gone.
        if (self.Game?.Services.Stack is { } stack)
            pool.RemoveAll(c => c is IStackObject o && stack.IsResolving(o));
        var stackObjects = pool.OfType<IStackObject>().ToList();
        // #4299 / CR 701.5b: an uncounterable spell is a legal target, but countering
        // it changes nothing; keep the guess only when no counterable one is left.
        var guessWastes = guess is Majik.Core.Spells.ISpell wasted && !IsCounterable(wasted)
            && stackObjects.Any(o => !ReferenceEquals(o.Controller, self) && IsCounterable(o));
        if (guess != null && !guessWastes && pool.Contains(guess, ReferenceEqualityComparer.Instance)) return guess;

        if (stackObjects.Count > 0)
        {
            return stackObjects.LastOrDefault(o => !ReferenceEquals(o.Controller, self) && IsCounterable(o))
                ?? stackObjects.LastOrDefault(o => !ReferenceEquals(o.Controller, self))
                ?? pool.FirstOrDefault(c => c is not IStackObject);
        }

        return pool.FirstOrDefault(c => !IsSelfSide(c, self)) ?? pool.FirstOrDefault();
    }

    /// <summary>False for a spell that "can't be countered" (CR 701.5b); abilities
    /// and every other stack object can be countered by what counters them.</summary>
    public static bool IsCounterable(IStackObject o) => Majik.Core.Rules.CounterRules.CanBeCountered(o);

    /// <summary>False when a required target of a non-modal spell can only be
    /// one of <paramref name="ctx"/>'s own player's spells or abilities: legal,
    /// but a bot does not counter its own (nor a spell that can't be countered) (and would otherwise cast it only to
    /// have the cast reversed for want of a target it will choose).</summary>
    public static bool HasOpposingStackTarget(Majik.Core.Game.SpellDefinition definition, Majik.Core.Game.GameContext ctx)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(ctx);
        if (definition.Modes.Count > 0) return true;
        if (definition.Effect is EffectDef.CopySpell)
            return RequiredPools(definition, ctx).All(pool => pool.Any(candidate => CanCopy(candidate, ctx)));
        foreach (var pool in RequiredPools(definition, ctx))
        {
            if (pool.Count == 0 || !pool.All(o => o is IStackObject)) continue;
            // #4299 / CR 701.5b: nor does it aim at an uncounterable spell (the counter
            // would change nothing); every bot's choice of what to counter goes through here.
            if (!pool.OfType<IStackObject>().Any(o => !ReferenceEquals(o.Controller, ctx.Self) && IsCounterable(o))) return false;
        }
        return true;
    }

    /// <summary>A spell to copy from the public target pool. A forced cast can still pick any legal target.</summary>
    public static IReadOnlyList<object>? PickSpellToCopy(TargetRequest request, GameContext game)
    {
        if (request is not { Effect: EffectDef.CopySpell, CopyRetarget: null }) return null;
        var target = request.LegalCandidates.Where(candidate => CanCopy(candidate, game))
            .MaxBy(candidate => Rules.SpellManaValue.Of((Spell)StackEntry.Unwrap(candidate)))
            ?? request.LegalCandidates.FirstOrDefault();
        return target is null ? [] : [target];
    }

    private static bool CanCopy(object candidate, GameContext game) =>
        StackEntry.Unwrap(candidate) is Spell { CannotBeCopied: false } spell
        && !game.Stack.IsResolving(spell);

    private static IEnumerable<IReadOnlyList<object>> RequiredPools(
        Majik.Core.Game.SpellDefinition definition, Majik.Core.Game.GameContext ctx) =>
        definition.TargetRequests.Where(request => request.MinTargets > 0).Select(request =>
            Majik.Core.Targeting.TargetCollection.ResolveLivePool(request, ctx, synthesizeWhenEmpty: true));

    /// <summary>True when a required target of a non-modal spell is the object resolving now or
    /// the asked player's own: cast during that resolution (CR 608.2g), the spell would do nothing
    /// against the first (CR 608.2b), and a bot does not aim at the second.</summary>
    public static bool AimsOnlyAtResolving(Majik.Core.Game.SpellDefinition definition, Majik.Core.Game.GameContext ctx)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(ctx);
        if (ctx.Stack?.CurrentlyResolving is null || definition.Modes.Count > 0 || definition.Effect is EffectDef.CopySpell) return false;
        foreach (var pool in RequiredPools(definition, ctx))
        {
            if (pool.Any(o => o is IStackObject s && ctx.Stack.IsResolving(s))
                && pool.All(o => o is IStackObject s && (ctx.Stack.IsResolving(s) || ReferenceEquals(s.Controller, ctx.Self))))
                return true;
        }
        return false;
    }

    /// <summary>#3699 — the permanents an activated ability's own costs
    /// sacrifice ("{T}, Sacrifice Ghost Quarter: ...").</summary>
    public static IReadOnlyList<Permanent> SacrificedByCosts(Majik.Core.Abilities.IActivatedAbility ability)
    {
        ArgumentNullException.ThrowIfNull(ability);
        return ability.Costs.OfType<Majik.Core.Costs.AdditionalCost>()
            .Where(c => c.CostType == Majik.Core.Costs.AdditionalCostType.Sacrifice && c.Permanent != null)
            .Select(c => c.Permanent!)
            .ToList();
    }

    /// <summary>#4145 — as <see cref="SacrificedByCosts(Majik.Core.Abilities.IActivatedAbility)"/>,
    /// with the creature <paramref name="self"/> would choose for a "sacrifice
    /// a creature" cost (<see cref="CreatureSacrificeActivationPolicy.Fodder"/>):
    /// Yawgmoth's counter aimed at the creature its cost then sacrifices
    /// would leave the ability with no legal target, and it would not resolve
    /// (CR 608.2b).</summary>
    public static IReadOnlyList<Permanent> SacrificedByCosts(Majik.Core.Abilities.IActivatedAbility ability, Player self)
    {
        ArgumentNullException.ThrowIfNull(self);
        var sacrificed = SacrificedByCosts(ability);
        return CreatureSacrificeActivationPolicy.Fodder(ability, self) is { } fodder
            ? sacrificed.Append(fodder).ToList()
            : sacrificed;
    }

    /// <summary>#3699 — false when a required target of
    /// <paramref name="ability"/> could only be a permanent its own costs
    /// sacrifice. Targets are chosen before costs are paid (CR 602.2b, 601.2c,
    /// 601.2h), so that choice is legal, but the cost removes the target and the
    /// ability does nothing (CR 608.2b): a bot does not activate it.</summary>
    public static bool HasTargetSurvivingCosts(Majik.Core.Abilities.ActivatedAbility ability, Majik.Core.Game.GameContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(ctx);
        var sacrificed = SacrificedByCosts(ability);
        if (sacrificed.Count == 0) return true;
        foreach (var request in ability.TargetRequests)
        {
            if (request.MinTargets <= 0 || request.DistinctFromRequest.HasValue) continue;
            var pool = Majik.Core.Targeting.TargetCollection.ResolveLivePool(request, ctx, synthesizeWhenEmpty: true, ability.Source);
            if (pool.Count(c => !sacrificed.Contains(c)) < request.MinTargets) return false;
        }
        return true;
    }

    /// <summary>#3699 — <paramref name="request"/> without the permanents
    /// <paramref name="sacrificed"/> by the costs of the ability being
    /// activated, when enough other candidates remain for the targets it
    /// requires; otherwise unchanged.</summary>
    public static TargetRequest WithoutSacrificed(TargetRequest request, IReadOnlyCollection<Permanent> sacrificed)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sacrificed);
        if (sacrificed.Count == 0) return request;
        // Only while still on the battlefield: once paid, the card is a new
        // object (CR 400.7) a later request may rightly name.
        var kept = request.LegalCandidates
            .Where(c => c is not Permanent p || !sacrificed.Contains(p) || p.Controller?.Zones.Battlefield.ContainsCard(p) != true)
            .ToList();
        // An optional target ("up to one") is better left unchosen than aimed at
        // what the cost removes: with its only target gone the ability does not
        // resolve at all (CR 608.2b).
        if (kept.Count == request.LegalCandidates.Count || kept.Count < request.MinTargets) return request;
        return request.WithCandidates(kept);
    }

    private static bool IsSelfSide(object c, Player self) => c switch
    {
        Player p => ReferenceEquals(p, self),
        Permanent perm => ReferenceEquals(perm.Controller, self),
        ICard card => ReferenceEquals(card.Owner, self),
        _ => false,
    };
}