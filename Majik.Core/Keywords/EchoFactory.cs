using System;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>
/// CR 702.30 — <b>Echo {cost}</b>. A keyword that represents a triggered
/// ability:
///
/// <para>CR 702.30a — "Echo [cost]" means "At the beginning of your upkeep, if
/// this permanent came under your control since the beginning of your most
/// recent upkeep, sacrifice it unless you pay [cost]."</para>
///
/// <para>This is the "one-shot, lifts-on-the-first-upkeep" sibling of the
/// recurring upkeep pay-or-consequence family (Stasis / Kataki / the pact
/// cycle): it rides the exact same
/// <see cref="Majik.Core.Primitives.UpkeepPayUnlessConsequence"/> resolution
/// primitive (CR 117.1 — "sacrifice unless you pay"), and adds one gating flag
/// on top: the trigger fires only once — at the FIRST upkeep after the
/// permanent entered / changed control — then never again. Cumulative Upkeep
/// (CR 702.24) is the recurring, age-counter-scaling variant of the same seam;
/// Echo is the single-shot variant.</para>
///
/// <para>The "came under your control since your last upkeep" gate (CR 702.30a)
/// is modelled by the object the ability last resolved for, instead of a new
/// per-game upkeep ledger: the permanent that left and returned is a new object
/// (CR 400.7) and owes echo again; one that paid and stayed does not. A change
/// of control does not yet re-arm it.</para>
///
/// <para>The consequence verb is a raw Battlefield → Graveyard sacrifice
/// (CR 701.16), the same shape Stasis / Kataki use for "sacrifice this unless
/// you pay". The legacy / shape-only sync <c>Execute()</c> path preserves the
/// deterministic "pay if able, else sacrifice" posture; the live engine prompts
/// the controller's agent "Pay [echo cost]?" (CR 117.1).</para>
/// </summary>
public static class EchoFactory
{
    /// <summary>
    /// Build the Echo triggered ability for <paramref name="source"/> with the
    /// given <paramref name="echoCost"/> (e.g. "{1}{R}" for Mogg War Marshal).
    /// The ability fires at the controller's upkeep, is gated by an
    /// intervening "if" (this object has not owed echo yet, CR 603.4), and
    /// at resolution pays the echo cost or sacrifices the permanent.
    /// </summary>
    public static TriggeredAbility Build(Permanent source, ManaCost echoCost)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(echoCost);

        var controller = source.Controller ?? source.Owner
            ?? throw new InvalidOperationException(
                "Echo source must have a controller or owner.");

        // CR 702.30a: "came under your control since the beginning of your most recent upkeep".
        // Kept by the object it was spent for (CR 400.7): the permanent that left and returned came under control anew.
        ObjectRef? spentFor = null;

        // CR 117.1 / CR 701.21a — "sacrifice it unless you pay [cost]." Rides the
        // shared upkeep pay-or-consequence primitive, built per resolution:
        // "you" (the payer and sacrificer) is the resolving ability's
        // controller (CR 603.3a, #4225), who sacrifices it only while they
        // control it, to its owner's graveyard. Afterwards the object is
        // noted — paid or sacrificed, echo never fires again for this
        // object (CR 702.30a — it only fires on the FIRST qualifying upkeep).
        var description = $"Echo {echoCost}: at upkeep, sacrifice unless you pay the echo cost";
        var effect = new Effect(description, async ctx =>
        {
            var you = ctx.You(source);
            var about = ctx.SourceObject;
            await Majik.Core.Primitives.UpkeepPayUnlessConsequence.Build(
                description,
                you,
                echoCost,
                consequence: async (rc, payer) => await Majik.Core.Primitives.Fx.SacrificeIfYouControlAsync(
                    rc, source, payer).ConfigureAwait(false),
                promptText: $"Pay the echo cost {echoCost} to keep {source.Name}?",
                // CR 400.7: a permanent that left in response is not this one; nothing is at stake and nothing is
                // asked, so the object the card is now is neither paid for nor sacrificed.
                guard: () => !ctx.SourceHasLeft(source),
                ifUnpaid: Majik.Core.Players.Agents.UnpaidConsequence.SacrificePermanent,
                atStake: source).ExecuteAsync(ctx).ConfigureAwait(false);
            spentFor = about ?? source.Ref;
        });

        return new TriggeredAbility(
            source: source,
            controller: controller,
            condition: Triggers.OnStepBegin(controller, StepStateType.Upkeep),
            effects: new IEffect[] { effect },
            // CR 603.4: the first upkeep of this object only. A firing whose permanent left still resolves (CR 113.7a).
            interveningIfFor: firing => (firing.SourceObject ?? source.Ref) != spentFor,
            activeZones: new[] { ZoneType.Battlefield }) { KeywordName = "Echo" };
    }
}
