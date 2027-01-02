using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Layers;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>
/// When a bot activates an ability, or casts a spell, whose whole effect is a power, toughness or keyword change until
/// end of turn (<see cref="TurnChangeRows"/>), shared by every bot.
/// <list type="bullet">
///   <item>A change that shrinks is used to kill: the creatures of opponents it kills must be worth more than
///   what the costs give up and the bot's own creatures it kills.</item>
///   <item>A change that only takes power ("-2/-0") is used once blocks are declared, on a creature that would deal
///   its combat damage to the bot or its creatures.</item>
///   <item>Any other change is gone at cleanup, so no permanent, card or life is paid for it.</item>
///   <item>One that costs only mana or a tap waits until it matters in combat: evasion and flanking for a creature that
///   attacks, haste for one that arrived this turn, everything else once blocks are declared (CR 509.1h).</item>
/// </list>
/// A cost that taps other permanents is judged by <see cref="TapCostPolicy"/>, and one that sacrifices a chosen
/// permanent by <see cref="CreatureSacrificeActivationPolicy"/>: that one does pay for a change that wins, or with
/// what is leaving anyway.
/// A spell is judged by the same rules (<see cref="HoldsSpell"/>). One that gives hexproof, shroud or
/// indestructible is also cast in answer to an opponent's spell or ability that would hurt the permanents it covers, or to save
/// a creature in combat, and held otherwise. A kicker that buys such a change as the permanent enters is judged the same way
/// (<see cref="HelpsOnEntry"/>).
/// Protection from a quality of the bot's choice answers one spell, ability or fight, once
/// (<see cref="ProtectionChoicePolicy.Helps"/>), and a land is animated for a turn only to attack.
/// </summary>
public static class TurnChangePolicy
{
    internal static bool HasCombatActivation(Player player)
    {
        var board = player.Zones.Battlefield.CardsView;
        for (var i = 0; i < board.Count; i++)
        {
            var abilities = board[i].Abilities;
            for (var j = 0; j < abilities.Count; j++)
                if (abilities[j] is IActivatedAbility ability && IsCombatActivation(ability)) return true;
        }
        return false;
    }

    // CR 509.1h: an attacking creature can use its size change after blockers are known.
    internal static bool IsCombatActivation(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.BecomeForm { SaysBaseSize: true, EndsThisTurn: true } } }
        || EndStepActivationWorth.IsCombatActivation(ability);

    /// <summary>Whether this policy judges <paramref name="ability"/>.</summary>
    public static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: Permanent }
        && !TapCostPolicy.HasCountedTap(ability) && !ability.Costs.OfType<ISacrificeChoiceCost>().Any()
        && (ChangesTheTurn(frame.Effect) && !SourceActionActivation.JudgesChange(frame.Effect)
            || IsBriefForGroups(frame.Effect) || PumpsForX(frame)
            || BriefTokenPolicy.Judges(frame.Effect) || GroupTapPolicy.IsGroup(frame.Effect)
            || frame.Effect is EffectDef.GainChosenProtection);

    // A pump or grant alone, or bound to a tap or an untap of the same permanent.
    private static bool ChangesTheTurn(EffectDef effect) =>
        TurnChangeRows.Of(effect) is not null || OrderedSteps.TurnChangeOf(effect) is not null
        || ColorChangeWorth.BesideColor(effect) is not null
        || InstructionWorth.SizeSetBy(effect) is { EndsThisTurn: true };

    // CR 514.2, 608.2c: several instructions about groups, of which each is a change of the turn or an untap.
    private static bool IsBriefForGroups(EffectDef effect) => IsBrief(effect, aimed: false);

    private static bool IsBrief(EffectDef effect, bool aimed)
    {
        if (effect is not EffectDef.Instructions joined || OrderedSteps.HasPermanentRider(joined)) return false;
        var changes = false;
        foreach (var step in joined.Steps)
        {
            if (step is EffectDef.Untap { Who: Affected.Each }) continue;
            if (TurnChangeRows.Of(step, anySlot: aimed) is not { Amount: null, Who: Affected.Each or Affected.Target } change
                || !aimed && change.Who is Affected.Target) return false;
            changes = true;
        }
        return changes;
    }

    // An untap is for a creature that then can block an attacker (CR 509.1a), or stops being tapped after the bot's combat.
    private static bool UntapServesNow(EffectDef.Untap untap, GameContext game, Permanent? source = null)
    {
        if (untap.Who is not Affected.Each group) return false;
        foreach (var card in game.Self.Zones.Battlefield.CardsView)
            if (card is Permanent { IsTapped: true } permanent && permanent.IsEffectivelyCreature()
                && permanent.Counters.Count(Counters.CounterType.Stun) == 0 && group.Includes(permanent, game.Self, source)
                && (game.Self == game.ActivePlayer ? game.CurrentPhase == StepStateType.PostCombatMain
                    : UntapWorth.AttackersItCouldBlock(game, permanent).Any())) return true;
        return false;
    }

    /// <summary>Whether a change until end of turn that is good for the bot on <paramref name="permanent"/> does something
    /// before it ends (CR 514.2): it helps one of the bot's own now, kills another player's, or takes power from one that
    /// fights the bot.</summary>
    internal static bool MattersNow(TurnChange change, Permanent permanent, GameContext game, bool sorcery) =>
        permanent.Controller == game.Self ? Serves(permanent, change, sorcery, game.Self, game)
            : Dies(permanent, change.Toughness)
                || game.CurrentPhase == StepStateType.DeclareBlockers && change.Power < 0 && FightsYou(permanent, game.Self);

    // CR 107.3, 514.2. Here X is chosen and paid, not a quantity counted from the board.
    private static bool PumpsForX(ActivatedAbilityDef frame) =>
        frame is { Costs: [CostDef.Mana { Cost: "{X}" }], Targets.Count: 0,
            Effect: EffectDef.ModifyPt { Who: Affected.ThisObject, Toughness: QuantityDef.Fixed { Value: 0 } } pump }
        && pump.Power == QuantityDef.AnnouncedX && pump.Duration == DurationDef.UntilEndOfTurn;

    /// <summary>False when <paramref name="ability"/> is judged here and is not worth activating now.</summary>
    public static bool WorthActivating(IActivatedAbility ability, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.AnimatePermanent animation } } animator)
            return AnimatesAnAttacker(animation, animation.Who.Foreseen(animator, game), game);
        // The target supplies a value, not the creature to change (CR 608.2h, 613.4b).
        if (ability is ActivatedAbility { Definition: ActivatedAbilityDef
            { Effect: EffectDef.BecomeForm { SizeTargetSlot: 0, Subject: null } }, Source: Permanent reader } copying
            && game.Self.Game is { } current)
        {
            var basis = InstructionWorth.SizeBasis(current)[reader.Ref];
            return ActivationTargetPreview.Single(copying, game, current.Services.Effects) is { } aim
                && aim.LegalCandidates.OfType<Permanent>().Any(p => p.GetEffectivePower() > (basis.Power ?? 0));
        }
        if (!Judges(ability)) return true;
        var activation = (ActivatedAbility)ability;
        var frame = (ActivatedAbilityDef)activation.Definition!;
        // CR 608.2c: what is printed beside a color is judged as if it stood alone, and the color by what it decides now.
        if (ColorChangeWorth.BesideColor(frame.Effect) is { } beside)
            return WorthActivating(activation, frame with { Effect = beside }, game)
                || ColorChangeWorth.BesideItsChange(frame.Effect, ColorChangeWorth.ColorOf(frame.Effect)!.Who.Foreseen(activation, game), game)
                    > frame.Costs.Sum(cost => cost.PointsGivenUp((Permanent)activation.Source));
        return WorthActivating(activation, frame, game);
    }

    private static bool WorthActivating(ActivatedAbility activation, ActivatedAbilityDef frame, GameContext game)
    {
        if (BriefTokenPolicy.Judges(frame.Effect)) return BriefTokenPolicy.ServesNow(game, frame.Effect);
        if (frame.Effect is EffectDef.Tap tap && GroupTapPolicy.IsGroup(tap))
            return GroupTapPolicy.WorthActivating(game, activation, frame, tap);
        var source = (Permanent)activation.Source;
        if (InstructionWorth.SizeSetBy(frame.Effect) is { } size && game.Self.Game is { } realGame)
        {
            var x = size.ReadsAnnouncedX ? ActivationTargetPreview.LargestX(activation, game, realGame.Services.Effects) : null;
            return (!size.ReadsAnnouncedX || x > 0) && SizeServes(size, size.Who.Foreseen(activation, game), game,
                frame.Timing.SorcerySpeed, InstructionWorth.SizeBasis(realGame), x, activation: true);
        }
        if (IsBriefForGroups(frame.Effect))
            return ((EffectDef.Instructions)frame.Effect).Steps.Any(step => step is EffectDef.Untap untap
                ? UntapServesNow(untap, game, source)
                : TurnChangeRows.Of(step) is { } part && part.Who.Foreseen(activation, game)
                    .Any(permanent => Serves(permanent, part, frame.Timing.SorcerySpeed, game.Self, game)));
        if (frame.Effect is EffectDef.GainChosenProtection protection)
            return AnswersWithProtection(protection, activation, frame.Costs.Any(cost => cost is CostDef.SacrificeSelf), game);
        // Wait for blocks and spend only a positive X while the source can still deal combat damage (CR 509.1h).
        if (PumpsForX(frame))
            return game.CurrentPhase == StepStateType.DeclareBlockers
                && CombatStatus.Of(game.Self) is { CombatDamageDealt: false } combat && combat.IsAttackingOrBlocking(source)
                && ActivationTargetPreview.LargestX(activation, game, game.Self.Game?.Services.Effects) is > 0;
        if (frame.Effect is EffectDef.WhereX { Amount: QuantityDef.TargetPower or QuantityDef.TargetPermanentManaValue }
            && TurnChangeRows.Of(frame.Effect) is { } byTarget)
            return byTarget.Who.Foreseen(activation, game).Any(permanent =>
                InstructionWorth.ObservedTurnChange(frame.Effect, game.Self, target: permanent) is { } bonus
                && !Empty(bonus) && Serves(permanent, bonus, frame.Timing.SorcerySpeed, game.Self, game));
        var sacrificesSource = frame.Effect is EffectDef.WhereX && frame.Costs.Any(cost => cost is CostDef.SacrificeSelf);
        if (InstructionWorth.ObservedTurnChange(frame.Effect, game.Self, source: source, sacrificesSource: sacrificesSource)
            is not { } change || Empty(change)) return false;
        var shrinks = Shrinks(change);
        var givenUp = frame.Costs.Sum(cost => cost.PointsGivenUp(source));
        var effects = game.Self.Game?.Services.Effects;
        if (!shrinks && givenUp > 0)
            return frame is { Effect: EffectDef.GrantKeywords, Costs: [CostDef.SacrificeSelf] }
                && change.Keywords is ["Haste"] && game.ActivePlayer == game.Self && game.CanPrepareForCombat
                && change.Who.Foreseen(activation, game).Any(creature => creature != source && creature.Controller == game.Self
                    && creature.IsEffectivelyCreature() && creature.HasSummoningSickness && !creature.IsTapped
                    && !CombatAbilities.HasKeyword(creature, "Haste")
                    && SacrificeGain.OpenAttack(creature, game) > givenUp);

        var affected = change.Who.Foreseen(activation, game);

        if (Weakens(change))
            return game.CurrentPhase == StepStateType.DeclareBlockers && affected.Any(p => FightsYou(p, game.Self));

        if (shrinks) return KillGain(change, affected, game.Self) > givenUp;

        var tapsSource = change.LeavesTapped == true
            || activation.Costs.Any(cost => cost is AdditionalCost { CostType: AdditionalCostType.Tap });
        if (change.Quoted is { } given && QuotedGrantWorth.OtherSideGainsMore(change.Who, given, affected, game.Self)) return false;
        return affected.Any(p => p.Controller == game.Self && p.IsEffectivelyCreature()
            && !Dies(p, change.Toughness)
            && (Helps(p, change, frame.Timing.SorcerySpeed, game, effects, tapped: tapsSource && p == source)
                || change.Quoted is { } quoted && !(tapsSource && p == source) && QuotedGrantWorth.Serves(p, quoted, game)));
    }

    // CR 702.16b, 608.2b: kept for an opposing spell or ability, or a lost fight, that a quality the bot may choose answers.
    private static bool AnswersWithProtection(EffectDef.GainChosenProtection protection, ActivatedAbility activation,
        bool sacrificesSource, GameContext game) =>
        // The bot's own spell or ability on top may be the answer already.
        !ReferenceEquals(game.Stack.Top?.Controller, game.Self)
        && protection.Who.Foreseen(activation, game).Any(permanent => ProtectionChoicePolicy.Helps(protection.Options, permanent, game)
            && !(sacrificesSource && permanent == activation.Source));

    // The protection of the player's choice a spell gives first, with or without a card drawn or a scry after it.
    private static EffectDef.GainChosenProtection? ChosenProtectionIn(EffectDef? effect) =>
        effect as EffectDef.GainChosenProtection ?? (effect is EffectDef.Sequence { Steps: [EffectDef.GainChosenProtection first, ..] } ? first : null);

    // CR 302.6, 508.1a: a land that becomes a creature for a turn is for an attack no creature waiting for it would survive to stop.
    private static bool AnimatesAnAttacker(EffectDef.AnimatePermanent animation, IEnumerable<Permanent> reached, GameContext game) =>
        game.Self == game.ActivePlayer && game.CanPrepareForCombat
        && reached.Any(land => AttacksOnceAnimated(animation, land, game));

    private static bool AttacksOnceAnimated(EffectDef.AnimatePermanent animation, Permanent land, GameContext game) =>
        land.Controller == game.Self && !land.IsTapped && !land.IsEffectivelyCreature()
        && (!land.HasSummoningSickness || animation.Keywords.Contains("Haste"))
        && game.AllPlayers.Any(player => player != game.Self && !player.HasLost
            && !player.Zones.Battlefield.CardsView.OfType<Permanent>().Any(blocker => blocker.IsEffectivelyCreature() && !blocker.IsTapped
                && (blocker.GetEffectivePower() >= animation.Toughness || CombatAbilities.HasKeyword(blocker, "Deathtouch"))));

    /// <summary>Whether <paramref name="self"/> holds the spell of <paramref name="definition"/>, whose whole effect is a
    /// change until end of turn, or tokens for one turn (<see cref="BriefTokenPolicy"/>): it lacks a target it must have,
    /// kills nothing worth it, or its moment has not come. False for any other spell.</summary>
    public static bool HoldsSpell(SpellDefinition? definition, ICard card, Player self, GameContext game) =>
        HoldsSpell(definition, card, self, game, out _);

    /// <summary>Also reports a counted spell with zero bonus and no other instruction.</summary>
    public static bool HoldsSpell(SpellDefinition? definition, ICard card, Player self, GameContext game, out bool empty)
    {
        empty = false;
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(game);
        if (definition is not { Effect: { } effect } || definition.Modes.Count > 0) return false;
        if (ColorChangeWorth.BesideColor(effect) is { } beside)
            return HoldsSpell(definition with { Effect = beside }, card, self, game, out empty)
                && ColorChangeWorth.BesideItsChange(effect,
                    Reached(ColorChangeWorth.ColorOf(effect)!.Who, definition, card, self, game), game) <= 0;
        if (QuotedGrantWorth.Lending(effect) is { } lent) return HoldsSpell(definition with { Effect = lent }, card, self, game, out _);
        // A card cast from exile may not be there later.
        if (BriefTokenPolicy.Judges(effect)) return card.Zone != Zones.ZoneType.Exile && !BriefTokenPolicy.ServesNow(game, effect);
        if (NamedGroup(effect) is { } named && named.Slot < definition.TargetRequests.Count)
            return !TargetEvaluator.Candidates(definition.TargetRequests[named.Slot].Spec, game,
                new TargetChooser(self, card, SourceIsSpell: true)).Any(player => NamedGroupWorth(effect, player, game) > 0);
        if (PhaseOutPolicy.Aims(effect) is { } phasing) return PhaseOutPolicy.HoldsSpell(definition, phasing, card, game);
        if (ChosenProtectionIn(effect) is { } protection)
        {
            var own = Reached(protection.Who, definition, card, self, game);
            // A card cast from exile may not be there later: it needs only someone to help.
            return card.Zone == Zones.ZoneType.Exile ? !own.Any(permanent => permanent.Controller == self)
                : ReferenceEquals(game.Stack.Top?.Controller, self)
                    || !own.Any(permanent => ProtectionChoicePolicy.Helps(protection.Options, permanent, game));
        }
        if (effect is EffectDef.AnimatePermanent animation)
            return !AnimatesAnAttacker(animation, Reached(animation.Who, definition, card, self, game), game);
        if (InstructionWorth.SizeSetBy(effect) is { } size && self.Game is { } realGame)
            return !SizeSpellServes(size, definition, card, self, game, realGame);
        if (SizedByItsTarget(effect) is { } sized)
            return !Reached(sized, definition, card, self, game).Any(permanent =>
                InstructionWorth.ObservedTurnChange(effect, self, spell: card, target: permanent) is { } bonus
                && !Empty(bonus) && Serves(permanent, bonus, CurrentCharacteristics.HasType(card, CardType.Sorcery), self, game));
        if (IsBriefForGroups(effect))
            return ((EffectDef.Instructions)effect).Steps.All(step => step is EffectDef.Untap untap ? !UntapServesNow(untap, game)
                : HoldsSpell(definition with { Effect = step }, card, self, game));
        if (InstructionWorth.ObservedTurnChange(effect, self, spell: card) is not { } change) return false;
        if (Empty(change)) return empty = true;
        // CR 702.40a, 702.85a: storm and cascade have an effect of their own.
        if (card.Abilities.Any(ability => ability is ITriggeredAbility { Condition.EventType: var type }
            && (type == typeof(SpellCastEvent) || type == typeof(SpellCastOrCopiedEvent)))) return false;
        var reached = Reached(change.Who, definition, card, self, game).ToList();
        var needed = change.Who is Affected.Target aimed && aimed.Slot < definition.TargetRequests.Count
            ? definition.TargetRequests[aimed.Slot].MinTargets : 0;
        // CR 601.2c: without the targets it must have it can't be cast.
        if (reached.Count < needed) return true;
        if (game.CurrentPhase == StepStateType.DeclareAttackers && change is { Power: > 0, Toughness: >= 0 }
            && reached.Any(p => p.Controller == self && game.Combat?.IsAttacking(p) == true
                && GainsEvasionOnCast(p, card))) return false;
        if (reached.Any(permanent => EntrantGrowthResponsePolicy.StopsOpposingGrowth(game, permanent, change))) return false;
        // Several targets it must have are weighed together by RequiredTargetsPolicy.
        if (Shrinks(change)) return needed <= 1 && KillGain(change, reached, self) <= 0;
        // A group that trades toughness for power is for the deaths too.
        if (change is { Toughness: < 0, Who: Affected.Each }) return KillGain(change, reached, self) <= 0;
        if (Weakens(change))
            return game.CurrentPhase != StepStateType.DeclareBlockers
                || reached.Count(p => FightsYou(p, self)) <= (change.Who is Affected.Each
                    ? reached.Count(p => p.Controller == self && game.Combat?.IsAttackingOrBlocking(p) == true) : 0);
        // A card cast from exile may not be there later: it needs only someone to help.
        if (card.Zone == Zones.ZoneType.Exile) return !reached.Any(p => p.Controller == self);
        // CR 113.8: each player who controls one of them uses the ability, so a group that helps the other side more is held.
        if (change.Quoted is { } given && QuotedGrantWorth.OtherSideGainsMore(change.Who, given, reached, self)) return true;
        return !reached.Any(p => Serves(p, change, CurrentCharacteristics.HasType(card, CardType.Sorcery), self, game))
            && !(change is { Toughness: < 0 } && KillGain(change, reached, self) > 0);
    }

    // CR 508.2, 509.1b: a spell can grant evasion through an attacker's cast trigger.
    private static bool GainsEvasionOnCast(Permanent attacker, ICard spell)
    {
        foreach (var ability in attacker.Abilities)
            if (ability is TriggeredAbility { Definition:
                {
                    When: TriggerDef.SpellCast { Who: TriggerPlayer.You, Spell: { } filter, SaysBothColors: true },
                    Effect: EffectDef.BecomeForm { Who: Affected.ThisObject } form,
                } } trigger && trigger.IsActiveFace() && !trigger.SourceAlreadyFailsItsIf
                && (form.CannotBeBlocked || form.Keywords.Any(k => ActsBeforeBlocks(k) && !CombatAbilities.HasKeyword(attacker, k)))
                && Triggers.CastMatches(spell, filter)) return true;
        return false;
    }

    private static bool SizeSpellServes(EffectDef.BecomeForm size, SpellDefinition definition, ICard card, Player self,
        GameContext game, Game.Game realGame)
    {
        var x = size.ReadsAnnouncedX ? EngineXChoice.LargestX(game, card, null, upTo: 10) : (int?)null;
        var sorcery = CurrentCharacteristics.HasType(card, CardType.Sorcery);
        var basis = InstructionWorth.SizeBasis(realGame);
        if (size.Who is not Affected.ControlledByTarget group || group.Slot >= definition.TargetRequests.Count)
            return SizeServes(size, Reached(size.Who, definition, card, self, game), game, sorcery, basis, x);
        var candidates = TargetEvaluator.Candidates(definition.TargetRequests[group.Slot].Spec, game,
            new TargetChooser(self, card, SourceIsSpell: true));
        foreach (var candidate in candidates)
            if (candidate is Player player && SizeGroupServes(size, group, player, game, sorcery, basis, x)) return true;
        return false;
    }

    private static bool SizeGroupServes(EffectDef.BecomeForm form, Affected.ControlledByTarget group, Player player,
        GameContext game, bool sorcery, CharacteristicsView basis, int? x)
    {
        var reached = ControlledGroup(group, player, game);
        if (SizeServes(form, reached, game, sorcery, basis, x)) return true;
        // CR 611.2a: a change lasting to our next turn also matters on the opponent's intervening attack.
        if (form.Duration != DurationDef.UntilYourNextTurn || player == game.Self || game.Self != game.ActivePlayer
            || !OpponentThreat.CanWinSoon(game.Self, player)) return false;
        return reached.Any(creature => OpponentThreat.CanAttackSeat(creature, game.Self)
            && InstructionWorth.Resized(form, creature, basis, x, game.Self) is { Power: < 0 });
    }

    private static bool SizeServes(EffectDef.BecomeForm form, IEnumerable<Permanent> reached, GameContext game,
        bool sorcery, CharacteristicsView basis, int? x, bool activation = false)
    {
        var total = 0;
        foreach (var permanent in reached)
        {
            if (InstructionWorth.Resized(form, permanent, basis, x, game.Self) is not { } change || Empty(change)) continue;
            if (activation && x is not null && permanent.Controller == game.Self && (change.Power < 0 || change.Toughness < 0))
                return false;
            var use = !GivesUpItsFight(form, change, permanent, game.Self) && MattersNow(change, permanent, game, sorcery);
            if (form.Who is Affected.Target)
            {
                if (use) return true;
                continue;
            }
            if (permanent.Controller == game.Self)
            {
                if (Dies(permanent, change.Toughness)) total -= 3;
                else if (use) total++;
                else if ((change.Power < 0 || change.Toughness < 0) && Fights(permanent, game.Self)) total--;
            }
            else if (use) total += Dies(permanent, change.Toughness) ? 3 : 1;
            else if ((change.Power > 0 || change.Toughness > 0) && FightsYou(permanent, game.Self)) total--;
        }
        return total > 0;
    }

    // CR 613.1f, 702.2b, 702.12b: a bigger creature of the bot's own that loses one of these may lose the fight it would win.
    private static bool GivesUpItsFight(EffectDef.BecomeForm form, TurnChange change, Permanent permanent, Player self) =>
        permanent.Controller == self && (change.Toughness < 0 && LosesCombatAfterShrink(permanent, self, change.Toughness)
            || form.LosesAbilities && (CombatAbilities.HasIndestructible(permanent) || LostInAFight.Any(keyword =>
                !form.Keywords.Contains(keyword) && CombatAbilities.HasKeyword(permanent, keyword))));

    private static readonly string[] LostInAFight = ["Deathtouch", "Double strike", "First strike", "Lifelink"];

    private static IEnumerable<Permanent> ControlledGroup(Affected.ControlledByTarget group, object candidate, GameContext game)
    {
        var controller = candidate as Player ?? (candidate as Permanent)?.Controller;
        return controller is { IsInGame: true }
            ? game.AllPlayers.SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>())
                .Where(permanent => group.Group.Includes(permanent, controller))
            : [];
    }

    // Who gets a change whose size is known only once the creature is: counted from it, or a base that is set on it.
    private static Affected? SizedByItsTarget(EffectDef effect) =>
        effect is EffectDef.WhereX { Amount: QuantityDef.TargetPower or QuantityDef.TargetPermanentManaValue }
                ? TurnChangeRows.Of(effect)?.Who : null;

    /// <summary>Whether the enters ability <paramref name="frame"/> of <paramref name="entrant"/>, a card not cast yet, helps
    /// a creature of the bot this turn. The entrant counts only if it will have haste (CR 302.6). Null when the ability is no
    /// such bonus: the caller judges it.</summary>
    internal static bool? HelpsOnEntry(TriggeredAbilityDef frame, Permanent entrant, GameContext game)
    {
        if (InstructionWorth.ObservedTurnChange(frame.Effect, game.Self, source: entrant) is not { } change
            || Empty(change) || Shrinks(change) || Weakens(change) || change.Quoted is not null) return null;
        var spec = change.Who is Affected.Target target && target.Slot < frame.Targets.Count ? frame.Targets[target.Slot] : null;
        var filter = (change.Who is Affected.Each group ? group.Filter : spec?.Filter) as ZoneSelector;
        if (filter is null && change.Who is not Affected.ThisObject) return null;

        var effects = game.Self.Game?.Services.Effects;
        // The entrant will be on the battlefield when the group or target is picked (CR 603.3d, 608.2c).
        var scope = new LiveScope(entrant, game.Self, effects);
        if (filter is not null && game.Self.Zones.Battlefield.CardsView.OfType<Permanent>().Any(permanent =>
                LiveDefinition.Matches(filter.Filter, scope, permanent) && permanent.IsEffectivelyCreature()
                && !Dies(permanent, change.Toughness)
                && Helps(permanent, change, sorcerySpeed: true, game, effects, tapped: false))) return true;

        return game.Self == game.ActivePlayer
            && game.CanPrepareForCombat
            && (change.Keywords.Contains("Haste") || CombatAbilities.HasKeyword(entrant, "Haste"))
            && spec?.Rules.NotItsSource != true
            && (filter is null || LiveDefinition.Matches(filter.Filter, scope, entrant));
    }

    /// <summary>Whether the whole effect of the spell <paramref name="card"/>, or of a mode of it, is a change until end of
    /// turn: what a bot may cast in its own combat.</summary>
    public static bool IsForCombat(ICard card, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.SpellDefinitions?.Invoke(card, game.Self) is not { Effect: { } effect } definition) return false;
        return GroupTapPolicy.HasWorthwhileMode(game, card, definition) || (effect is EffectDef.Modal modal
            ? modal.Modes.Any(mode => ChangesCombat(mode.Effect))
            : ChangesCombat(effect));

        static bool ChangesCombat(EffectDef instruction) =>
            ChangesTheTurn(instruction) || IsBrief(instruction, aimed: true)
            || QuotedGrantWorth.Lending(instruction) is not null || AnnouncedTokenPolicy.Protection(instruction) is not null
            || InstructionWorth.SizeSetBy(instruction) is not null;
    }

    /// <summary>Whether the change in <paramref name="request"/> is useful now on <paramref name="candidate"/>,
    /// for a creature the bot wants to help or an entrant whose growth it can stop.</summary>
    public static bool ServesNow(TargetRequest request, object candidate, GameContext game) =>
        ServesNow(request, candidate, game, ObserveTarget(request, game)?.ForCandidate(candidate));

    /// <summary>Whether a bound instruction that ends at cleanup helps an ally or kills an opponent's creature.
    /// A trigger has no later moment, like a sorcery.</summary>
    internal static bool ServesNow(TurnChange change, Permanent permanent, GameContext game)
    {
        // CR 704.5f–g: when the shrink makes the spell worth casting, prefer a creature it kills over a mere tap.
        if (change.LeavesTapped == true && Shrinks(change))
            return ContextOpponents.AreOpposed(game.Self, permanent.Controller) && permanent.IsEffectivelyCreature()
                && Dies(permanent, change.Toughness);
        var cast = game.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Caster, game.Self));
        return ServesNow(change, permanent, game, sorcery: cast is null || IsSorcery(cast));
    }

    internal static bool ServesNow(TurnChange change, Permanent permanent, GameContext game, bool sorcery) =>
        Serves(permanent, change, sorcery, game.Self, game);

    internal readonly record struct TargetObservation(TurnChange? Change, bool Sorcery)
    {
        internal EffectDef.BecomeForm? Form { get; init; }
        internal CharacteristicsView? Basis { get; init; }
        internal int? X { get; init; }
        internal Player? Chooser { get; init; }

        internal TargetObservation ForCandidate(object candidate) =>
            Form is { Who: Affected.Target } form && candidate is Permanent permanent
                ? this with { Change = InstructionWorth.Resized(form, permanent, Basis, X, Chooser) }
                : this;
    }

    internal static TargetObservation? ObserveTarget(TargetRequest? request, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (request is null) return null;
        var cast = game.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Caster, game.Self));
        if (InstructionWorth.SizeSetBy(AimedEffect(request, game, cast)) is
            { Who: Affected.Target or Affected.ControlledByTarget } form && game.Self.Game is { } realGame)
        {
            // One view through layer 7b serves every candidate in this target request.
            return new(null, IsSorcery(cast))
                { Form = form, Basis = InstructionWorth.SizeBasis(realGame), X = cast?.FixedX, Chooser = game.Self };
        }
        if (request.Effect is not EffectDef.WhereX effect || TurnChangeRows.Of(effect) is null
            || effect.Amount is QuantityDef.TargetPower or QuantityDef.TargetPermanentManaValue) return null;
        var source = (request as ObjectTurnChangeTargetRequest)?.Source;
        return new(InstructionWorth.ObservedTurnChange(effect, game.Self, spell: cast?.Card, source: source), IsSorcery(cast));
    }

    internal static bool ServesNow(TargetRequest request, object candidate, GameContext game, TargetObservation? observed)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(game);
        if (candidate is Player player && request.Intent.HasAny(BotIntent.CombatTrick)
            && observed is { Form: { Who: Affected.ControlledByTarget group } groupForm, Basis: { } basis } groupRead)
            return SizeGroupServes(groupForm, group, player, game, groupRead.Sorcery, basis, groupRead.X);
        if (candidate is not Permanent permanent) return false;
        if (observed is { Form: { } setter } set)
            return set.Change is { } size && !Empty(size) && !GivesUpItsFight(setter, size, permanent, game.Self)
                && MattersNow(size, permanent, game, set.Sorcery);
        if (observed is { } known) return ServesChange(known.Change, known.Sorcery);
        var cast = game.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Caster, game.Self));
        var effect = AimedEffect(request, game, cast);
        if (ColorChangeWorth.BesideColor(effect) is { } beside)
        {
            if (ColorChangeWorth.BesideItsChange(effect!, [permanent], game) > 0) return true;
            effect = beside;
        }
        if (ChosenProtectionIn(effect) is { } protection) return ProtectionChoicePolicy.Helps(protection.Options, permanent, game);
        if (effect is EffectDef.AnimatePermanent animation) return AttacksOnceAnimated(animation, permanent, game);
        // A mode's request doesn't say which of the mode's targets it asks for.
        if (request.ModeIndex is null && (effect?.HelpsEachWithCounters(request.PrintedSlot ?? request.RequirementIndex) == true
            || RecentEntryActivationPolicy.HelpsRecentTarget(request, effect)))
            return permanent.Controller == game.Self && CountersServeNow(permanent, game);
        var source = (request as ObjectTurnChangeTargetRequest)?.Source;
        return InstructionWorth.ObservedTurnChange(effect, game.Self, spell: cast?.Card, source: source,
                target: permanent) is { Who: Affected.Target } change
            && ServesChange(change, IsSorcery(cast));

        bool ServesChange(TurnChange? value, bool sorcery) => value is { Who: Affected.Target } change
            && !Empty(change)
            && (EntrantGrowthResponsePolicy.StopsOpposingGrowth(game, permanent, change)
                    // A creature it can kill is worth more than the counter it stops.
                    && KillGain(change, [permanent], game.Self) >= KillGain(change, request.LegalCandidates.OfType<Permanent>(), game.Self)
                || Serves(permanent, change, sorcery, game.Self, game));
    }

    // A spell's request carries no effect: its definition does, a mode's for the targets of that mode (CR 700.2c).
    private static EffectDef? AimedEffect(TargetRequest request, GameContext game, CastInProgress? cast)
    {
        if (request.Effect is { } effect) return effect;
        if (cast is null || game.SpellDefinitions?.Invoke(cast.Card, game.Self)?.AsAnnounced(cast.Additional) is not { } spell)
            return null;
        return spell.Effect is EffectDef.Modal modal
            ? request.ModeIndex is { } mode && (uint)mode < (uint)modal.Modes.Count ? modal.Modes[mode].Effect : null
            : QuotedGrantWorth.Lending(spell.Effect) ?? spell.Effect;
    }

    private static bool IsSorcery(CastInProgress? cast) =>
        cast is not null && CurrentCharacteristics.HasType(cast.Card, CardType.Sorcery);

    // Counters that help each of several chosen creatures stay, so every one of the bot's own gains: first those the
    // coming damage counts for, which fight now or are ready to attack.
    private static bool CountersServeNow(Permanent permanent, GameContext game) =>
        CombatStatus.Of(game.Self) is { CombatDamageDealt: false } combat && combat.IsAttackingOrBlocking(permanent)
        || game.Self == game.ActivePlayer && game.CanPrepareForCombat && permanent.IsEffectivelyCreature()
            && permanent.CombatDamagePower() > 0
            && CombatDeclarationRules.AttackerReason(permanent, game.Self, game.Self.Game?.Services.Effects) is null;

    private static bool Serves(Permanent permanent, TurnChange change, bool sorcery, Player self, GameContext game) =>
        // What only takes power or toughness helps no creature of the bot's own, at sorcery speed or in a fight.
        permanent.Controller == self && !Shrinks(change) && !Weakens(change)
        && (change.Quoted is { } given && QuotedGrantWorth.Serves(permanent, given, game)
            || change.Keywords.Any(IsProtective)
                && (ThreatenedOnTheStack(permanent, change, self, game)
                    || Saves(permanent, change, self, game))
            || permanent.IsEffectivelyCreature() && !Dies(permanent, change.Toughness) && !OnlyProtects(change)
                && (game.CurrentPhase != StepStateType.DeclareBlockers || change.Power > 0
                    || change.Keywords.Contains("Double strike") || change.Keywords.Contains("Lifelink") || Fights(permanent, self))
                && Helps(permanent, change, sorcery, game, self.Game?.Services.Effects, tapped: false));

    private static bool OnlyProtects(TurnChange change) =>
        change is { Power: 0, Toughness: 0 } && change.Keywords.All(IsProtective);

    // It blocks or is blocked, before the damage (CR 510.1).
    private static bool Fights(Permanent creature, Player self) =>
        CombatStatus.Of(self) is { CombatDamageDealt: false } combat
        && combat.BlockersOf(creature).Concat(combat.AttackersBlockedBy(creature)).Any();

    private static IEnumerable<Permanent> Reached(Affected who, SpellDefinition definition, ICard card, Player self,
        GameContext game)
    {
        if (who is Affected.Each each)
            return game.AllPlayers.SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>())
                .Where(permanent => each.Includes(permanent, self));
        if (who is Affected.Target target && target.Slot < definition.TargetRequests.Count)
            return TargetEvaluator.Candidates(definition.TargetRequests[target.Slot].Spec, game,
                new TargetChooser(self, card, SourceIsSpell: true)).OfType<Permanent>();
        return [];
    }

    private static bool Shrinks(TurnChange change) => change is { Power: <= 0, Toughness: < 0, Keywords.Length: 0 };

    // What the deaths it causes are worth: a target takes the best one, a group takes the bot's own too.
    private static double KillGain(TurnChange change, IEnumerable<Permanent> affected, Player self)
    {
        var killed = affected.Where(p => p.IsEffectivelyCreature() && Dies(p, change.Toughness)).ToList();
        var theirs = killed.Where(p => p.Controller != self).Select(p => (double)SacrificeTradePolicy.Value(p)).ToList();
        return change.Who is Affected.Target ? theirs.DefaultIfEmpty(0).Max()
            : theirs.Sum() - killed.Where(p => p.Controller == self).Sum(p => (double)SacrificeTradePolicy.Value(p));
    }

    /// <summary>The targeted player whose creatures the whole <paramref name="effect"/> shrinks this turn or phases out;
    /// null for any other effect.</summary>
    internal static Affected.ControlledByTarget? NamedGroup(EffectDef? effect) =>
        effect is EffectDef.PhaseOut { Who: Affected.ControlledByTarget phased } ? phased
            : ShrinkOfNamed(effect)?.Who as Affected.ControlledByTarget;

    /// <summary>What <see cref="NamedGroup"/> gains the bot when it names <paramref name="player"/>: the deaths, or the creatures
    /// saved and the fights won (CR 608.2h, 611.2c).</summary>
    internal static int NamedGroupWorth(EffectDef? effect, object player, GameContext game) =>
        NamedGroup(effect) is not { } named ? 0
            : ShrinkOfNamed(effect) is { } shrink ? (int)KillGain(shrink, ControlledGroup(named, player, game), game.Self)
            : PhaseOutPolicy.GroupScore(game, [.. ControlledGroup(named, player, game)]);

    private static TurnChange? ShrinkOfNamed(EffectDef? effect) =>
        effect is EffectDef.ModifyPt
        {
            Who: Affected.ControlledByTarget who, Power: QuantityDef.Fixed power, Toughness: QuantityDef.Fixed toughness,
        } pump && pump.Duration == DurationDef.UntilEndOfTurn
            && new TurnChange(who, power.Value, toughness.Value, []) is var change && Shrinks(change) ? change : null;

    /// <summary>Whether <paramref name="effect"/> only protects, and <paramref name="permanent"/> would be lost now without it.</summary>
    internal static bool SavesNow(EffectDef effect, Permanent permanent, GameContext game) =>
        TurnChangeRows.Of(effect) is { } change && OnlyProtects(change) && change.Keywords.Length > 0
        && Serves(permanent, change, sorcery: false, game.Self, game);

    private static bool IsProtective(string keyword) => StopsTargeting(keyword) || keyword is "Indestructible";

    // What the change grants (CR 702.11b, 702.18a), not whether a permanent can be targeted: that is Targetability's to say.
    private static bool StopsTargeting(string keyword) => keyword is "Hexproof" or "Shroud";

    // CR 608.2b, 702.11b, 702.12b: an opponent's spell or ability aims at it, which hexproof and shroud answer whatever it does
    // and indestructible only when it may destroy; or a spell that aims at nothing may destroy it. What an ability that aims at
    // nothing does is not read, so it is no threat.
    private static bool ThreatenedOnTheStack(Permanent permanent, TurnChange change, Player self, GameContext game)
    {
        var untargetable = change.Keywords.Any(StopsTargeting);
        var indestructible = change.Keywords.Contains("Indestructible") && !CombatAbilities.HasIndestructible(permanent);
        // The bot's own spell on top may be the answer already: a second one is not spent beside it.
        if (ReferenceEquals(game.Stack.Top?.Controller, self)) return false;
        foreach (var waiting in game.Stack.GetAll())
        {
            if (ReferenceEquals(waiting.Controller, self)) continue;
            var spell = waiting as Majik.Core.Spells.Spell;
            var aimed = Majik.Core.Stack.OntoTheStack.TargetsOf(waiting);
            if (aimed.Count > 0 ? !aimed.Any(target => ReferenceEquals(target, permanent)) : spell is null) continue;
            if (untargetable && aimed.Count > 0 || indestructible && (spell is null
                || MayDestroy(game.SpellDefinitions?.Invoke(spell.Card, spell.Controller)?.Effect, permanent, spell.Controller))) return true;
        }

        return false;
    }

    // CR 701.8, 704.5g: a spell with no effect data, or with modes, may.
    private static bool MayDestroy(EffectDef? effect, Permanent permanent, Player by)
    {
        if (effect is null or EffectDef.Modal) return true;
        if (effect is EffectDef.Sequence sequence) return sequence.Steps.Any(step => MayDestroy(step, permanent, by));
        return effect.DescribeRecipientChange() is { Helps: false } change && (change.Destroys || change.Damage is not 0)
            && (change.Who is not Affected.Each each || each.Includes(permanent, by));
    }

    // CR 510.1, 704.5g, 704.5h: it fights creatures whose damage would destroy it, and the change keeps it.
    private static bool Saves(Permanent creature, TurnChange change, Player self, GameContext game)
    {
        if (game.CurrentPhase != StepStateType.DeclareBlockers || CombatStatus.Of(self) is not { CombatDamageDealt: false } combat
            || !creature.IsEffectivelyCreature() || CombatAbilities.HasIndestructible(creature)) return false;
        var fighters = combat.BlockersOf(creature).Concat(combat.AttackersBlockedBy(creature))
            .Where(other => other.Controller != self).ToList();
        var damage = fighters.Sum(other => Math.Max(0, other.GetEffectivePower()));
        var needed = creature.GetEffectiveToughness() - creature.MarkedDamage;
        if (damage <= 0 || damage < needed && !fighters.Any(other => CombatAbilities.HasKeyword(other, "Deathtouch"))) return false;
        return change.Keywords.Contains("Indestructible") || damage < needed + change.Toughness;
    }

    /// <summary>
    /// What a target is worth to <paramref name="self"/> for a change that gives power and takes toughness ("+3/-3"), which is
    /// neither a help nor a harm until the creature is known: another player's creature it kills is worth the creature, the
    /// bot's own one it kills costs as much, and one that lives through it is worth less than 1. Null for any other effect.
    /// </summary>
    public static double? WorthOfATrade(EffectDef? effect, object candidate, Player self) =>
        WorthOfATrade(InstructionWorth.ObservedTurnChange(effect, self, target: candidate as Permanent), candidate, self);

    internal static double? WorthOfATrade(TurnChange? value, object candidate, Player self)
    {
        if (value is not { Who: Affected.Target, Power: > 0, Toughness: < 0 } change
            || candidate is not Permanent creature) return null;
        var own = ReferenceEquals(creature.Controller, self);
        if (!creature.IsEffectivelyCreature() || !Dies(creature, change.Toughness))
            return own ? Math.Clamp(creature.GetEffectivePower() / 100.0, 0, 0.9) : -1;
        var worth = 1 + SacrificeTradePolicy.Value(creature);
        return own ? -1 - worth : worth;
    }

    /// <summary>Whether <paramref name="effect"/> only takes power and <paramref name="candidate"/> is a creature that would
    /// use it on <paramref name="self"/> in this combat: the target such a change is for.</summary>
    public static bool WeakensAnEnemyInCombat(EffectDef? effect, object candidate, Player self) =>
        WeakensAnEnemyInCombat(InstructionWorth.ObservedTurnChange(effect, self, target: candidate as Permanent), candidate, self);

    internal static bool WeakensAnEnemyInCombat(TurnChange? value, object candidate, Player self) =>
        value is { } change && Weakens(change)
        && candidate is Permanent creature && FightsYou(creature, self);

    private static bool Empty(TurnChange change) =>
        change is { Amount: not null, Power: 0, Toughness: 0, Keywords.Length: 0 };

    private static bool Weakens(TurnChange change) => change is { Power: < 0, Toughness: 0, Keywords.Length: 0 };

    // CR 510.1: it attacks the player, or fights a creature of theirs, and has damage left to deal.
    private static bool FightsYou(Permanent creature, Player self) =>
        creature.Controller != self && creature.GetEffectivePower() > 0
        && CombatStatus.Of(self) is { CombatDamageDealt: false } combat
        && (combat.IsUnblocked(creature) && combat.DefendingPlayerOf(creature) == self
            || combat.BlockersOf(creature).Concat(combat.AttackersBlockedBy(creature)).Any(other => other.Controller == self));

    private static bool ActsBeforeBlocks(string keyword) => KeywordGrants.Has(keyword, KeywordGrants.Use.BeforeBlocks);

    // CR 510.1, 704.5g: do not opt into lethal combat damage just to gain power.
    internal static bool LosesCombatAfterShrink(Permanent creature, Player self, int toughness)
    {
        if (CombatStatus.Of(self) is not { CombatDamageDealt: false } combat
            || !combat.IsAttackingOrBlocking(creature) || CombatAbilities.HasIndestructible(creature)) return false;
        var damage = combat.BlockersOf(creature).Concat(combat.AttackersBlockedBy(creature))
            .Sum(other => Math.Max(0, other.CombatDamagePower()));
        var remaining = creature.GetEffectiveToughness() - creature.MarkedDamage;
        return damage < remaining && damage >= remaining + toughness;
    }

    internal static bool Dies(Permanent creature, int toughness) =>
        toughness < 0 && (creature.GetEffectiveToughness() + toughness <= 0
            || !CombatAbilities.HasIndestructible(creature) && creature.GetEffectiveToughness() + toughness <= creature.MarkedDamage);

    private static bool Helps(Permanent creature, TurnChange change, bool sorcerySpeed, GameContext game,
        ContinuousEffectsService? effects, bool tapped)
    {
        var gained = change.Keywords.Where(k => !CombatAbilities.HasKeyword(creature, k)).ToList();
        if (game.CurrentPhase == StepStateType.DeclareBlockers)
            return game.Combat?.IsAttackingOrBlocking(creature) == true
                && (change.Power > 0 || change.Toughness > 0 || gained.Any(k => !ActsBeforeBlocks(k) && k is not ("Haste" or "Vigilance" or "Reach")));
        // CR 509.1a: untapped before blocks, it can stop an attacker and live through it.
        if (game.Self != game.ActivePlayer)
            return change.LeavesTapped == false && creature.IsTapped && creature.Counters.Count(Counters.CounterType.Stun) == 0
                && UntapWorth.AttackersItCouldBlock(game, creature).Any(attacker =>
                    attacker.CombatDamagePower() < creature.GetEffectiveToughness() - creature.MarkedDamage + change.Toughness);
        if (game.CurrentPhase == StepStateType.DeclareAttackers)
            return game.Combat?.IsAttacking(creature) == true && gained.Any(ActsBeforeBlocks);
        if (tapped || !game.CanPrepareForCombat) return false;
        if (gained.Contains("Haste") && creature.HasSummoningSickness && !creature.IsTapped && creature.GetEffectivePower() + change.Power > 0) return true;
        return CombatDeclarationRules.AttackerReason(creature, game.Self, effects) is null
            // A sorcery-speed one has no later moment. Haste is for a creature that lacks it (above).
            && (sorcerySpeed && (change.Power != 0 || change.Toughness != 0 || gained.Any(k => k is not ("Haste" or "Reach")))
                || gained.Contains("Vigilance"));
    }
}

internal sealed record ObjectTurnChangeTargetRequest : TargetRequest
{
    internal ObjectTurnChangeTargetRequest(TargetRequest request, Permanent source) : base(request) => Source = source;

    internal Permanent Source { get; }
}
