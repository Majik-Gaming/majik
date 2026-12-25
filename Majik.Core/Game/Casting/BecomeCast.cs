using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

using Majik.Core.Game.Proposals;

namespace Majik.Core.Game.Casting;

/// <summary>
/// CR 601.2i — the spell becomes cast: what modifies it as it is cast is put on
/// it, it is on the stack, and what triggers on casting or targeting triggers.
/// The cast commits here after a last check of any offered exile object.
/// </summary>
internal sealed class BecomeCast : ICastStage
{
    public string Rule => "601.2i";

    /// <summary>The dry run: a paid spell is cast; nothing refuses it.</summary>
    public DryStep<CastProposal> DryRun(CastProposal proposal, CastDryContext context) => proposal;

    public Task<CastProposal> RunAsync(CastProposal proposal, CastStageContext context, CancellationToken ct)
    {
        context.Checkpoint.RequireOfferedExile();
        var (card, caster, definition, alternative) =
            (proposal.Card, proposal.Caster, proposal.Definition, proposal.Alternative);
        var additional = proposal.Additional;
        var targets = proposal.Targets;

        // The zone change of a card cast from elsewhere than the hand (ProposeTheSpell).
        if (proposal.From == ZoneType.Library)
        {
            context.Zones.CommitLibraryCast(card, caster);
        }
        else if (proposal.From != ZoneType.Hand)
        {
            context.Zones.MoveCard(card, card.Zone, ZoneType.Stack, controller: caster);
        }

        if (alternative is FaceDownCastCost) card.SetController(caster);

        var spell = new Spells.Spell(card, caster)
        {
            ChosenX = proposal.X,
            DamageDivisionSlot = definition.DamageDivision?.TargetSlotIndex,
            ChosenDamageDivision = proposal.Division,
            PaidObjects = proposal.PaidObjects,
        };
        // Fuse uses the mode selector internally to track the spell's halves.
        if (alternative is not SplitCardCastCost { Fused: true })
            spell.ModalPlay = ModalResolutionTrace.Capture(card, caster, definition.Modes.Count, proposal.Modes);
        // CR 601.2a — the spell keeps the id it was shown under while being cast.
        var inProgress = context.Stack.FindCast(card);
        if (inProgress is not null)
        {
            spell.Id = inProgress.Id;
            spell.CastReveal = inProgress.Reveal;
        }

        if (definition.TargetRequests.Count > 0)
            spell.RetargetRequests = SpellProgram.RequestsByPosition(definition, proposal.Modes);

        spell.Program = SpellProgram.Capture(proposal);
        spell.SetCastTargets(targets, SpellProgram.BuildEffects(definition, proposal.Modes, proposal.Plan,
            context.Game.AllPlayers, additional, alternative));

        // CR 702.33 / 702.32a — a multikicker paid zero times leaves the spell un-kicked.
        var kicked = additional.OfType<KickerAdditionalCost>().Any()
            || additional.OfType<MultikickerAdditionalCost>().Any(m => m.Times > 0);
        StampSpellAndCardSentinels(
            spell, card, caster, alternative, proposal.Spent, kicked, proposal.GiftRecipient, proposal.From);
        // CR 702.27a — buyback paid: to hand as it resolves (SpellStackExit).
        spell.ReturnToHandOnResolution = additional.OfType<BuybackAdditionalCost>().Any();

        // CR 903.8 — a cast from the command zone counts once the spell is cast,
        // whether or not it then resolves. A reversed proposal never gets here.
        if (proposal.From == ZoneType.Command) caster.Game?.Commanders.NoteCastFromCommandZone(card, caster);

        // CR 106.6, 601.2i. Nontriggered effects of the units paid apply to this spell before its cast is announced.
        if (!proposal.CastRiders.IsDefaultOrEmpty)
            foreach (var rider in proposal.CastRiders) rider.ApplyAsCast(spell);
        if (proposal.LibraryHasteGranted && card is Permanent creature && caster.Game?.Services.Effects is { } effects)
            Definitions.EffectDef.GrantKeywords.GrantToCommittedSpell(effects, creature, "Haste");

        // CR 601.2i, 604.1 — what the caster's static abilities give this spell as it is cast, read now: the costs are
        // paid, so a source sacrificed to pay them gives nothing, and nothing the spell's own triggers do can change it.
        var granted = Majik.Core.Rules.CastKeywordGrants.AsCast(spell, caster, proposal.From, context.Game.AllPlayers);

        SpellCopier.RetainFaces(spell);

        // Hand over from the in-progress entry to the stack object (same id)
        // with nothing published in between.
        context.Stack.EndCast(card);
        // CR 601.2i — commit the cast and the target announcement made at CR 601.2c.
        var cast = new SpellCastEvent(spell, inProgress?.AnnouncedManaValue);
        Majik.Core.Stack.OntoTheStack.Put(context.Stack, spell, context.Events, cast,
            proposal.Targeting, context.LibraryTopSight);
        // CR 603.2, 702.85c — one trigger for each instance given, beside the ones the spell's own text has.
        if (granted.Count > 0) caster.Game?.Services.Triggers.PublishCastKeywords(cast, granted);

        // CR 700.14, 603.3: a completed cast publishes the firings its mana
        // payment matched, even if the source left in the rest of the payment.
        if (proposal.SpendTriggers is { } spending)
            caster.Game?.Services.Triggers.PublishSpellManaPayment(spending);

        // CR 106.6a, 603.7a — what the mana spent says to do once the spell is cast: one trigger for each unit, put on
        // the stack above the spell the next time a player would receive priority (CR 603.3b).
        if (!proposal.CastRiders.IsDefaultOrEmpty && caster.Game?.Services.Triggers is { } triggers)
            foreach (var rider in proposal.CastRiders)
                if (rider.CastTrigger(spell) is { } delayed) triggers.EnqueuePending(delayed);

        if (card is Card concrete) concrete.ClearPendingCastTargets();

        // CR 601.3 — the per-turn ledgers of what has been cast.
        Majik.Core.Rules.CastingRestrictions.ConsumeAdditionalSpellAllowance(caster);
        Majik.Core.Rules.CastingRestrictions.RecordSpellCast(caster);
        if (!CurrentTypes.HasType(card, Cards.Types.CardType.Artifact))
        {
            Majik.Core.Rules.CastingRestrictions.RecordNonartifactSpellCast(caster);
        }

        return Task.FromResult(proposal with { Spell = spell });
    }

    /// <summary>CR 608.2 / 715.3d / 118 / 702.138b / 702.62d / 702.33b /
    /// 702.115 / 701.6a / 701.59 / 113.5 / 601.2 — stamp every per-cast
    /// sentinel on the resolving spell + (mirrored) on the underlying Card so
    /// stack-side and battlefield-side gates can read the same truth without
    /// the spell handle.</summary>
    private static void StampSpellAndCardSentinels(
        Spells.Spell spell,
        ICard card,
        Player caster,
        IAlternativeCost? alternativeCost,
        Majik.Core.Mana.ManaSpent spent,
        bool hasKickerPayment,
        Player? giftRecipient,
        ZoneType sourceZoneAtCast)
    {
        // CR 608.2 / CR 715.3d — alt-cost post-resolution zone override.
        if (alternativeCost?.PostResolutionZone is { } overrideZone)
        {
            spell.PostResolutionZoneOverride = overrideZone;
        }

        // CR 601.2h - the mana the payment spent, on the spell and
        // mirrored onto the card so the permanent the spell becomes keeps it
        // (CR 400.7d). "No mana was spent" (Roiling Vortex, Eidolon) is this
        // being empty; "{N} or more mana was spent" (Prompto Argentum, the Opus
        // cards) reads its total. Life paid for Phyrexian mana, convoke and
        // delve are no mana (CR 107.4f, 702.51, 702.66).
        spell.ManaSpent = spent;
        spell.WasFreeCast = spent.IsEmpty;
        // CR 700.14 — the caster's tally of mana spent on spells, before the cast is announced.
        caster.RecordManaSpentOnSpell(spent);
        if (card is Card concreteForSpent) concreteForSpent.SetManaSpent(spent);

        // CR 702.34a / 702.133a — flashback (and jump-start, which casts with a
        // FlashbackAlternativeCost) exiles the card on any exit from the stack;
        // so does harmonize (CR 702.180a).
        if (alternativeCost?.PermissionCost is FlashbackAlternativeCost or HarmonizeAlternativeCost)
        {
            spell.ExileWhenLeavesStack = true;
        }

        // CR 702.138b — Escape sentinel (Uro's "sacrifice unless escaped").
        if (alternativeCost?.PermissionCost is EscapeAlternativeCost)
        {
            spell.WasCastForEscape = true;
            if (card is Card concreteForEscape)
            {
                concreteForEscape.SetWasCastForEscape(true);
            }
        }

        // CR 702.62d / 702.62g — suspend cast sentinel.
        if (alternativeCost is CastFromExileAlternativeCost { IsSuspendCast: true })
        {
            spell.WasCastFromSuspend = true;
            if (card is Card concreteForSuspend)
            {
                concreteForSuspend.SetWasCastFromSuspend(true);
            }
        }

        // CR 702.33b / 702.32c — kicked posture mirror onto the resolving
        // spell. The kick count was already stamped on the underlying card by
        // the (Multi)Kicker cost's Pay; surface it on the spell handle too so a
        // scaling resolution (Everflowing Chalice) can read either reference.
        if (hasKickerPayment)
        {
            spell.WasKicked = true;
            if (card is Card concreteForKickCount && concreteForKickCount.TimesKicked > 0)
            {
                spell.TimesKicked = concreteForKickCount.TimesKicked;
            }
            else
            {
                // Plain Kicker (KickerAdditionalCost) stamps only the boolean;
                // a single kick = 1 (CR 702.33 — kicked at most once).
                spell.TimesKicked = 1;
            }
        }

        // CR 702.115 — Surge posture mirror onto the underlying card so
        // resolve-body branches (Reckless Bushwhacker) can read it even before
        // SurgeAlternativeCost.OnResolved fires.
        if (alternativeCost is SurgeAlternativeCost
            && card is Card concreteForSurge)
        {
            concreteForSurge.SetWasCastForSurge(true);
        }

        // CR 701.6a / 106.4 — pay-time uncounterable rider (Boseiju, Who
        // Shelters All: "If that mana is spent on an instant or sorcery spell,
        // that spell can't be countered."). The mana ability's provenance
        // reaction stamped PendingCastUncounterable on the card when one of its
        // {C} units paid a pip on this (instant/sorcery) spell during the
        // CR 601.2h mana payment, which ran just before this spell object was
        // constructed. Copy the stamp onto the spell, then clear it so a later
        // non-cast battlefield entry (blink, copy) never reuses it.
        if (!spell.CannotBeCountered
            && card is Card concreteForUncounterable
            && concreteForUncounterable.PendingCastUncounterable)
        {
            spell.CannotBeCountered = true;
        }
        if (card is Card concreteToClearUncounterable)
        {
            concreteToClearUncounterable.ClearPendingCastUncounterable();
        }

        // CR 701.6a — one-shot "next spell can't be countered" rider from an
        // activated ability (e.g. Mistrise Village's {U}{T} activation). The
        // flag is consumed on the first cast so only that spell benefits.
        // ConsumeNextSpellUncounterableForTurn returns true exactly once per
        // activation and clears the entry; the OR preserves an existing stamp.
        if (Majik.Core.Rules.CastingRestrictions.ConsumeNextSpellUncounterableForTurn(caster))
        {
            spell.CannotBeCountered = true;
        }

        // CR 701.6a — controller-scoped "spells you control can't be countered"
        // static (Destiny Spinner: creature + enchantment spells; the wider
        // can't-be-countered cluster). Scan the caster's battlefield for a live
        // UncounterableControllerStatic marker whose covered type set includes
        // one of this spell's card types. Battlefield gating is enforced here
        // (the marker only counts while its source permanent is on the caster's
        // battlefield, CR 603-style), so an LTB'd source contributes nothing.
        if (!spell.CannotBeCountered
            && CasterControlsUncounterableStaticFor(caster, card))
        {
            spell.CannotBeCountered = true;
        }

        // CR 702.174. A permanent spell's choice is consumed by its eventual entry.
        // Keep the original spell-only delivery path (see IGiftClause).
        if (giftRecipient is not null)
        {
            spell.GiftRecipient = giftRecipient;
            if (card is IGiftClause giftClauseForDelivery) giftClauseForDelivery.DeliverTo(giftRecipient, spell);
        }

        // CR 113.5 / CR 400.7 — persistent "was cast" marker (survives Stack →
        // Battlefield for ETB triggers like The One Ring; cleared by
        // ZoneService on battlefield exit).
        if (card is Card concreteForCast)
        {
            concreteForCast.SetWasCast(true);
        }

        // CR 601.2 / CR 113.5 — strict "cast from hand" sentinel for ETB
        // intervening-if clauses (Bedlam Reveler).
        if (sourceZoneAtCast == ZoneType.Hand)
        {
            spell.WasCastFromHand = true;
            if (card is Card concreteForHandCast)
            {
                concreteForHandCast.SetWasCastFromHand(true);
            }
        }

        // CR 601.2 / CR 113.5 — strict "cast from library" sentinel for
        // ETB intervening-if clauses (Fblthp, the Lost's draw-2 rider).
        if (sourceZoneAtCast == ZoneType.Library)
        {
            spell.WasCastFromLibrary = true;
            if (card is Card concreteForLibraryCast)
            {
                concreteForLibraryCast.SetWasCastFromLibrary(true);
            }
        }

        // CR 601.2 / CR 113.5 — strict "cast from a graveyard" sentinel for
        // graveyard-cast punisher triggers (Ash Zealot's "whenever a player
        // casts a spell from a graveyard"). Flashback / Escape / Disturb and
        // any "you may cast this from your graveyard" permission all move the
        // card Graveyard → Stack, so this single source-zone check covers the
        // whole family. Read off the live spell at cast time (see
        // the publish of SpellCastEvent above), so no Card mirror is
        // needed — unlike the hand/library sentinels there is no
        // battlefield-side ETB consumer.
        if (sourceZoneAtCast == ZoneType.Graveyard)
        {
            spell.WasCastFromGraveyard = true;
        }
        // #3929 — and on the card, for "if you cast it from your graveyard"
        // enters triggers (Prized Amalgam): every cast restamps it.
        if (card is Card concreteForGraveyardCast)
        {
            concreteForGraveyardCast.SetWasCastFromGraveyard(sourceZoneAtCast == ZoneType.Graveyard);
        }
    }

    /// <summary>
    /// CR 701.6a — does <paramref name="caster"/> control a live
    /// <see cref="UncounterableControllerStatic"/> marker that covers one of
    /// the cast card's types? The marker is battlefield-gated: only permanents
    /// currently in the caster's Battlefield zone contribute, so a source that
    /// has since left the battlefield grants nothing.
    /// </summary>
    private static bool CasterControlsUncounterableStaticFor(Player caster, ICard card)
    {
        var spellTypes = CurrentTypes.Types(card);
        foreach (var permanent in caster.Zones.Battlefield.GetCards())
        {
            foreach (var marker in permanent.Abilities.OfType<UncounterableControllerStatic>())
            {
                if (marker.Covers(spellTypes))
                {
                    return true;
                }
            }
        }
        return false;
    }
}
