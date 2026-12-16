using Majik.Bot.Heuristic;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Bot.Search;

/// <summary>
/// #4318 / #3899 / #6454 — the bot's one rule for a spell whose effect would be empty
/// now or would serve only the opposing side. The spell's own definition describes
/// what it acts on, including the X the bot would announce.
/// <see cref="LegalActionEnumerator"/> (every priority cast the heuristic and
/// search agents consider) and the bot's cascade answer use this rule independently
/// of the engine's legal-action list (CR 601.2, 608.2b).
/// </summary>
internal static class EmptySpellRule
{
    [Flags]
    private enum Impact { Empty = 0, CouldHelp = 1, WrongSide = 2 }

    public static bool DoesNothing(GameContext ctx, Player self, ICard card, bool free, int? freeX = null,
        TargetPools? pools = null)
    {
        if (ctx.SpellDefinitions?.Invoke(card, self) is not { } definition) return false;
        // Preserve the engine's existing emptiness probe, including the announced X (CR 107.3b).
        if (definition.WouldChangeSomething is not null)
        {
            int? x = definition.HasVariableX
                ? (free || !XCastRule.HasX(card) ? freeX ?? 0 : XCastRule.ChooseX(ctx, self, card))
                : null;
            if (!definition.WouldChange(new SpellEmptinessProbe(ctx, self, x)))
                return !CastPayoffs.CouldPayOff(self, card);
        }

        if (definition.Modes.Count > 0 || definition.HasVariableX || definition.AdditionalCostsOrEmpty.Count > 0)
            return false;
        var judge = new SpellImpact(ctx, self, card, definition, pools);
        var impact = definition.GroupPump is { } group
            ? judge.Group(TargetEffect.OfStats(group.Power, group.Toughness), sweep: group.Group)
            : definition.MovesTarget != default
                ? judge.Target(0, TargetEffect.OfMovement(definition.MovesTarget), temporary: false)
                : judge.Effect(SpellShape.Of(card, definition));

        if ((impact & Impact.CouldHelp) != 0) return false;
        // An intrinsic cast trigger may have its own effect and targets (CR 603.2, 702.40a).
        if (card.Abilities.Any(a => a is ITriggeredAbility trigger && trigger.Condition.EventType == typeof(SpellCastEvent)
            && trigger.ActiveZones.Contains(ZoneType.Stack))) return false;
        return (impact & Impact.WrongSide) != 0 || !CastPayoffs.CouldPayOff(self, card, allowUnknown: true);
    }

    private readonly record struct SpellImpact(GameContext Ctx, Player Self, ICard Card,
        SpellDefinition Definition, TargetPools? Pools)
    {
        public Impact Effect(EffectDef? effect)
        {
            if (effect is EffectDef.Sequence sequence)
            {
                if (sequence.Steps.Any(Independent)) return Impact.CouldHelp;
                var impact = Impact.Empty;
                foreach (var step in sequence.Steps)
                {
                    impact |= Effect(step);
                    if ((impact & Impact.CouldHelp) != 0) break;
                }
                return impact;
            }
            return effect?.DescribeRecipientChange() switch
            {
                { Who: Affected.Target { JoinedSource: null } target } change =>
                    Target(target.Slot, TargetEffect.Of(change), change.Temporary),
                { Who: Affected.Each each } change => Group(TargetEffect.Of(change), each),
                _ => Impact.CouldHelp,
            };
        }

        private static bool Independent(EffectDef? effect) => effect is
            EffectDef.Draw or EffectDef.GainLife or EffectDef.CreateCreatureTokens;

        public Impact Group(TargetEffect effect, Affected.Each? each = null,
            Majik.Core.CardData.SpellTemplates.SweepDescription? sweep = null)
        {
            if (effect.Polarity == TargetPolarity.Unknown) return Impact.CouldHelp;
            var impact = Impact.Empty;
            foreach (var player in Ctx.AllPlayers)
            {
                foreach (var card in player.Zones.Battlefield.GetCards())
                {
                    if (card is not Permanent permanent || (each is not null
                        ? !each.Includes(permanent, Self)
                        : !permanent.IsEffectivelyCreature() || !sweep!.Matches(permanent, Self, Ctx.TurnState))) continue;
                    if (TargetPolicy.ScoreForEffect(permanent, Self, effect) > 0) return Impact.CouldHelp;
                    impact = Impact.WrongSide;
                }
            }
            return impact;
        }

        public Impact Target(int slot, TargetEffect effect, bool temporary)
        {
            if (effect.Polarity == TargetPolarity.Unknown || slot >= Definition.TargetRequests.Count)
                return Impact.CouldHelp;
            var request = Definition.TargetRequests[slot];
            if (request.DistinctFromRequest is not null || request.ControlledByRequest is not null)
                return Impact.CouldHelp;
            var spec = request.Spec;
            var chooser = new TargetChooser(Self, Card, SourceIsSpell: true);
            var pool = Pools?.For(spec, Ctx, chooser) ?? TargetEvaluator.Pool(spec, Ctx, chooser);
            foreach (var candidate in pool)
            {
                if (candidate is not (Player or ICard or IStackObject or StackEntry)) return Impact.CouldHelp;
                if ((TargetPolicy.ScoreForEffect(candidate, Self, effect) > 0 || effect.CanSave(Ctx, Self, candidate))
                    && TargetEvaluator.Admits(spec, candidate, chooser)) return Impact.CouldHelp;
            }
            if (request.MinTargets == 0) return Impact.Empty;
            if (pool.Count == 0) return Impact.CouldHelp;
            return effect.Polarity == TargetPolarity.Beneficial && temporary && ReferenceEquals(Ctx.ActivePlayer, Self)
                ? Impact.Empty : Impact.WrongSide;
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
