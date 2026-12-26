using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Goblin Charbelcher (Mirrodin, {4}).
///
/// Artifact. Oracle text:
///   "{3}, {T}: Reveal cards from the top of your library until you reveal
///    a land card. Goblin Charbelcher deals damage equal to the number of
///    nonland cards revealed this way to any target. If the revealed land
///    card was a Mountain, Goblin Charbelcher deals double that damage
///    instead. Put the revealed cards on the bottom of your library in any
///    order."
///
/// ## Implemented (v1)
/// - Card identity (Artifact, mana cost {4}).
/// - <b>{3}, {T}: belch</b> wired as a single <see cref="ActivatedAbility"/>
///   with <see cref="ManaCostCost"/>("{3}") + <see cref="AdditionalCost.Tap"/>
///   and a 1..1 "any target" <see cref="TargetRequest"/>. Resolution walks
///   the controller's library from the top, peeling cards into a local
///   reveal list until a LAND card appears (or the library runs dry,
///   CR 608.2b — clean stop). NONLAND cards are counted toward damage; the
///   terminating land is not. Damage = nonland-count × (terminating land is
///   a Mountain ? 2 : 1) routed through <see cref="Fx.DealDamageAny"/> so
///   Player / Creature / Planeswalker targets all funnel through the right
///   damage shape (CR 119.3 / CR 306.7). Then the revealed pile goes on the
///   bottom in the order the controller chooses (CR 401.4).
/// - The terminating land itself is part of the revealed pile (oracle text:
///   "Put the revealed cards on the bottom" — every card seen, including the
///   land trigger, gets bottomed). Mirrors how
///   <see cref="TibaltsTrickeryFactory"/> bottoms its full exile pile.
///
/// ## 2026-06-13 correctness fix (Belcher Phase B)
/// - The reveal-terminator and damage-count were previously INVERTED (revealed
///   until a NONLAND, counted LANDS) — the exact opposite of the printed card.
///   That made a landless / MDFC-front library deal ZERO damage and silently
///   killed the entire Azorius Lotus Belcher combo. Corrected to the real
///   oracle: reveal-until-LAND, damage = NONLAND count. See
///   <c>Majik.Core.Tests/Combo/CharbelcherKillLineTests.cs</c> for the
///   regression.
///
/// ## Deferred (v1 gaps)
/// - <b>Damage-doubling layered shape</b>: the "doubled if all Mountains"
///   clause is a one-shot at resolution (CR 700.2), not a continuous
///   damage-double replacement (CR 614 — Furnace of Rath shape). The
///   Charbelcher text is genuinely one-shot so no layer plumbing is
///   needed.
/// - <b>Activator wiring</b>: target prompts come through
///   <see cref="ActivatedAbility.ChosenTargets"/> at resolve time —
///   illegal-on-resolution target = no damage (CR 608.2b), but the
///   reveal/bottom still runs because the cost was paid.
/// </summary>
[CardName("Goblin Charbelcher")]
public static class GoblinCharbelcherFactory
{
    public const string CardName = "Goblin Charbelcher";
    public const string PrintedManaCost = "{4}";

    /// <summary>
    /// Construct Goblin Charbelcher owned and controlled by
    /// <paramref name="owner"/>.
    /// </summary>
    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var belcher = new Artifact(CardName, PrintedManaCost);
        Permanent abilitySource = belcher;
        belcher.SetOwner(owner);
        belcher.SetController(owner);

        // ----------------------------------------------------------------
        // {3}, {T}: Reveal cards from the top of your library until you
        // reveal a LAND card. ~ deals damage equal to the number of NONLAND
        // cards revealed this way to any target. If the revealed land card
        // was a Mountain, double that damage instead. Then put the revealed
        // cards on the bottom of your library in any order.
        // ----------------------------------------------------------------
        ActivatedAbility? belchAbility = null;
        var belchEffect = new Effect(
            "Goblin Charbelcher: reveal-until-land + nonland-damage + bottom in any order",
            async rc =>
            {
                object? target = null;
                if (belchAbility != null
                    && belchAbility.ChosenTargets.Count > 0
                    && belchAbility.ChosenTargets[0].Count > 0)
                {
                    target = belchAbility.ChosenTargets[0][0];
                }

                var controller = rc.You(abilitySource);
                await ResolveBelchAsync(rc, controller, target).ConfigureAwait(false);
            });

        belchAbility = new ActivatedAbility(
            source: belcher,
            controller: owner,
            costs: new ICost[]
            {
                new ManaCostCost("{3}"),
                AdditionalCost.Tap(belcher),
            },
            effects: new IEffect[] { belchEffect },
            targetRequests: new[]
            {
                TargetRequest.For(TargetSpec.AnyTarget()),
            });

        belcher.AddAbility(belchAbility);

        return belcher;
    }

    /// <summary>
    /// Resolve Goblin Charbelcher's activated ability against the supplied
    /// <paramref name="target"/> (Player / Creature / Planeswalker; null
    /// or illegal at resolution = damage step is skipped per CR 608.2b).
    /// The reveal and the bottoming always run because the cost was paid.
    /// Exposed for direct invocation by tests / bots without driving the
    /// full activator pipeline.
    /// </summary>
    public static async ValueTask<BelcherResolution> ResolveBelchAsync(ResolutionContext rc, Player controller, object? target)
    {
        ArgumentNullException.ThrowIfNull(controller);

        var (showing, revealed, hits) = RevealAndChoose.RevealUntil(controller, static card => CurrentCharacteristics.HasType(card, CardType.Land), CardName);
        using var shown = showing;
        var nonlandCount = revealed.Count - hits.Count;
        var terminatingLandIsMountain = hits.Count > 0 && CurrentCharacteristics.HasSubtype(hits[0], CardSubtype.Mountain);

        var damage = nonlandCount * (terminatingLandIsMountain ? 2 : 1);

        if (target != null && damage > 0)
        {
            Fx.DealDamageAny(target, damage);
        }

        // CR 401.4 — "in any order": the controller's choice.
        await LibraryBottom.PutInChosenOrderAsync(rc, controller, revealed, shown).ConfigureAwait(false);

        return new BelcherResolution(
            Revealed: revealed,
            NonlandCount: nonlandCount,
            RevealedLandIsMountain: terminatingLandIsMountain,
            Damage: damage);
    }

    /// <summary>
    /// Observation record describing one Goblin Charbelcher activation —
    /// the revealed pile, the nonland tally (= the damage base before the
    /// Mountain doubling), whether the terminating land was a Mountain, and
    /// the final damage figure. Returned by <see cref="ResolveBelchAsync"/> for
    /// tests / bots that want to inspect the resolution without observing it
    /// through the target.
    /// </summary>
    public sealed record BelcherResolution(
        IReadOnlyList<ICard> Revealed,
        int NonlandCount,
        bool RevealedLandIsMountain,
        int Damage);
}
