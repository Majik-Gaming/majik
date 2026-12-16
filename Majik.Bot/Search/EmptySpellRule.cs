using Majik.Bot.Heuristic;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Bot.Search;

/// <summary>
/// #4318 / #3899 / #6454 — the bot's one rule for a spell that would gain its
/// caster nothing now. Either its effect is empty (Living End with no creature
/// anywhere, a sweeper with nothing to sweep, X damage at X = 0), which the
/// spell's own definition says (<see cref="SpellDefinition.WouldChangeSomething"/>,
/// the analogue of an activated ability's), asked for the X the bot would
/// announce; or every instruction would only help an opponent, only hurt the
/// caster or change nothing (a creature boost with no creature of its own, a team
/// boost with no team), read from the card (<see cref="SpellShape"/>) and judged
/// as the bot's target choice judges each candidate. Read by
/// <see cref="LegalActionEnumerator"/> (every priority cast the heuristic and
/// search agents consider) and by the bot's cascade answer, never by the
/// engine's own legal-action list: a person may cast a spell that does nothing
/// (CR 601.2, 608.2b), only the bot does not propose it.
/// <para>
/// Casting for a cast trigger is legitimate, so a spell is still proposed while
/// its caster has a permanent with prowess (CR 702.108a) or with an ability that
/// triggers on a cast (CR 603.2): the trigger is the point of the cast. It does
/// not excuse harming the caster's own permanent, or a help to an opponent's
/// that they keep.
/// </para>
/// </summary>
internal static class EmptySpellRule
{
    /// <summary>
    /// Whether casting <paramref name="card"/> now would do nothing and gain
    /// nothing. <paramref name="free"/>: the cast pays no mana cost (an
    /// alternative or free cast), so X is 0 (CR 107.3b), or
    /// <paramref name="freeX"/> when the alternative cost defines it.
    /// </summary>
    public static bool DoesNothing(GameContext ctx, Player self, ICard card, bool free, int? freeX = null,
        TargetPools? pools = null)
    {
        if (ctx.SpellDefinitions?.Invoke(card, self) is not { } definition) return false;
        if (IsEmpty(ctx, self, card, definition, free, freeX)) return !HasCastTrigger(self);
        return ServesNoOne(ctx, self, card, definition, pools);
    }

    private static bool IsEmpty(GameContext ctx, Player self, ICard card, SpellDefinition definition, bool free, int? freeX)
    {
        if (definition.WouldChangeSomething is null) return false;
        int? x = definition.HasVariableX
            ? (free || !XCastRule.HasX(card) ? freeX ?? 0 : XCastRule.ChooseX(ctx, self, card))
            : null;
        return !definition.WouldChange(new SpellEmptinessProbe(ctx, self, x));
    }

    /// <summary>
    /// #6454 — whether no instruction of the spell has anyone to serve and nothing
    /// else is worth the cast: no group it changes has a member, and no target slot
    /// offers a candidate the bot's target choice takes for a good one
    /// (<see cref="TargetPolicy.ScoreForEffect"/>). Another printed instruction
    /// (a draw, a token) or a cast trigger is worth it, unless the spell would
    /// leave an opponent's permanent helped when they can use it: past this turn,
    /// or in their own turn (CR 514.2).
    /// </summary>
    private static bool ServesNoOne(GameContext ctx, Player self, ICard card, SpellDefinition definition,
        TargetPools? pools)
    {
        if (SpellShape.Of(card) is not { } shape) return false;
        var couldKeepHelp = shape.Lasts || !ReferenceEquals(ctx.ActivePlayer, self);
        if (shape.AlsoDoes && !couldKeepHelp) return false;
        if (shape.Groups.Any(g => g.HasMember(ctx, self))) return false;

        var requests = definition.TargetRequests;
        var aimed = false;
        var helps = false;
        var harms = false;
        for (var slot = 0; slot < requests.Count; slot++)
        {
            var request = requests[slot];
            if (request.MaxTargets <= 0) continue;
            var effect = TargetEffect.Of(card, request, slot, requests.Count);
            if (effect.Polarity == TargetPolarity.Unknown) return false;
            var spec = request.Spec;
            var chooser = new TargetChooser(self, card, SourceIsSpell: true);
            var pool = pools?.For(spec, ctx, chooser) ?? TargetEvaluator.Pool(spec, ctx, chooser);
            // A required target the offer found and this read does not: not judged.
            if (pool.Count == 0 && request.MinTargets > 0 && request.ModeIndex is null) return false;
            // Nor is a candidate with no side to read.
            if (pool.Any(c => c is not (Player or ICard or IStackObject or StackEntry)
                || TargetPolicy.ScoreForEffect(c, self, effect) > 0 && TargetEvaluator.Admits(spec, c, chooser))) return false;
            aimed = true;
            helps |= effect.Polarity == TargetPolarity.Beneficial;
            harms |= effect.Polarity == TargetPolarity.Harmful && request.MinTargets > 0;
        }
        if (shape.Aims && !aimed) return false;

        var theyKeepTheHelp = helps && couldKeepHelp;
        if (shape.AlsoDoes) return theyKeepTheHelp;
        return !HasCastTrigger(self) || harms || theyKeepTheHelp;
    }

    /// <summary>One priority decision, one chooser. A phrase selector gathers the same
    /// objects for every spell with that phrase. Other selectors can read the source.
    /// Always recheck Admits for the actual spell (CR 702.16b, protection).</summary>
    internal sealed class TargetPools
    {
        private readonly Dictionary<Selector, IReadOnlyList<object>> _phrases = new();

        public IReadOnlyList<object> For(TargetSpec spec, GameContext ctx, TargetChooser chooser)
        {
            if (spec.Filter != Selector.Described(spec.Description))
                return TargetEvaluator.Pool(spec, ctx, chooser);
            if (!_phrases.TryGetValue(spec.Filter, out var pool))
                _phrases.Add(spec.Filter, pool = TargetEvaluator.Pool(spec, ctx, chooser));
            return pool;
        }
    }

    private static bool HasCastTrigger(Player self) =>
        self.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Any(p => CombatAbilities.HasKeyword(p, "Prowess")
                // Not a "when you cast this spell" ability, which works from the stack only.
                || p.Abilities.OfType<TriggeredAbility>().Any(t =>
                    t.Condition.EventType == typeof(SpellCastEvent) && t.ActiveZones.Contains(ZoneType.Battlefield)));
}
