using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Vivien Reid (Core Set 2019, {3}{G}{G}).
///
/// Legendary Planeswalker — Vivien. Starting loyalty 5.
/// Oracle text (Scryfall, verified):
///   "+1: Look at the top four cards of your library. You may reveal a
///        creature or land card from among them and put it into your hand.
///        Put the rest on the bottom of your library in a random order.
///    −3: Destroy target artifact, enchantment, or creature with flying.
///    −8: You get an emblem with 'Creatures you control get +2/+2 and have
///         vigilance, trample, and indestructible.'"
///
/// The base shape (name, Legendary Planeswalker — Vivien, {3}{G}{G}, loyalty
/// 5) is materialised from the embedded JSON definition
/// (<c>vivien-reid.json</c>) via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
/// <see cref="CardDefinitionFactory.Build"/>. The three loyalty abilities are
/// layered on here — the JSON <c>AbilityDefinition</c> schema doesn't express
/// loyalty abilities, library digs, destroy clauses, or emblems, so they live
/// in the factory (same posture as <see cref="ChandraTorchOfDefianceFactory"/>
/// / <see cref="LilianaTheLastHopeFactory"/> / <see cref="KaitoBaneOfNightmaresFactory"/>).
/// </summary>
[CardName("Vivien Reid")]
public static class VivienReidFactory
{
    public const string CardName = "Vivien Reid";
    public const string Slug = "vivien-reid";
    public const int StartingLoyalty = 5;
    public const int Plus1Loyalty = +1;
    public const int Minus3Loyalty = -3;
    public const int Minus8Loyalty = -8;
    /// <summary>CR 701.15 — the +1 looks at the top four cards.</summary>
    public const int DigCount = 4;

    /// <summary>
    /// Construct Vivien with no resolvers / triggers wired — the +1 still digs
    /// four (deterministic first-eligible pick into hand, rest re-bottomed),
    /// the −3 no-ops (no target resolver), and the −8 mints a structural-only
    /// emblem. Loyalty changes still apply. Suitable for shape / dispatcher
    /// tests. This is the overload <see cref="NamedCardFactory"/> dispatches to.
    /// </summary>
    public static Planeswalker Create(Player owner) =>
        Create(owner, targetResolver: null, triggers: null);

    /// <summary>
    /// Construct Vivien Reid.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="targetResolver">Returns candidate permanents for the −3
    /// "destroy target artifact, enchantment, or creature with flying" clause.
    /// v1 destroys the first legal candidate. May be null — the clause no-ops.
    /// </param>
    /// <param name="triggers">Reserved for parity with sibling planeswalker
    /// factories whose emblems carry triggered abilities; Vivien's −8 emblem is
    /// a static anthem (no trigger), so this is currently unused. May be null.
    /// </param>
    public static Planeswalker Create(
        Player owner,
        Func<IReadOnlyList<Permanent>>? targetResolver,
        TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _ = triggers; // reserved for parity with sibling PW factories

        // Base shape from the embedded JSON definition (name, Legendary
        // Planeswalker — Vivien, {3}{G}{G}, loyalty 5). The JSON carries no
        // abilities — the three loyalty abilities are layered on below.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var vivien = (Planeswalker)CardDefinitionFactory.Build(definition, owner);
        Permanent source = vivien;

        // -- +1: Look at the top four cards of your library. You may reveal a
        //    creature or land card from among them and put it into your hand.
        //    Put the rest on the bottom of your library in a random order. ----
        // CR 606 (loyalty) + CR 701.15 (reveal-and-choose) + CR 121.2 (top-N
        // underflow). Routed through the shared RevealAndChoose primitive: it
        // prompts the registered agent (deterministic first-eligible when none
        // is wired), puts the pick into hand, and re-bottoms the rest. "You
        // may" ⇒ empty eligible / decline is a legal no-op (CR 608.2d). The
        // printed "in a random order" re-bottom is order-preserving here (see
        // class xmldoc) — library order is hidden, so it's cosmetic.
        vivien.AddAbility(new LoyaltyAbility(vivien, Plus1Loyalty, async rc =>
        {
            var controller = rc.You(source);
            await RevealAndChoose.LookRevealAndTakeAsync(rc, controller, DigCount,
                static c => CurrentCharacteristics.HasType(c, CardType.Creature) || CurrentCharacteristics.HasType(c, CardType.Land),
                "Creature or land to put into your hand", CardName).ConfigureAwait(false);
        }));

        // -- −3: Destroy target artifact, enchantment, or creature with
        //    flying. ----------------------------------------------------------
        // CR 606 (loyalty) + CR 701.7 (destroy). v1 destroys the first legal
        // candidate from the resolver — an artifact, an enchantment, or a
        // creature with the Flying keyword (CR 702.9). MoveToGraveyard with
        // ZoneMoveReason.Destroy respects indestructible (CR 702.12b) and
        // regeneration (CR 701.15c).
        // #3919 — the target is chosen as the ability is activated (CR
        // 602.2b); the resolver is the legacy direct-activation fallback.
        vivien.AddAbility(TargetedLoyalty.CreateAsync(vivien, Minus3Loyalty,
            LoyaltyTarget.Permanent("Destroy target artifact, enchantment, or creature with flying", BotIntent.Removal,
                (p, _) => IsDestroyTarget(p)),
            (rc, targets) => targets.Count == 0 ? ValueTask.CompletedTask
                : OracleSpellBinder.MoveToGraveyardAsync((Permanent)targets[0], ZoneMoveReason.Destroy, rc),
            legacyTargets: () => targetResolver?.Invoke()));

        // -- −8: You get an emblem with "Creatures you control get +2/+2 and
        //    have vigilance, trample, and indestructible." -------------------
        // CR 606 (loyalty) + CR 114 (emblem). Structural emblem — the anthem
        // layer is the deferred surface (see class xmldoc; matches the Kaito /
        // Liliana / Wrenn emblem posture).
        vivien.AddAbility(new LoyaltyAbility(vivien, Minus8Loyalty, ctx =>
        {
            var controller = ctx.You(source);
            var emblem = new Emblem(
                controller: controller,
                sourceName:
                    $"{CardName} — \"Creatures you control get +2/+2 and have " +
                    "vigilance, trample, and indestructible\" emblem",
                abilities: Array.Empty<IAbility>());
            controller.AddEmblem(emblem);
            ResolvingGame.Effects(ctx, null)?.Register(
                PtEffects.EmblemAnthem(controller, matchingSubtype: null, 2, 2, ["Vigilance", "Trample", "Indestructible"]));
        }));

        return vivien;
    }

    /// <summary>
    /// CR 701.7 — legal −3 destroy target: any artifact, any enchantment, or a
    /// creature with the Flying keyword (CR 702.9). Flying is read off the
    /// permanent's <see cref="KeywordAbility"/> markers (the same marker
    /// <see cref="Majik.Core.Targeting.TargetLegality"/> scans for).
    /// </summary>
    private static bool IsDestroyTarget(Permanent p)
    {
        if (CurrentCharacteristics.HasType(p, CardType.Artifact)) return true;
        if (CurrentCharacteristics.HasType(p, CardType.Enchantment)) return true;
        if (CurrentCharacteristics.HasType(p, CardType.Creature) && Majik.Core.Combat.CombatAbilities.HasFlying(p)) return true;
        return false;
    }

}
