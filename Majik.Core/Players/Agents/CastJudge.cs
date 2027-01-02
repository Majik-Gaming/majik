using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Game.Casting;
using Majik.Core.Game.Offering;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>A bot: asked about a cast made as something resolves, it is judged by <see cref="CastJudge"/> way by way.</summary>
public interface ICastJudgingAgent : IPlayerAgent
{
    /// <summary>Whether this bot casts <paramref name="card"/> now, read as the way in question.</summary>
    bool WouldCast(GameContext game, ICard card);
}

/// <summary>
/// The bots' one judge of a cast, at priority and for what is cast as something resolves (CR 608.2g). Not a rule of the
/// game: every cast it holds back stays legal, only the bot does not propose it. It reads only the chooser's own hand and
/// what every player sees.
/// </summary>
public static partial class CastJudge
{
    /// <summary>Whether a free cast of <paramref name="card"/> is worth making: it has a use now, the sacrifice it still asks
    /// for (CR 118.9d) is worth it, it does not take the last life (CR 704.5a), and no required target or harmful group
    /// could only be on the wrong side.</summary>
    public static bool WouldCast(GameContext game, ICard card) => WorthMaking(game, card, null, free: true);

    /// <summary>Hold a normally cast sorcery for a possible attack discount when combat can lower its price.</summary>
    public static bool WaitsForAttackedOpponentDiscount(GameContext game, ICard card, IAlternativeCost? alternative,
        IReadOnlyList<IAdditionalCost>? additional = null)
    {
        var self = game.Self;
        if (game.CurrentPhase is not (StepStateType.PreCombatMain or StepStateType.PostCombatMain)
            || self != game.ActivePlayer || alternative is not null
            || card.Zone != ZoneType.Hand || !CurrentCharacteristics.HasType(card, CardType.Sorcery)
            || !HasAttackedOpponentDiscount(card.Abilities) || !game.CombatStillAhead)
            return false;

        var cost = CostReduction.TotalCost(card, self, game.AllPlayers, additional: additional, activePlayer: self);
        if (cost.Generic == 0 || cost.CheapestTotal <= cost.MinimumTotal) return false;

        var state = self.Game;
        var attacked = game.TurnState?.AttackedOpponentsOf(self);
        var opponents = game.AllPlayers.Where(opponent => opponent.IsInGame && opponent != self
            && attacked?.Contains(opponent.Id) != true
            && state?.AreOpponents(self.Id, opponent.Id) != false).ToArray();
        if (opponents.Length == 0) return false;
        var effects = state?.Services.Effects;
        return self.Zones.Battlefield.CardsView.OfType<Permanent>().Any(creature =>
            CombatDeclarationRules.AttackerReason(creature, self, effects) is null
            && CombatDeclarationRules.DefendersFor(creature, opponents, effects).Count > 0);
    }

    /// <summary>For a paired removal, take an optional second target only when it can remove an opposing permanent.</summary>
    public static IReadOnlyList<object>? ChooseSecondRemovalTarget(GameContext game, TargetRequest request)
    {
        if (request.CopyRetarget is not null || request is not { MinTargets: 0, MaxTargets: 1, DistinctFromRequest: not null }
            || request.Effect?.DescribeRecipientChange() is not { Who: Affected.TargetGroup, Helps: false } change)
            return null;
        var self = game.Self;
        if (request.Effect is EffectDef.Exile { MayExileSecondInOwnMain: true } && !game.IsOwnMainPhase(self)) return [];

        return RequiredTargetsPolicy.BestOpposingPermanent(game, request, change);
    }

    /// <summary>Save a worthwhile main-phase bonus during quiet priority. During combat or in response, the
    /// ordinary cast judgment can still use the off-main instruction (CR 117.1a, 505.1).</summary>
    public static bool WaitsForOwnMainBonus(GameContext game, ICard card, SpellDefinition definition)
    {
        if (definition.Effect is not (EffectDef.IfCastDuringOwnMain or EffectDef.Sequence
                or EffectDef.Exile { MayExileSecondInOwnMain: true })
            || game.IsOwnMainPhase(game.Self) || !game.Stack.IsEmpty
            || game.CurrentPhase is StepStateType.BeginningOfCombat or StepStateType.DeclareAttackers
                or StepStateType.DeclareBlockers or StepStateType.CombatDamage or StepStateType.EndOfCombat)
            return false;

        if (definition.Effect is EffectDef.Sequence steps
            && !steps.Steps.Any(static step => step is EffectDef.IfCastDuringOwnMain))
            return false;

        var self = game.Self;
        var specs = new Seq<TargetSpec>(definition.TargetRequests.Select(request => request.Spec));
        var chooser = new TargetChooser(self, card, SourceIsSpell: true);
        var pools = specs.Select(spec => (IReadOnlyList<object>)TargetEvaluator.Candidates(spec, game, chooser).ToList()).ToList();
        // The bonus is a second permanent of an opponent's.
        if (definition.Effect is EffectDef.Exile exile)
            return exile.DescribeRecipientChange() is { } change
                && RequiredTargetsPolicy.BestOpposingPermanent(game, definition.TargetRequests[0].WithCandidates(pools[0]), change) is [var best]
                && RequiredTargetsPolicy.BestOpposingPermanent(game,
                    definition.TargetRequests[1].WithCandidates([.. pools[1].Where(candidate => candidate != best)]), change).Count > 0;
        var view = new ModeJudge.View(game, self, specs, pools, trackRemoved: false);
        var probe = new LibraryTakeProbe(self, card, 0, game, [self], DrawsOnly: true);
        var guarded = definition.Effect is EffectDef.Sequence sequence
            ? sequence.Steps.OfType<EffectDef.IfCastDuringOwnMain>()
            : [(EffectDef.IfCastDuringOwnMain)definition.Effect];
        foreach (var branch in guarded)
        {
            var main = branch.DuringMain;
            var other = branch.Otherwise;
            var delta = main.ModeWorth(view) - (other?.ModeWorth(view) ?? 0)
                + 0.05 * (main.LifeChange(probe, self) - (other?.LifeChange(probe, self) ?? 0));
            if (delta > 0 && main.CardsTakenFromLibrary(probe, self) <= self.Zones.Library.Count)
                return true;
        }

        return false;
    }

    /// <summary>Whether a flash entry that phases its source away should wait for protection or an imminent untap.</summary>
    public static bool WaitsForPhasingEntry(GameContext game, ICard card) => PhaseOutPolicy.WaitsForEntry(game, card);

    private static bool HasAttackedOpponentDiscount(IReadOnlyList<IAbility> abilities)
    {
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is CostModifierAbility
                { Definition: { Lifetime: ModifierLifetime.ThisSpell, Quantity: QuantityDef.OpponentsAttackedThisTurn } })
                return true;
        return false;
    }

    internal static bool WorthMaking(GameContext game, ICard card, IAlternativeCost? alternative, bool free,
        SpellDefinition? definition = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(card);
        var self = game.Self;
        if (WaitsForPhasingEntry(game, card) || StaticDeclarationPolicy.HoldsPermanent(game, card)) return false;
        if (HoldOwnSourceSacrificeCast.HoldsCast(game, card, definition) || StandingGrantPolicy.Holds(game, card)) return false;
        if (!EntryReturnPolicy.WorthCasting(card, self, game, free) || (free && WastedAtZero(card))) return false;
        if (CreatureSacrificeActivationPolicy.NetCast(card, alternative, offered: null, game) <= 0) return false;
        definition ??= game.SpellDefinitions?.Invoke(card, self);
        if ((CastWayDef.RequiredOf(card) is not null || CastWayDef.SelectedGraveyardWay(card, alternative, null) is not null)
            && BotPolicies.HoldRequiredCastPayment.Holds(game, card, definition, alternative, additional: null)) return false;
        if (LifeLossRule.RefusesCast(game, self, card, definition, free, alternative: alternative)) return false;
        if (HoldDrawThatDecks.EntryDrawLeavesTooFew(game, card)) return false;
        if (definition is null)
            return !CurrentCharacteristics.HasType(card, CardType.Instant) && !CurrentCharacteristics.HasType(card, CardType.Sorcery);
        if (free && definition is { Effect: null, WouldChangeSomething: not null }
            && !definition.WouldChange(new SpellEmptinessProbe(game, self, 0) { Spell = card as Card })) return false;
        if (AttackerUntapPhasePairPolicy.HoldsSpell(game, definition)) return false;
        if (GroupTapPolicy.HoldsSpell(game, card, definition) || AttackProtectionPolicy.HoldsSpell(game, card, definition)) return false;
        if (GroupRemovalPolicy.HoldsConditionalSpell(game, card, definition)) return false;
        if (GroupRemovalPolicy.HoldsGroupSacrifice(game, card, definition)) return false;
        if (DiscardWorth.HoldsSpell(definition, card, game, alternative)) return false;
        if (BotPolicies.HoldUnmetGraveyardCast.GainsNothing(game, card, definition)) return false;
        if (BotPolicies.HoldEmptyOutsideTake.GainsNothing(definition, self)) return false;
        if (HoldEmptyLibrarySearch.GainsNothing(definition.Effect, game, card)) return false;
        if (AddsManaForNothing(game, card, definition, free, alternative)) return false;
        if (HoldDrawThatDecks.DrawsOut(definition.Effect, self)
            || HoldUnsafeSearchAndDraw.SearchDrawSafety(definition.Effect, game, card) == false
            || HoldDrawThatDecks.NamedDrawLeavesTooFew(definition.Effect, game, card)
            || HoldDrawThatDecks.GreatestManaDrawIsUnwise(definition.Effect, game, card)) return false;
        if (TurnChangePolicy.HoldsSpell(definition, card, self, game)) return false;
        if (CountedDamageWorth.HoldsSpell(game, card, definition)) return false;
        if (GraveyardReturnPolicy.HoldsSpell(definition, card, game)) return false;
        if (!AnnouncedTokenPolicy.WorthCasting(game, card, definition, alternative, fixedX: free ? 0 : null)) return false;
        if (definition.Effect is EffectDef.GrantGraveyardFlashback
            && !OpensOwnManaFlashback(game, card, alternative, free)) return false;
        if (!HasPayableAim(game, card, definition, alternative, additional: null,
                fixedX: free ? 0 : null, withoutPayingManaCost: free))
            return false;
        // CR 107.3b: a free cast's X is 0.
        if (free && definition.HasVariableX && ManaCost.Parse(card.ManaCost ?? "").HasX
            && !AimedByXPolicy.Applies(definition) && !AnnouncedTokenPolicy.MakesTokens(definition.Effect)
            && (CurrentCharacteristics.HasType(card, CardType.Instant) || CurrentCharacteristics.HasType(card, CardType.Sorcery))) return false;
        // Before the target checks, which skip a spell whose modes are not chosen yet (CR 601.2b).
        if (definition.Effect is EffectDef.Modal) return ModeJudge.Worthwhile(game, self, card, definition, alternative: alternative,
            fixedX: free ? 0 : null, free: free);
        return TargetPoolDefaults.HasOpposingStackTarget(definition, game)
            // CR 608.2b, 608.2g: what is resolving now, an opponent's included, is gone before the spell resolves.
            && !TargetPoolDefaults.AimsOnlyAtResolving(definition, game)
            && !OnlyReachesTheWrongSide(definition, card, game)
            && !definition.HasIdleHalf(half => !WorthMaking(game, card, alternative, free, half));
    }

    /// <summary>Hold a standalone group tap until it can change combat.</summary>
    public static bool WaitsToTapAGroup(GameContext game, ICard card, SpellDefinition definition) =>
        GroupTapPolicy.HoldsSpell(game, card, definition);

    /// <summary>Hold a declaration restriction when there is no attack it would protect the caster from.</summary>
    public static bool WaitsForAttackProtection(GameContext game, ICard card, SpellDefinition definition) =>
        AttackProtectionPolicy.HoldsSpell(game, card, definition);

    /// <summary>CR 702.88a. Credit the chance of one more useful cast when comparing hand casts.
    /// The offer itself is judged again in the upkeep position.</summary>
    public static int ReboundValue(GameContext game, ICard card) =>
        card.Zone == ZoneType.Hand && Keywords.Rebound.Has(card) && WouldCast(game, card) ? 1 : 0;

    /// <summary>Credit a permanent's printed damage trigger for the extra opponents it can reach (CR 510.2, 722.2).</summary>
    public static int ExtraCombatDamageRecipients(GameContext game, ICard card)
    {
        if (card is not Permanent { IsFaceDown: false, Definition.Faces: [var face] }) return 0;
        var extra = 0;
        for (var index = 0; index < face.Abilities.Count; index++)
        {
            var ability = face.Abilities[index];
            if (ability is StationSymbolDef station)
            {
                for (var line = 0; line < station.Abilities.Count; line++)
                    extra = Math.Max(extra, Extra(station.Abilities[line] as TriggeredAbilityDef));
            }
            else extra = Math.Max(extra, Extra(ability as TriggeredAbilityDef));
        }
        return extra;

        int Extra(TriggeredAbilityDef? trigger) => CombatHitDamagePolicy.Instruction(trigger) is null
            ? 0 : Math.Max(0, game.Opponents.Count - 1);
    }

    /// <summary>Extra priority for a permanent whose recurring group grant can improve the current team.</summary>
    internal static int SharedKeywordValue(ICard card, Player controller)
    {
        var benefit = 0;
        var abilities = card.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is TriggeredAbility { DefinedEffect: EffectDef.ShareKeywords share })
                benefit = Math.Max(benefit, Math.Min(4, share.PotentialGroupGrants(controller)));
        return benefit;
    }

    // Estimate an exile slot's value after resolution. Use only an object the chooser is already looking at.
    // The real play will still be judged from exile with priority (CR 305.2, 601.3).
    internal static bool CanPlayAfterLook(GameContext game, Player player, ICard card, HiddenZoneReveals.Scope showing)
    {
        var step = game.CurrentPhase;
        var hasMainThisTurn = ReferenceEquals(game.ActivePlayer, player)
            && step is not (StepStateType.End or StepStateType.Cleanup);
        if (hasMainThisTurn && game.WhyNotPlayLandWhileResolving is { } land
            && (land(player, card, false) is null || land(player, card, true) is null)) return true;
        if (step is { } now && Rules.ActionValidator.WhyCantCastNow(card, player, hasMainThisTurn, now) is not null) return false;
        var definition = game.SpellDefinitions?.Invoke(card, player);
        // Asking about a card with no rules reports it to the host by name, as if it were being cast.
        // Only the chooser has seen this one (CR 701.20e).
        if (game.SpellDefinitions is not null && CastDefinitions.OrPermanent(card, definition) is null) return false;
        return game.WhyNotCastWhileResolving is { } spell
            && spell(player, card, EffectCast.PayingItsCosts.ForLibrarySelection(showing)) is null
            && (definition is null || !TargetPoolDefaults.AimsOnlyAtResolving(definition, game));
    }

    // The choice is made before resolution ends. The forecast uses public faces and the same cost pipeline.
    internal static bool CanPlayFromTimedExile(GameContext game, Player player, ICard option, Keywords.ExilePlayExpiry expiry)
    {
        if (option is not Card { Zone: ZoneType.Exile, IsExiledFaceDown: false } card) return false;
        var main = BotPolicies.TopSelection.HasMainInWindow(game, player, expiry);
        if (main && (game.LandPlayLeftToEffect || expiry != Keywords.ExilePlayExpiry.EndOfTurn)
            && (PlayableLand(false) || PlayableLand(true))) return true;

        // The lands untap first: what the card costs is for the choice among those that have a cost (CR 118.6, 502.3).
        if (BotPolicies.TopSelection.ReachesNextTurn(game, player, expiry))
            return card.ManaCost is { Length: > 0 }
                && (game.SpellDefinitions is not { } rules || CastDefinitions.OrPermanent(card, rules(card, player)) is not null);

        var ways = ResolvingCasts.Ways(card, player, EffectCast.PayingItsCosts.ForExiledObject(card.Ref),
            game, player.Game?.Services.Effects, out _);
        var step = main ? StepStateType.PostCombatMain : game.CurrentPhase;
        return ways.Any(way => step is not { } now || As(game, card, way.Alternative, way.BackFace == true,
            way.Additional, _ => Rules.ActionValidator.WhyCantCastNow(card, player, main, now) is null));

        bool PlayableLand(bool backFace) => Rules.PlayPermissions.IsLand(card, backFace)
            && CardData.CardImplementation.IsFacePlayable(card, backFace, out _);
    }

    /// <summary>Forecast a spell that grants own-mana flashback and a useful follow-up cast through the shared cast stages.</summary>
    public static bool OpensOwnManaFlashback(GameContext game, ICard? source, IAlternativeCost? alternative = null,
        bool withoutPayingManaCost = false)
    {
        var self = game.Self;
        var graveyard = self.Zones.Graveyard.CardsView;
        if (graveyard.Count == 0 || Effects.ContinuousEffectsService.HasStaticFlashbackProvider(self)) return false;

        var dry = new OfferDryRun(game, self.Game?.Services.Effects);
        var reserved = source is not null && !withoutPayingManaCost
            ? CostReduction.GetEffectiveCost(source, self, game.AllPlayers, alternative?.AlternativeManaCost,
                activePlayer: game.ActivePlayer)
            : ManaCost.Zero;
        var payment = Payments.PaymentContext.For(self).Search;
        for (var i = 0; i < graveyard.Count; i++)
        {
            if (graveyard[i] is not Card card || ReferenceEquals(source, card)
                || !EffectDef.GrantGraveyardFlashback.Includes(card) || card.RuntimeFlashbackChargesItsManaCost
                || card.RuntimeFreeFlashback) continue;
            foreach (var way in CastOptions.Granted(card, self, game, forecastOwnManaGrant: true))
            {
                if (dry.Inspect(way, forecastPermission: true) is not { Total: { } cost } future
                    || OnlyPreparesACast(future.Definition.Effect)
                    || !reserved.IsZero && !CanFundBoth(payment, self, reserved, cost.Match)) continue;
                if (CastOptions.FromGraveyard(card, self, game).Any(existing => existing.SelectedFace == way.SelectedFace
                    && dry.Inspect(existing) is not null)) continue;
                if (As(game, card, way.Alternative, way.BackFace == true, way.Additional,
                    view => WorthMaking(view, card, way.Alternative, free: false)
                        && future.Definition.Effect?.EmptiesLibrary(new LibraryTakeProbe(self, card, future.X ?? 0, view, [self]), self) != true))
                    return true;
            }
        }
        return false;
    }

    // A shared mana source can pay only once. Forecast an automatic payment for the combined
    // bill with unrestricted mana, since the two spells need not accept the same restricted units.
    internal static bool CanFundBoth(ManaPaymentResolver payment, Player payer, ManaCost reserved, ManaCost followUp,
        ICard? excluded = null) =>
        payment.CanAutoPay(payer, reserved.Combine(followUp), excluded, ManaSpendContext.None);

    // A spell that only prepares a later cast is no use to another such spell. Each is judged by its follow-up,
    // so counting one as the other's would also never end.
    internal static bool OnlyPreparesACast(EffectDef? effect) =>
        effect is EffectDef.GrantGraveyardFlashback or EffectDef.CopyNextInstantOrSorcery
            || OwnCastWatcher(effect) is not null
            || effect is EffectDef.Modal modal && modal.Modes.Any(mode => OnlyPreparesACast(mode.Effect));

    /// <summary>CR 601.2b-c: an X-bounded cast needs a worthwhile aim at an X its caster can pay, a copy
    /// instruction a spell worth copying (CR 707.10c), an exile-for-play spell cards to exile (CR 406), and a spell that only
    /// divides damage something of the other side's to deal it to (CR 115.6).</summary>
    public static bool HasPayableAim(GameContext game, ICard card, SpellDefinition definition,
        IAlternativeCost? alternative = null, IReadOnlyList<IAdditionalCost>? additional = null, int? fixedX = null) =>
        HasPayableAim(game, card, definition, alternative, additional, fixedX, withoutPayingManaCost: false);

    /// <summary>Judge the aim of a cast that may be offered without paying mana. That offer is not made again, so it does not wait.</summary>
    public static bool HasPayableAim(GameContext game, ICard card, SpellDefinition definition,
        IAlternativeCost? alternative, IReadOnlyList<IAdditionalCost>? additional, int? fixedX,
        bool withoutPayingManaCost) =>
        BotPolicies.TopSelection.KeepsLibrary(game, definition.Effect, fixedX ?? 1)
        && (definition.Effect is not EffectDef.PlayerSacrifices { Who: Definitions.Drawers.Each or Definitions.Drawers.EachOtherPlayer } sacrifice
            || sacrifice.WouldChangeSpell!(new SpellEmptinessProbe(game, game.Self, fixedX) { Spell = card as Card }))
        && ShuffleRedrawHasAim(game, card, definition.Effect)
        && HandRedrawPolicy.WorthDoing(game, card, definition.Effect, definition.TargetRequests)
        && WorthSacrificingForReturn(game, card, definition.Effect)
        && (withoutPayingManaCost || !SpellCopyPolicy.WaitsForOwnSetup(game, card))
        && TurnWatcherHasAim(game, card, definition.Effect, alternative, withoutPayingManaCost)
        && (definition.Effect is not EffectDef.CopyNextInstantOrSorcery
            || CanFollowWithCopyableCast(game, card, alternative, withoutPayingManaCost))
        && WardPricePolicy.LeavesWhatIsOwed(game, card, alternative, additional, withoutPayingManaCost)
        && ReachesPastWard(game, card, definition, alternative, additional, withoutPayingManaCost)
        && BorrowedCreaturePolicy.WorthCasting(game, card, definition)
        && DividedDamagePolicy.HasAim(game, card, definition)
        && SpellCopyPolicy.HasAim(game, card, definition) && (!AimedByXPolicy.Applies(definition)
            || AimedByXPolicy.ChooseX(game, card, definition, alternative, additional, fixedX) is not null);

    // CR 702.21a: a harm that every target of the others' would have countered waits for the mana, or for another target.
    private static bool ReachesPastWard(GameContext game, ICard card, SpellDefinition definition, IAlternativeCost? alternative,
        IReadOnlyList<IAdditionalCost>? additional, bool withoutPayingManaCost)
    {
        if (definition.Modes.Count > 0 || definition.TargetRequests.Count == 0 || !WardPricePolicy.IsOnTheTable(game)) return true;
        var self = game.Self;
        WardPricePolicy.Toll? toll = null;
        for (var slot = 0; slot < definition.TargetRequests.Count; slot++)
        {
            var request = definition.TargetRequests[slot];
            if (request.MinTargets <= 0
                || (Harms(definition.Effect, slot) ?? Read(card, request, slot, definition.TargetRequests.Count)) != true) continue;
            var others = TargetEvaluator.Candidates(request.Spec, game, new TargetChooser(self, card, SourceIsSpell: true))
                .Where(candidate => IsOf(candidate, self) == false).ToList();
            if (others.Count == 0) continue;
            // CR 601.2f-h: the printed additional costs are paid before the ward asks, like the offered ones.
            toll ??= WardPricePolicy.Toll.ForCast(game, card, alternative,
                definition.AdditionalCostsOrEmpty is { Count: > 0 } printed ? [.. printed.Union(additional ?? [])] : additional,
                withoutPayingManaCost);
            if (others.TrueForAll(toll.IsOutOfReach)) return false;
        }
        return true;
    }

    private static bool WorthSacrificingForReturn(GameContext game, ICard card, EffectDef? effect)
    {
        if (effect is not EffectDef.MayPay
            {
                Price: CostDef.Sacrifice price,
                Then: EffectDef.ReturnFromGraveyard { Who: Affected.YourGraveyardCards, To: ReturnTo.Battlefield } returns,
            }) return true;
        var context = new EffectContext(ResolutionContext.For(game.Self, null, game, chosenTargets: null), card);
        var cost = (SacrificeFilteredCost)price.Bind(new CostContext(card, game.Self) { Resolving = true });
        return SacrificeGain.WorthResolutionPayment(returns, context, cost);
    }

    // CR 603.7b / 514.2. Reserve mana for both spells and inspect the bot's own available cast ways.
    private static bool CanFollowWithCopyableCast(GameContext game, ICard source, IAlternativeCost? alternative,
        bool withoutPayingManaCost)
    {
        var reserved = withoutPayingManaCost ? ManaCost.Zero
            : CostReduction.GetEffectiveCost(source, game.Self, game.AllPlayers, alternative?.AlternativeManaCost,
                activePlayer: game.ActivePlayer);
        return CanFollowWithCopyableCast(game, source, reserved);
    }

    /// <summary>CR 602.2, 603.7: set up a copy when a worthwhile cast from hand can follow the activation.</summary>
    /// <param name="followUp">Only this card's cast counts; null: any in hand.</param>
    public static bool WorthActivatingNextCastCopy(IActivatedAbility ability, GameContext game, ICard? followUp = null)
    {
        var self = game.Self;
        if (SpellCopyPolicy.HasOwnSetup(game)
            || new OfferDryRun(game, self.Game?.Services.Effects).WhyNotActivate(ability) is not null
            || self.Game?.Services.Triggers.WaitingOrDelayed.Any(trigger =>
                trigger is DelayedTriggeredAbility { Program: TriggerProgram.NextInstantOrSorceryCopyProgram }
                && ReferenceEquals(trigger.Controller, self)) == true)
            return false;
        var what = Activatable.Of(ability);
        var total = ActivationTotal.Of(what, what.Costs, self, []);
        var excluded = TotalCost.SourceSpentBy(what.Costs, what.Source as ICard);
        return CanFollowWithCopyableCast(game, null, total.Mana, ownHandOnly: true, excluded, followUp);
    }

    private static bool CanFollowWithCopyableCast(GameContext game, ICard? source, ManaCost reserved,
        bool ownHandOnly = false, ICard? excluded = null, ICard? followUp = null)
    {
        if (game.CurrentPhase == StepStateType.Cleanup) return false;
        var self = game.Self;
        var dry = new OfferDryRun(game, self.Game?.Services.Effects);
        var payment = PaymentContext.For(self).Search;
        foreach (var way in CastOptions.Candidates(self, game))
        {
            if (way.Card == source || way.Kind == CastOptions.SuspendKind || ownHandOnly && way.Zone != ZoneType.Hand
                || followUp is not null && way.Card != followUp
                || dry.Inspect(way) is not { Total: { } total } cast
                || OnlyPreparesACast(cast.Definition.Effect)
                || (!reserved.IsZero || excluded is not null)
                    && !CanFundBoth(payment, self, reserved, total.Match, excluded))
                continue;
            if (As(game, way.Card, way.Alternative, way.BackFace == true, way.Additional,
                view => Triggers.CastMatches(way.Card, EffectDef.CopyNextInstantOrSorcery.CastFilter)
                    && !way.Card.Abilities.OfType<KeywordAbility>().Any(KeywordMarkers.IsUncopiable)
                    && WorthMaking(view, way.Card, way.Alternative, free: false)
                    && (cast.Definition.Effect?.CardsTakenFromLibrary(new LibraryTakeProbe(self, way.Card, cast.X ?? 0, view, [self]), self) ?? 0)
                        <= self.Zones.Library.Count / 2))
                return true;
        }
        return false;
    }

    /// <summary>CR 107.3b, 704.5f: a creature cast for X = 0 with no toughness of its own dies.</summary>
    public static bool WastedAtZero(ICard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return card is Permanent permanent && CurrentCharacteristics.IsCreature(card) && permanent.GetEffectiveToughness() <= 0
            && ManaCost.Parse(card.ManaCost ?? "").HasX;
    }

    /// <summary>Whether a required harm of the spell could only be taken by its caster's own, a required help only by the
    /// others' (an Aura's side included, CR 303.4a), a harmful group reaches only its caster's own, or the targets it must have
    /// would cost its caster more than the others (<see cref="RequiredTargetsPolicy"/>).</summary>
    /// <param name="pool">Target pools shared by one decision; null: each is read here.</param>
    /// <param name="harmOnly">A help that only the others' could take is left to the caller to judge.</param>
    public static bool OnlyReachesTheWrongSide(SpellDefinition definition, ICard card, GameContext game,
        Func<TargetSpec, TargetChooser, IReadOnlyList<object>>? pool = null, bool harmOnly = false)
    {
        ArgumentNullException.ThrowIfNull(definition);
        // Which modes will be chosen is not known yet; where every one must be (a fused split card, CR 702.102d), each counts.
        return (definition.Modes.Count == 0 || definition.MinModes >= definition.Modes.Count)
            && OnlyReachesTheWrongSide(definition.Effect, definition.TargetRequests, card, game, pool, harmOnly);
    }

    /// <summary>The same of one mode of a modal spell (CR 700.2): its own effect, with only its own target requests.</summary>
    public static bool OnlyReachesTheWrongSide(EffectDef? effect, IReadOnlyList<TargetRequest> requests, ICard card,
        GameContext game, Func<TargetSpec, TargetChooser, IReadOnlyList<object>>? pool = null, bool harmOnly = false)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(game);
        if (requests.Count == 0 && (InstructionWorth.HoldsJoinedSelfCost(effect, card, game)
            || effect?.ActsOnNothing(card, game) == true)) return true;
        if (effect is EffectDef.ReturnChosenToOwnersHand { Who: Drawers.Each } returned
            && ReturnPricePolicy.ChosenReturnWorth(returned, game) <= 0) return true;
        if (effect is EffectDef.PutIntoLibrary move && requests is [var libraryTarget])
            return !BotPolicies.LibraryMoveWorth.WorthTargeting(move, libraryTarget.Spec, card, game, pool);
        var self = game.Self;
        var slots = requests.Count;
        var redirectAura = BotPolicies.DamageRedirectTargets.RedirectsToBearer(card);
        var attachment = slots > 0 && StaticBearerPolicy.Of(card, self) is { } conditional
            && (conditional.CanShrink || conditional.ScoresWholeCard) ? conditional : null;
        for (var slot = 0; slot < slots; slot++)
        {
            var request = requests[slot];
            // Words that name only the bot's own leave no choice of side (the bot's creature in a fight).
            if (request.MinTargets <= 0 || request.Spec.Description.Contains("you control", StringComparison.OrdinalIgnoreCase)) continue;
            var harmful = Harms(effect, slot) ?? Read(card, request, slot, slots);
            if (!redirectAura && attachment is null && (harmful is null || harmOnly && harmful == false)) continue;
            var gainsFromEnemyAttackers = harmful == false && WatchedDamageTargets.IsDefensiveLifeAura(card);
            var chooser = new TargetChooser(self, card, SourceIsSpell: true);
            var asked = request.Spec.Filter == CreaturePhrase ? request.Spec with { Filter = Creatures } : request.Spec;
            if (!TargetEvaluator.AnyCandidate(
                    request.Spec, pool?.Invoke(asked, chooser) ?? TargetEvaluator.Pool(asked, game, chooser), chooser,
                    candidate => redirectAura ? BotPolicies.DamageRedirectTargets.BearerValue(self, candidate) > 0
                        : attachment is not null ? attachment.Score(candidate) > 0
                        : IsOf(candidate, self) is not { } own || own != harmful
                            || gainsFromEnemyAttackers && candidate is Permanent host && WatchedDamageTargets.IsAttacker(host))) return true;
        }
        // CR 601.2c: nor fill a number of targets it must have with its own for less than the others lose.
        return HarmsOnlyItsOwnGroup(effect, game) || !RequiredTargetsPolicy.WorthCasting(effect, requests, card, self, game);
    }

    /// <summary>Whether the announced kicker has a useful instruction in the visible position.</summary>
    public static bool WorthKicking(GameContext game, ICard card, IReadOnlyList<IAdditionalCost>? additional)
    {
        var kicks = KickerChoices.Of(additional);
        var bargain = LinkedCastChoice.Has(additional, OptionalPriceKind.Bargain);
        if (kicks.Total == 0 && !bargain) return true;
        if (card.ManaCost?.Contains("{X}", StringComparison.Ordinal) == true
            && game.SpellDefinitions?.Invoke(card, game.Self) is { HasVariableX: true } spell
            && !AnnouncedTokenPolicy.WorthCasting(game, card, spell.AsAnnounced(additional), additional: additional)) return false;
        if (TokenCopyPolicy.WorthKicking(game, card) is { } copies) return copies;
        if (KickedSpellWorth.WorthSacrificeEntry(game, card, additional, kicks) is { } sacrifice) return sacrifice;

        if (!bargain && game.SpellDefinitions?.Invoke(card, game.Self) is { Kicked: not null } printed
            && (DoubleCountersPolicy.WorthKicker(printed, card, game)
                ?? KickedSpellWorth.Worth(game, card, printed, additional!)) is { } worth) return worth;

        var hasKickedEntry = false;
        var usefulEntry = false;
        foreach (var ability in card.Abilities)
        {
            if (ability is not TriggeredAbility { Program: TriggerProgram.FrameProgram
                { Frame: { When: TriggerDef.EntersSelf, If: ConditionDef.SourceWasKicked condition } frame } }
                || !condition.Matches(kicks, bargain)) continue;
            hasKickedEntry = true;
            var useful = WorthEntryTrigger(game, card, frame);
            if (!useful && condition.KickerIndex is not null) return false;
            usefulEntry |= useful;
        }
        return !hasKickedEntry || usefulEntry;
    }

    /// <summary>Whether the ability a permanent brings by entering (or leaving again at once) finds something worth
    /// doing now.</summary>
    /// <param name="spentForIt">The card is given up for the ability (evoke), or its price paid for it: an "up to" count
    /// that could only reach the wrong side is worth nothing.</param>
    internal static bool WorthEntryTrigger(GameContext game, ICard card, TriggeredAbilityDef frame, bool spentForIt = false)
    {
        // A bonus that ends at cleanup is paid for only when someone can use it this turn.
        if (card is Permanent entrant && TurnChangePolicy.HelpsOnEntry(frame, entrant, game) is { } helps) return helps;

        if (SkipTurnWorth.WorthRemoving(frame.Effect, card as Permanent, game) is { } removes) return removes;

        var probe = new LibraryTakeProbe(game.Self, card, X: 0, game, [game.Self]);
        if (frame.Effect.EmptiesLibrary(probe, game.Self)) return false;

        if (!HandRedrawPolicy.WorthDoing(game, card, frame.Effect, frame.Targets, entering: true)) return false;
        var chooser = new TargetChooser(game.Self, card);
        if (DoubleCountersPolicy.Worth(frame.Effect, slot => frame.Targets[slot], chooser, game) is { } doubled) return doubled;
        if (frame.Effect is EffectDef.PlayersDiscard { Who: Drawers.Target } discard
            && !CardData.ContextOpponents.Of(game.AllPlayers, game.Self)
                .Any(player => BotPolicies.DiscardWorth.For(game.Self, player, discard.EstimatedCount) > 0)) return false;
        if (frame.Effect is EffectDef.PreventDamage { Recipient: Affected.Target } shield && frame.Targets is [var shielded])
            return TargetEvaluator.Candidates(shielded, game, chooser).Any(candidate => DamageShieldWorth.For(game, shield, candidate) > 0);
        if (frame.Targets.Count == 0) return true;
        foreach (var spec in frame.Targets)
            if (spec.Min > 0
                && TargetEvaluator.Candidates(spec, game, chooser).Take(spec.Min).Count() < spec.Min)
                return false;

        if (frame.Targets.All(spec => spec.Min == 0)
            && !frame.Targets.Any(spec => TargetEvaluator.Candidates(spec, game, chooser).Any())) return false;

        var requests = frame.Targets.Select(spec => TargetRequest.For(spec, frame.Effect))
            .Select(request => spentForIt && request.MinTargets == 0 ? request with { MinTargets = 1 } : request).ToArray();
        return !OnlyReachesTheWrongSide(frame.Effect, requests, card, game);
    }

    /// <summary>What <paramref name="judge"/> says of a proposed cast: with the card read as the face the cast announces (an
    /// adventure, a half, a back face: CR 709.3, 712.3, 716.3) and that face's definition, or as the card itself.
    /// A back-face land play returns the default result without calling the judge.</summary>
    public static TResult AsAnnounced<TResult>(GameContext game, PriorityAction.CastSpell cast,
        Func<GameContext, TResult> judge) where TResult : struct
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(judge);
        return CastsAFace(cast)
            ? As(game, cast.Card, cast.AlternativeCost, cast.MdfcBackFace == true, additional: null, judge)
            : judge(game);
    }

    /// <summary>Whether the cast is of a face with a definition of its own.</summary>
    public static bool CastsAFace(PriorityAction.CastSpell cast)
    {
        ArgumentNullException.ThrowIfNull(cast);
        return cast.MdfcBackFace == true || cast.AlternativeCost is IFaceCastCost
            || HasSplitSpellFaces(cast.Card);
    }

    /// <summary>Whether the card has a paired spell definition that can be scored one half at a time.</summary>
    public static bool HasSplitSpellFaces(ICard card) => card is Card { Definition.HasSplitSpellFaces: true };

    private static TResult As<TResult>(GameContext game, ICard card, IAlternativeCost? alternative, bool backFace,
        IReadOnlyList<IAdditionalCost>? additional, Func<GameContext, TResult> judge) where TResult : struct
    {
        var back = backFace ? (card as Card)?.MdfcState?.CastableBackFace : null;
        if (back is { IsLand: true }) return default;
        var face = back is null ? CastFaces.For(card, alternative) : back.SpellFace;
        using var asCast = face is null ? null : (card as Card)?.ReadAsFace(face);
        var definition = CastDefinitions.Of(card, game.Self, alternative, back, game)?.AsAnnounced(additional, alternative);
        return judge(game.Casting(card, definition));
    }

    // The same permanents: the phrase is parsed for each permanent there is, the filter reads its types. Most Auras.
    internal static readonly Selector CreaturePhrase = Selector.Described("target creature");
    internal static readonly Selector Creatures = Selector.Permanents(ObjectFilter.Is(CardType.Creature));

    // What the card's text says of a slot its data says nothing of (an Aura, a spell with no effect data); else what the
    // request's intent says.
    private static bool? Read(ICard card, TargetRequest request, int slot, int slots)
    {
        // A reanimation Aura puts the card under the caster's control, whichever graveyard it names.
        if (request.Effect is EffectDef.ReanimateAndAttach) return null;
        var read = TargetEffect.OfSpell(card, request, slot, slots);
        // A permanent exiled and returned is its own judgement (CR 400.7).
        if (read.Returns is not null) return null;
        // Whose graveyard a card is exiled from is not a side: its own costs it little, and the text says there is more.
        if (read.Polarity == TargetPolarity.Harmful
            && request.Spec.Description.Contains("graveyard", StringComparison.OrdinalIgnoreCase)) return null;
        return read.Polarity switch
        {
            TargetPolarity.Harmful => true,
            TargetPolarity.Beneficial => false,
            _ => request.Intent.HasAny(BotIntent.Removal | BotIntent.Burn) ? true : null,
        };
    }

    // Whether the target is self's; null for a kind not known here.
    private static bool? IsOf(object target, Player self) => target switch
    {
        Player player => ReferenceEquals(player, self),
        ICard held => ReferenceEquals(held.Controller ?? held.Owner, self),
        Majik.Core.Stack.IStackObject waiting => ReferenceEquals(waiting.Controller, self),
        _ => null,
    };

    // What the spell's data says of the slot: harmful, not, or nothing.
    private static bool? Harms(EffectDef? effect, int slot)
    {
        if (effect?.DescribeBorrowedTarget() == slot) return true;
        if (effect is EffectDef.Sequence sequence)
        {
            foreach (var step in sequence.Steps)
                if (Harms(step, slot) is { } said) return said;
            return null;
        }
        return effect is not EffectDef.ExileThenReturn
            && effect?.DescribeRecipientChange() is { Who: Affected.Target target } change && target.Slot == slot
            ? !change.Helps : null;
    }

    // A harmful group instruction that reaches none of the other side's permanents.
    internal static bool HarmsOnlyItsOwnGroup(EffectDef? effect, GameContext game)
    {
        if (effect is EffectDef.Sequence sequence) return sequence.Steps.Any(step => HarmsOnlyItsOwnGroup(step, game));
        if (effect?.DescribeRecipientChange() is not { Helps: false, Who: Affected.Each each }) return false;
        var self = game.Self;
        return !game.AllPlayers.Any(player => !ReferenceEquals(player, self)
            && player.Zones.Battlefield.CardsView.OfType<Permanent>().Any(permanent => each.Includes(permanent, self)));
    }

    // ── which way (CR 601.2b) ────────────────────────────────────────────────

    /// <summary>Whether <paramref name="card"/>, which <paramref name="effect"/> lets its holder cast, has a way the bot would
    /// take: an adventure, a half of a split card, a back face (CR 709.3, 712.3, 716.3).</summary>
    internal static bool WouldCastSomeWay(
        GameContext game, ICard card, EffectCast effect, Func<GameContext, ICard, bool> wouldCast)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(effect);
        var ways = ResolvingCasts.Ways(card, game.Self, effect, game, game.Self.Game?.Services.Effects, out _);
        return ways.Any(way => Worth(game, way, wouldCast));
    }

    /// <summary>A bot's answer to a question about a cast made as something resolves: which card of its hand to cast,
    /// whether to cast the card offered, which way. False: not one this judge answers.</summary>
    internal static bool TryAnswer<TAnswer>(
        Decision<TAnswer> decision, Func<GameContext, ICard, bool> wouldCast, out TAnswer answer)
    {
        answer = default!;
        if (decision.Context is not { Casting: { } effect, View: { } view }) return false;
        var game = view.AsSeenBy(decision.For);
        object? said;
        switch ((Decision)decision)
        {
            case ChooseOne<ICard> pick:
                // The question is a cast whatever zone it shows (a look says Tutor, a reveal nothing).
                said = effect.TokenFallback is { } token
                    ? CastOverToken(game, pick.Options, effect, token, wouldCast)
                    : pick.Context.Reason == DecisionReason.CastOffer
                        ? BestResolvingCast(game, pick.Options, effect, wouldCast, double.NegativeInfinity)
                        : HandPickPolicy.Pick(pick.For, pick.Options, pick.Optional, BotIntent.CardAdvantage,
                        (_, card) => WouldCastSomeWay(game, card, effect, wouldCast));
                break;
            case YesNo { Context.CastCard: { } card }:
                said = WouldCastSomeWay(game, card, effect, wouldCast);
                break;
            case ChooseOption option when ChooseWay(option, wouldCast) is { } way:
                said = way;
                break;
            default:
                return false;
        }
        answer = (TAnswer)said!;
        return true;
    }

    /// <summary>The answer to a <see cref="DecisionReason.CastWay"/> question: the way the judge likes best, or not casting
    /// when it likes none and that may be chosen. Null when the question carries no ways, or they do not differ in what
    /// is cast (a kicker, an offspring), which the bot's choice of modes answers.</summary>
    internal static IReadOnlyList<int>? ChooseWay(ChooseOption question, Func<GameContext, ICard, bool> wouldCast)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(wouldCast);
        if (question is not { Ways: { } ways, Context.View: { } view }) return null;
        var game = view.AsSeenBy(question.For);
        int? best = null;
        var (rank, any) = ((0, 0), question.Context.Casting?.Price is MadnessAlternativeCost);
        var bestWorth = double.NegativeInfinity;
        for (var i = 0; i < ways.Count; i++)
        {
            any |= ways[i].Kind != ways[0].Kind || ways[i].Label != ways[0].Label && ways[i].Additional is null;
            if (!Worth(game, ways[i], wouldCast)) continue;
            var worth = question.Context.Casting?.TokenFallback is null ? 0 : ResolvingWorth(game, ways[i]);
            var here = Rank(ways[i]);
            if (worth > bestWorth || worth == bestWorth && here.CompareTo(rank) > 0)
                (best, rank, bestWorth) = (i, here, worth);
        }
        if (!any) return null;
        if (best is { } chosen) return [chosen];
        // The option after the ways is not to cast it.
        return question.Options.Count > ways.Count ? [ways.Count] : null;
    }

    // Compare the promised token with a spell read as its legal way, using the same effect values as modal choices.
    private static ICard? CastOverToken(GameContext game, IReadOnlyList<ICard> cards, EffectCast effect,
        EffectDef.CreateCreatureTokens token, Func<GameContext, ICard, bool> wouldCast)
    {
        var self = game.Self;
        var hasLegend = token.Legendary && self.Zones.Battlefield.CardsView.Any(card => card.Name == token.Named
            && CurrentCharacteristics.HasSupertype(card, CardSupertype.Legendary));
        var tokenWorth = hasLegend ? 0 : token.ModeWorth(new ModeJudge.View(game, self, default, [], false));
        return BestResolvingCast(game, cards, effect, wouldCast, tokenWorth);
    }

    private static ICard? BestResolvingCast(GameContext game, IReadOnlyList<ICard> cards, EffectCast effect,
        Func<GameContext, ICard, bool> wouldCast, double bestWorth)
    {
        var self = game.Self;
        ICard? best = null;
        foreach (var card in cards)
            foreach (var way in ResolvingCasts.Ways(card, self, effect, game, self.Game?.Services.Effects, out _))
            {
                if (!Worth(game, way, wouldCast)) continue;
                var worth = ResolvingWorth(game, way);
                if (worth <= bestWorth) continue;
                (best, bestWorth) = (card, worth);
            }
        return best;
    }

    private static double ResolvingWorth(GameContext game, CastOption way)
    {
        var worth = 0.0;
        As(game, way.Card, way.Alternative, way.BackFace == true, way.Additional, view =>
        {
            var card = way.Card;
            var definition = view.SpellDefinitions?.Invoke(card, view.Self)?.AsAnnounced(way.Additional, way.Alternative);
            // A spell whose effect the bots do not read is worth what its size says.
            var bySize = 1 + CurrentCharacteristics.ManaValue(card) * 0.2;
            if (definition?.Effect is not { } effect)
            {
                worth = bySize;
                return true;
            }

            if (effect is EffectDef.Modal modal)
            {
                worth = ModeJudge.ForecastWorth(view, view.Self, card, definition, modal, holds: null,
                    way.Alternative, way.Additional, fixedX: 0, free: true);
                return true;
            }

            var specs = new Seq<TargetSpec>(definition.TargetRequests.Select(request => request.Spec));
            var chooser = new TargetChooser(view.Self, card, SourceIsSpell: true, X: 0);
            var pools = specs.Select(spec => (IReadOnlyList<object>)TargetEvaluator.Candidates(spec, view, chooser).ToList()).ToList();
            var read = new ModeJudge.View(view, view.Self, specs, pools, false);
            worth = effect.ModeWorth(read);
            if (worth == read.Unread) worth = bySize;
            return true;
        });
        return worth;
    }

    // Both halves of a split card before one; an adventure, which leaves the creature to cast later (CR 716.3d), before the
    // creature; then the larger spell.
    private static (int, int) Rank(CastOption way) =>
        (way.Kind == CastOptions.FuseKind ? 3 : way.Kind == CastOptions.AdventureKind ? 2 : way.HasOptionalPrice ? 1 : 0,
            way.ManaCost.CheapestTotal);

    // The way judged as the spell it would announce: the card read as that face, with that face's definition.
    private static bool Worth(GameContext game, CastOption way, Func<GameContext, ICard, bool> wouldCast) =>
        As(game, way.Card, way.Alternative, way.BackFace == true, way.Additional,
            view => WorthKicking(view, way.Card, way.Additional)
                && !KickerMarginalValue.CostsMoreThanItAdds(view, way.Card, way.Additional)
                && (!way.HasOptionalPrice || PaidModeChoice.Worth(view, way.Card, way.Alternative, way.Additional,
                    view.SpellDefinitions?.Invoke(way.Card, view.Self)))
                && wouldCast(view, way.Card));
}
