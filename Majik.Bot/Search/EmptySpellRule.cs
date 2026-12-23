using Majik.Bot.Heuristic;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Stack;
using Majik.Core.Targeting;

namespace Majik.Bot.Search;

/// <summary>
/// #4318 / #3899 / #6454 — the bot's one rule for a spell whose effect would be empty
/// now (Living End with no creature anywhere, a sweeper with nothing to sweep, X damage
/// at X = 0), or would only help the other side or hurt its own (Giant Growth with only
/// an opposing creature). The spell's definition says what it acts on
/// (<see cref="SpellDefinition.WouldChangeSomething"/>, for the X the bot would announce)
/// and what it does (<see cref="SpellDefinition.Effect"/>). An effect, mode or cost that
/// is not known to be useless leaves the spell eligible. Read by
/// <see cref="LegalActionEnumerator"/> (every priority cast the heuristic and
/// search agents consider) and by the bot's cascade answer, never by the
/// engine's own legal-action list: a person may cast a spell that does nothing
/// (CR 601.2, 608.2b), only the bot does not propose it.
/// </summary>
internal static class EmptySpellRule
{
    [Flags]
    private enum Impact { Empty = 0, CouldHelp = 1, WrongSide = 2 }

    /// <summary>
    /// Whether casting <paramref name="card"/> now would gain nothing.
    /// <paramref name="free"/>: the cast pays no mana cost (an
    /// alternative or free cast), so X is 0 (CR 107.3b), or
    /// <paramref name="freeX"/> when the alternative cost defines it.
    /// <paramref name="pools"/>: target pools shared by one decision.
    /// </summary>
    public static bool DoesNothing(GameContext ctx, Player self, ICard card, bool free, int? freeX = null,
        TargetPools? pools = null)
    {
        if (ctx.SpellDefinitions?.Invoke(card, self) is not { } definition) return false;
        if (definition.WouldChangeSomething is not null)
        {
            int? x = definition.HasVariableX
                ? (free || !XCastRule.HasX(card) ? freeX ?? 0 : XCastRule.ChooseX(ctx, self, card))
                : null;
            // Casting for the trigger is legitimate: prowess (CR 702.108a).
            if (!definition.WouldChange(new SpellEmptinessProbe(ctx, self, x))) return !HasProwess(self);
        }

        // An announced X may size what another effect acts on. Damage has the same recipients for every X above 0.
        if (definition.Effect is not { } effect || definition.Modes.Count > 0
            || (definition.HasVariableX && effect is not EffectDef.DealDamage)
            || definition.AdditionalCostsOrEmpty.Count > 0) return false;
        var impact = new SpellImpact(ctx, self, card, definition, pools).Effect(effect);
        if ((impact & Impact.CouldHelp) != 0) return false;
        // Storm and the like: the spell's own cast trigger has its own effect (CR 603.2, 702.40a).
        if (card.Abilities.Any(OnACast)) return false;
        return (impact & Impact.WrongSide) != 0 || !HasCastTrigger(self);
    }

    private static bool HasProwess(Player self) =>
        self.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Any(p => CombatAbilities.HasKeyword(p, "Prowess"));

    /// <summary>Whether a spell cast by <paramref name="self"/> might trigger something of theirs.
    /// Which spells it wants is code that can't be asked ahead of the cast, so any counts.</summary>
    private static bool HasCastTrigger(Player self) =>
        self.Zones.Battlefield.GetCards().OfType<Permanent>().Any(p => p.EffectiveAbilities.Any(OnACast))
        || self.Emblems.Any(e => e.Abilities.Any(OnACast));

    private static bool OnACast(IAbility ability) =>
        ability is ITriggeredAbility { Condition.EventType: var type } && type == typeof(SpellCastEvent);

    private readonly record struct SpellImpact(GameContext Ctx, Player Self, ICard Card,
        SpellDefinition Definition, TargetPools? Pools)
    {
        public Impact Effect(EffectDef effect)
        {
            if (effect is EffectDef.Sequence sequence)
            {
                // Before any target work: a card or a token is worth the cast on its own.
                if (sequence.Steps.Any(Independent)) return Impact.CouldHelp;
                var impact = Impact.Empty;
                foreach (var step in sequence.Steps)
                {
                    impact |= Effect(step);
                    if ((impact & Impact.CouldHelp) != 0) break;
                }
                return impact;
            }
            // A bounce is not judged: returning the bot's own threatened permanent saves it (CR 400.7, 608.2b). Which
            // permanent it takes by choice is still the target policy's.
            if (effect is EffectDef.ReturnTargetToOwnersHand) return Impact.CouldHelp;
            return effect.DescribeRecipientChange() switch
            {
                { Who: Affected.Target { JoinedSource: null } target } change =>
                    Target(target.Slot, TargetEffect.Of(change)),
                { Who: Affected.Each each } change => Group(TargetEffect.Of(change), each),
                _ => Impact.CouldHelp,
            };
        }

        private static bool Independent(EffectDef effect) => effect is
            EffectDef.Draw or EffectDef.GainLife or EffectDef.CreateCreatureTokens;

        private Impact Group(TargetEffect effect, Affected.Each each)
        {
            var impact = Impact.Empty;
            foreach (var player in Ctx.AllPlayers)
            {
                foreach (var card in player.Zones.Battlefield.GetCards())
                {
                    if (card is not Permanent permanent || !each.Includes(permanent, Self)) continue;
                    if (TargetPolicy.ScoreForEffect(permanent, Self, effect) > 0) return Impact.CouldHelp;
                    impact = Impact.WrongSide;
                }
            }
            return impact;
        }

        private Impact Target(int slot, TargetEffect effect)
        {
            if (slot >= Definition.TargetRequests.Count) return Impact.CouldHelp;
            var request = Definition.TargetRequests[slot];
            if (request.DistinctFromRequest is not null || request.ControlledByRequest is not null)
                return Impact.CouldHelp;
            var spec = request.Spec;
            var chooser = new TargetChooser(Self, Card, SourceIsSpell: true);
            var pool = Pools?.For(spec, Ctx, chooser) ?? TargetEvaluator.Pool(spec, Ctx, chooser);
            foreach (var candidate in pool)
            {
                if (candidate is not (Player or ICard or IStackObject or StackEntry)) return Impact.CouldHelp;
                if (TargetPolicy.ScoreForEffect(candidate, Self, effect) > 0
                    && TargetEvaluator.Admits(spec, candidate, chooser)) return Impact.CouldHelp;
            }
            if (request.MinTargets == 0) return Impact.Empty;
            if (pool.Count == 0) return Impact.CouldHelp;
            // A required target on the wrong side stays wrong even when a cast trigger might fire.
            return Impact.WrongSide;
        }
    }

    /// <summary>One decision shares phrase pools. Each spell still needs its own source check (CR 702.16b).</summary>
    internal sealed class TargetPools
    {
        private static readonly Selector BattlefieldCreatures = Selector.Permanents(ObjectFilter.Is(CardType.Creature));
        private readonly Dictionary<Selector, IReadOnlyList<object>> _phrases = new();

        public IReadOnlyList<object> For(TargetSpec spec, GameContext ctx, TargetChooser chooser)
        {
            if (spec.Filter != BattlefieldCreatures && spec.Filter != Selector.Described(spec.Description))
                return TargetEvaluator.Pool(spec, ctx, chooser);
            if (!_phrases.TryGetValue(spec.Filter, out var pool))
                _phrases.Add(spec.Filter, pool = TargetEvaluator.Pool(spec, ctx, chooser));
            return pool;
        }
    }
}
