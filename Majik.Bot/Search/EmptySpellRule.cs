using Majik.Bot.Heuristic;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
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
    private static int ChooseX(GameContext ctx, Player self, ICard card) => XCastRule.ChooseX(ctx, self, card);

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
        TargetPools? pools = null, IReadOnlyList<IAdditionalCost>? additional = null, IAlternativeCost? alternative = null,
        bool canWaitForOwnMain = false)
    {
        // CR 702.33g — a kicked cast is judged by the spell it announces.
        var announced = ctx.SpellDefinitions?.Invoke(card, self)?.AsAnnounced(additional);
        if (canWaitForOwnMain && CastJudge.WaitsForPhasingEntry(ctx, card)) return true;
        if (canWaitForOwnMain && announced is { } definition && CastJudge.WaitsForOwnMainBonus(ctx, card, definition))
            return true;
        var fixedX = freeX ?? (free && alternative is null ? 0 : null);
        if (announced is not null && !CastJudge.HasPayableAim(ctx, card, announced, alternative, additional, fixedX,
            withoutPayingManaCost: free && alternative is null)) return true;
        if (announced is not null && CastJudge.WaitsToTapAGroup(ctx, card, announced)) return true;
        if (announced is not null && announced.HasIdleHalf(half =>
            DoesNothing(ctx, self, card, half, free, freeX, pools, alternative, additional))) return true;
        // A modal spell is judged mode by mode, by the judge its modes are then chosen by (CR 601.2b, 700.2).
        return announced is { Effect: EffectDef.Modal } modal
            ? !ModeJudge.Worthwhile(ctx, self, card, modal,
                mode => DoesNothing(ctx, self, card, mode, free, freeX, pools, alternative, additional),
                forTheCast: HasProwess(self), alternative: alternative, additional: additional, fixedX: fixedX,
                free: free && alternative is null)
            : DoesNothing(ctx, self, card, announced, free, freeX, pools, alternative, additional);
    }

    /// <summary>The same of a mode of the spell being cast, read as a spell of its own: what the choice of the mode asks, so
    /// that it agrees with the check before the cast.</summary>
    public static bool HoldsMode(GameContext ctx, Player self, CastInProgress cast, SpellDefinition mode) =>
        DoesNothing(ctx, self, cast.Card, mode, free: cast.Alternative is not null, freeX: null, pools: null, cast.Alternative);

    // A spell with no modes, or one mode of a modal spell.
    internal static bool DoesNothing(GameContext ctx, Player self, ICard card, SpellDefinition? announced, bool free, int? freeX,
        TargetPools? pools, IAlternativeCost? alternative = null, IReadOnlyList<IAdditionalCost>? additional = null)
    {
        var forecast = CastManaDrawForecast.BeforePayment(announced, ctx, self, card, free, alternative, additional);
        // CR 704.5b — before anything that would make an empty cast worth it: a cast trigger does not.
        if (DrawRule.RefusesCast(ctx, self, card, free, freeX, forecast)) return true;
        // CR 704.5a — nor a cast that takes the bot's last life.
        if (LifeLossRule.RefusesCast(ctx, self, card, forecast, free, freeX: freeX, chooseX: ChooseX)) return true;
        if (announced is not { } definition) return false;
        if (!BorrowedCreaturePolicy.WorthCasting(ctx, card, definition)) return true;
        if (!AnnouncedTokenPolicy.WorthCasting(ctx, card, definition, alternative, additional,
                freeX ?? (free && alternative is null ? 0 : null))) return true;
        if (AttackerUntapPhasePairPolicy.HoldsSpell(ctx, definition)) return true;
        if (GroupRemovalPolicy.HoldsConditionalSpell(ctx, card, definition)) return true;
        if (Majik.Core.Players.Agents.BotPolicies.HoldUnmetGraveyardCast.GainsNothing(ctx, card, definition)) return true;
        if (Majik.Core.Players.Agents.BotPolicies.HoldEmptyOutsideTake.GainsNothing(definition, self)) return true;
        if (CastJudge.WaitsForAttackProtection(ctx, card, definition)) return true;
        if (GraveyardReturnPolicy.HoldsSpell(definition, card, ctx)) return true;
        if (CountedDamageWorth.HoldsSpell(ctx, card, definition)) return true;
        // A change that ends in cleanup waits for its moment, by the rule both bots share. A cast trigger may still pay for it,
        // unless what is judged below holds it.
        if (TurnChangePolicy.HoldsSpell(definition, card, self, ctx, out var emptyChange)
            && (emptyChange || !HasProwess(self) && !HasCastTrigger(self))) return true;
        // An Aura (CR 303.4a) on the wrong side, or a harm no effect data describes with only the bot's own to take: by the
        // rule both bots share. The rest is judged below, which knows what a pump on the other side's creature or a card
        // drawn beside it is for.
        if (definition.Effect is null && definition.TargetRequests.Count > 0
            && CastJudge.OnlyReachesTheWrongSide(definition, card, ctx,
                pools is null ? null : (spec, chooser) => pools.For(spec, ctx, chooser),
                harmOnly: !CurrentCharacteristics.HasSubtype(card, CardSubtype.Aura))) return true;
        // CR 608.2b, 608.2g — cast as something resolves, aimed at what will be gone.
        if (TargetPoolDefaults.AimsOnlyAtResolving(definition, ctx)) return true;
        // A group taken off the battlefield and sized by X is judged by what some X would take (XSweep), its own
        // permanents against it; a free cast has its X already.
        if (definition.HasVariableX && definition.Effect?.DescribeXGroup() is { } group)
        {
            // An X paid in something other than mana is announced for a free cast too (CR 118.9d, 601.2f).
            var x = definition.XInManaCost && (free || !XCastRule.HasX(card))
                ? freeX ?? 0 : XCastRule.ChooseX(ctx, self, card);
            return XSweep.Worth(ctx, self, group, x, paysLife: XCastRule.PaysXLife(definition)) is not > 0;
        }

        // A discard with a rider can gain something even when the target has an empty hand (CR 608.2c).
        if (DiscardWorth.JoinedSpellValue(definition, card, ctx) is { } joinedDiscard) return joinedDiscard <= 0;
        if (DiscardWorth.HoldsSpell(definition, card, ctx, alternative)) return true;
        if (definition.WouldChangeSomething is not null)
        {
            int? x = definition.HasVariableX
                ? (free || !XCastRule.HasX(card) ? freeX ?? 0 : XCastRule.ChooseX(ctx, self, card))
                : null;
            // Casting for the trigger is legitimate: prowess (CR 702.108a).
            if (definition.Effect is EffectDef.GrantGraveyardFlashback)
                return !CastJudge.OpensOwnManaFlashback(ctx, card, alternative, free && alternative is null);
            if (!definition.WouldChange(new SpellEmptinessProbe(ctx, self, x) { Spell = card as Card })) return !HasProwess(self);
        }

        if (definition is { Effect: EffectDef.PutIntoLibrary, TargetRequests: [_] })
            return CastJudge.OnlyReachesTheWrongSide(definition, card, ctx,
                pools is null ? null : (spec, chooser) => pools.For(spec, ctx, chooser));
        if (definition is { TargetRequests.Count: 0, Modes.Count: 0 }
            && InstructionWorth.HoldsJoinedSelfCost(definition.Effect, card, ctx)) return true;
        if (definition.Effect is { } whole && definition.Modes.Count == 0
            && new SpellImpact(ctx, self, card, definition, pools).Waits(whole, alone: true)) return true;
        // Several targets it must have (CR 601.2c): with too few of the others', the rest are the bot's own.
        if (!Majik.Core.Players.Agents.RequiredTargetsPolicy.WorthCasting(definition, card, self, ctx, atLeast: 2)) return true;

        // An announced X may size what another effect acts on. Damage has the same recipients for every X above 0.
        if (definition.Effect is not { } effect || definition.Modes.Count > 0
            || (definition.HasVariableX && effect is not EffectDef.DealDamage)
            || definition.AdditionalCostsOrEmpty.Count > 0) return false;
        var impact = new SpellImpact(ctx, self, card, definition, pools).Effect(effect);
        if ((impact & Impact.CouldHelp) != 0) return false;
        if ((impact & Impact.WrongSide) != 0) return true;
        return !HasIndependentCastTrigger(card) && !HasCastTrigger(self);
    }

    // Storm and demonstrate repeat the announced effect (CR 702.40a, 702.144a). An independent cast effect can
    // pay for an empty spell, such as a group pump with no creatures to affect.
    internal static bool HasIndependentCastTrigger(ICard card) => card.Abilities.Any(ability => OnACast(ability)
        && ability is not TriggeredAbility { KeywordName: StormHelper.Keyword or Demonstrate.Keyword });

    /// <summary>Whether exiling <paramref name="candidate"/> and returning it gains <paramref name="self"/> something:
    /// it is theirs and will be again, and it is under threat or has an ability for entering to use again (CR 400.7,
    /// 603.6a) with no +1/+1 counter to lose.</summary>
    internal static bool WorthExiling(GameContext ctx, Player self, object candidate, EffectDef.ExileThenReturn returns) =>
        IsOwnedOrControlledBy(candidate, self)
        && candidate is Permanent permanent && returns.ComesBackUnder(permanent, self)
        && (Threatened(ctx, self, candidate) || InCombat(ctx, candidate)
            || EntryReturnPolicy.HasEntryWorthRepeating(permanent, self, ctx.AllPlayers));

    private static bool IsOwnedOrControlledBy(object candidate, Player self) =>
        candidate is ICard theirs && ReferenceEquals(theirs.Controller ?? theirs.Owner, self);

    // An opposing ability, an opposing spell with no target (a sweeper), or one that targets it.
    private static bool Threatened(GameContext ctx, Player self, object candidate)
    {
        foreach (var waiting in ctx.Stack.GetAll())
        {
            if (ReferenceEquals(waiting.Controller, self)) continue;
            if (waiting is not Majik.Core.Spells.Spell spell || spell.ChosenTargets.Count == 0
                || spell.ChosenTargets.IndexOf(candidate) >= 0) return true;
        }
        return false;
    }

    // Blocking or blocked, before the damage: something may deal lethal damage to it.
    private static bool InCombat(GameContext ctx, object candidate)
    {
        if (candidate is not Creature creature
            || ctx.Combat is not { BlockersDeclared: true, CombatDamageDealt: false } combat) return false;
        foreach (var block in combat.Blocks)
            if (block.Blocker == creature.Ref || block.Attacker == creature.Ref) return true;
        return false;
    }

    private static bool HasProwess(Player self) =>
        self.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Any(p => CombatAbilities.HasKeyword(p, "Prowess"));

    /// <summary>Whether a spell cast by <paramref name="self"/> might trigger something of theirs.
    /// Which spells it wants can't be asked ahead of the cast, so any counts, unless its source already rules it out
    /// (CR 603.4).</summary>
    internal static bool HasCastTrigger(Player self) =>
        self.Zones.Battlefield.GetCards().OfType<Permanent>().Any(p => p.EffectiveAbilities.Any(CouldFireOnCast))
        || self.Emblems.Any(e => e.Abilities.Any(CouldFireOnCast));

    private static bool CouldFireOnCast(IAbility ability) =>
        OnACast(ability) && ability is not TriggeredAbility { SourceAlreadyFailsItsIf: true };

    // CR 601.2i, 707.10: a cast trigger, "cast or copy" among them.
    internal static bool OnACast(IAbility ability) =>
        ability is ITriggeredAbility { Condition.EventType: var type }
        && (type == typeof(SpellCastEvent) || type == typeof(SpellCastOrCopiedEvent));

    private readonly record struct SpellImpact(GameContext Ctx, Player Self, ICard Card,
        SpellDefinition Definition, TargetPools? Pools)
    {
        public Impact Effect(EffectDef effect)
        {
            if (effect is EffectDef.IfCastDuringOwnMain guarded)
                return Selected(guarded) is { } branch ? Effect(branch) : Impact.Empty;
            if (effect.DescribeBorrowedTarget() is { } borrowed)
                return Target(borrowed, TargetEffect.OfSlot(effect, borrowed)!.Value);
            if (effect is EffectDef.Instructions bound && Definition.TargetRequests is [var request]
                && InstructionWorth.JudgesBoundTarget(bound))
                return InstructionWorth.BoundTargetHasValue(bound, Ctx, Admitted(0), request.MinTargets == 0)
                    ? Impact.CouldHelp : request.MinTargets == 0 ? Impact.Empty : Impact.WrongSide;
            if (effect is EffectDef.Sequence sequence)
            {
                // A removal that could only take the bot's own is not paid for by the life, card or token beside it; nor,
                // in a spell of joined steps, is any step on a target that would help the other side or hurt the bot.
                foreach (var step in sequence.Steps)
                    if ((step is EffectDef.Destroy or EffectDef.Exile or EffectDef.DealDamage
                            || sequence is EffectDef.Instructions && ActsOnATarget(step)
                                && !TapsTheirsBesideDamage(sequence, step))
                        && Effect(step) == Impact.WrongSide)
                        return Impact.WrongSide;
                // Before any other target work: a card or a token is worth the cast on its own.
                if (sequence.Steps.Any(InstructionWorth.HasIndependentPayoff)) return Impact.CouldHelp;
                var impact = Impact.Empty;
                foreach (var step in sequence.Steps)
                {
                    impact |= Effect(step);
                    if ((impact & Impact.CouldHelp) != 0) break;
                }
                return impact;
            }
            if (effect is EffectDef.KeywordAction { Action: KeywordActionKind.Proliferate or KeywordActionKind.Populate })
                return effect.ActsOnNothing(Card, Ctx) ? Impact.Empty : Impact.CouldHelp;
            // A bounce that did not wait has an opposing permanent to take, or saves one of the bot's (CR 400.7, 608.2b).
            if (effect is EffectDef.ReturnToOwnersHand { Who: Affected.Target }) return Impact.CouldHelp;
            // Only the caster's own can come back (CR 608.2d): what is done beside it is what the spell is cast for.
            if (effect is EffectDef.ReturnChosenToOwnersHand { Who: Drawers.Each } returned)
                return ReturnPricePolicy.ChosenReturnWorth(returned, Ctx) switch
                {
                    > 0 => Impact.CouldHelp,
                    < 0 => Impact.WrongSide,
                    _ => Impact.Empty,
                };
            if (effect is EffectDef.ReturnChosenToOwnersHand) return Impact.Empty;
            // The shared required-target rule already priced removal and the batch together.
            if (effect is EffectDef.ThenForTargetController { ForCaster: true } batch && batch.TargetTokenCount() is not null)
                return Impact.CouldHelp;
            if (effect is EffectDef.TokensForExiledCreatures { ExileStep.Who: Affected.Target targetSlot })
                return Target(targetSlot.Slot, TargetEffect.OfSlot(effect, targetSlot.Slot)!.Value);
            // Two amounts of one sentence are aimed by the target they name first: with only the bot itself to name, no cast.
            if (effect is EffectDef.DealDamageTogether && effect.DamageSentenceSlot is { } aimed
                && TargetEffect.OfSlot(effect, aimed) is { } harm) return Target(aimed, harm);
            return effect.DescribeRecipientChange() switch
            {
                { Who: Affected.Target { JoinedSource: null } target } change =>
                    Target(target.Slot, TargetEffect.Of(change)),
                { Who: Affected.Each each } change => Group(TargetEffect.Of(change), each),
                { Who: Affected.TargetGroup group } change => RequiredOf(group, TargetEffect.Of(change)),
                _ => Impact.CouldHelp,
            };
        }

        // CR 601.2c: an optional slot can stay empty, so only the targets the spell must have can force the bot's own.
        private Impact RequiredOf(Affected.TargetGroup group, TargetEffect effect)
        {
            var impact = Impact.Empty;
            foreach (var slot in group.Slots)
            {
                if (slot >= Definition.TargetRequests.Count) return Impact.CouldHelp;
                if (Definition.TargetRequests[slot].MinTargets > 0) impact |= Target(slot, effect);
            }
            return impact;
        }

        private EffectDef? Selected(EffectDef.IfCastDuringOwnMain effect) =>
            Ctx.IsOwnMainPhase(Self) ? effect.DuringMain : effect.Otherwise;

        /// <summary>Whether the spell is for a moment that has not come: casting it now would only hurt its caster or
        /// waste the card, whatever else it does (a card drawn beside a bounce does not pay for one's own creature).
        /// Tapping and preventing damage are judged only when they are the whole spell.</summary>
        public bool Waits(EffectDef effect, bool alone)
        {
            if (effect is EffectDef.IfCastDuringOwnMain guarded)
                return Selected(guarded) is { } branch && Waits(branch, alone);
            if (effect is EffectDef.Sequence sequence)
            {
                foreach (var step in sequence.Steps)
                    // Ending a turn or combat phase is what its spell is for, whatever comes before it.
                    if (Waits(step, alone: step is EffectDef.EndThePeriod)) return true;
                return false;
            }
            if (effect.DescribeCastMoment() is not { } moment) return false;
            var slot = moment.Who is Affected.Target target ? target.Slot : (int?)null;
            switch (moment.Need)
            {
                // Only the bot's own to act on: worth it when one of them is under threat.
                case EffectDef.CastNeed.OpposingOrThreatened when slot is { } asked:
                {
                    var mine = false;
                    foreach (var candidate in Admitted(asked))
                    {
                        if (!IsMine(candidate) || Threatened(Ctx, Self, candidate)) return false;
                        mine = true;
                    }
                    return mine;
                }
                case EffectDef.CastNeed.ThreatenedOwn when slot is { } asked:
                {
                    var any = false;
                    foreach (var candidate in Admitted(asked))
                    {
                        any = true;
                        if (IsMine(candidate) && (Threatened(Ctx, Self, candidate) || InCombat(Ctx, candidate))) return false;
                    }
                    return any;
                }
                case EffectDef.CastNeed.ThreatenedOwn:
                    foreach (var mine in Self.Zones.Battlefield.GetCards())
                        if (mine is Creature && (Threatened(Ctx, Self, mine) || InCombat(Ctx, mine))) return false;
                    return true;
                // Exiled and returned: worth it to save one, or to use its entry again. A card drawn beside it is
                // worth the cast on its own.
                case EffectDef.CastNeed.ThreatenedOwnOrEnters when slot is { } asked && effect is EffectDef.ExileThenReturn returns:
                {
                    if (!alone) return false;
                    var any = false;
                    foreach (var candidate in Admitted(asked))
                    {
                        any = true;
                        if (WorthExiling(Ctx, Self, candidate, returns)) return false;
                    }
                    return any;
                }
                // An attack on another player is not one to spend the card on (CR 802.1).
                case EffectDef.CastNeed.OpposingAttack:
                    return alone && (Ctx.Combat is not { CombatDamageDealt: false } combat
                        || combat.AttackingCreatures(Self).Count == 0 || AnswerWaits());
                case EffectDef.CastNeed.OpposingUntapped when slot is { } asked:
                    if (!alone) return false;
                    foreach (var candidate in Admitted(asked))
                        if (!IsMine(candidate) && candidate is Permanent { IsTapped: false }) return false;
                    return true;
                default:
                    return false;
            }
        }

        private List<object> Admitted(int slot)
        {
            if (slot >= Definition.TargetRequests.Count) return [];
            var spec = Definition.TargetRequests[slot].Spec;
            var chooser = new TargetChooser(Self, Card, SourceIsSpell: true);
            var pool = Pools?.For(spec, Ctx, chooser) ?? TargetEvaluator.Pool(spec, Ctx, chooser);
            var admitted = new List<object>();
            foreach (var candidate in pool)
                if (TargetEvaluator.Admits(spec, candidate, chooser)) admitted.Add(candidate);
            return admitted;
        }

        // A spell of the bot's own on the stack stops the attack already: a second one would be exiled or do nothing.
        private bool AnswerWaits()
        {
            foreach (var waiting in Ctx.Stack.GetAll())
                if (waiting is Majik.Core.Spells.Spell spell && ReferenceEquals(spell.Controller, Self)
                    && Ctx.SpellDefinitions?.Invoke(spell.Card, Self)?.Effect is { } effect && StopsAnAttack(effect)) return true;
            return false;
        }

        private static bool StopsAnAttack(EffectDef effect) => effect is EffectDef.Sequence sequence
            ? sequence.Steps.Any(static step => step is EffectDef.EndThePeriod)
            : effect.DescribeCastMoment() is { Need: EffectDef.CastNeed.OpposingAttack };

        private bool IsMine(object candidate) => IsOwnedOrControlledBy(candidate, Self);

        // A bounce is not here: it also saves one of the bot's (below).
        private static bool ActsOnATarget(EffectDef step) => step is EffectDef.Sequence sequence
            ? sequence.Steps.Any(ActsOnATarget)
            : step is not EffectDef.ReturnToOwnersHand && step.DescribeRecipientChange() is { Who: Affected.Target };

        // Only tapped ones to name: the damage beside the tap is still worth the cast.
        private bool TapsTheirsBesideDamage(EffectDef whole, EffectDef step)
        {
            if (step.DescribeRecipientChange() is not { Who: Affected.Target aimed }
                || !Majik.Core.Players.Agents.RequiredTargetsPolicy.IsTapBesideDividedDamage(whole, aimed.Slot)) return false;
            foreach (var candidate in Admitted(aimed.Slot))
                if (!IsMine(candidate)) return true;
            return false;
        }

        private Impact Group(TargetEffect effect, Affected.Each each)
        {
            var impact = Impact.Empty;
            foreach (var player in Ctx.AllPlayers)
            {
                foreach (var card in player.Zones.Battlefield.GetCards())
                {
                    if (card is not Permanent permanent || !each.Includes(permanent, Self)) continue;
                    // A shield counter is no gain for a sweep that costs the bot its own (CR 122.1c).
                    if (TargetPolicy.ScoreForEffect(permanent, Self, effect) > 0
                        && !(effect.Destroys && ShieldCounterValue.HasShield(permanent))) return Impact.CouldHelp;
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
