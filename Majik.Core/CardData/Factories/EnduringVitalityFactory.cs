using Majik.Core.Targeting;
using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Enduring Vitality (Duskmourn: House of Horror,
/// {1}{G}{G}). Enchantment Creature — Elk Glimmer 3/3. Oracle text (verified
/// against Scryfall):
///   "Vigilance
///    Creatures you control have "{T}: Add one mana of any color."
///    When Enduring Vitality dies, if it was a creature, return it to the
///    battlefield under its owner's control. It's an enchantment. (It's not a
///    creature.)"
///
/// The base shape (name, Creature + Enchantment types, Elk + Glimmer subtypes,
/// {1}{G}{G}, 3/3) is materialised from the embedded JSON definition
/// (<c>enduring-vitality.json</c>) via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
/// <see cref="CardDefinitionFactory.Build"/>. The JSON declares no abilities —
/// the Vigilance marker, the group mana-grant, and the dies → return-as-
/// enchantment trigger are layered on here (same JSON-backed-identity +
/// code-attached-behaviour posture as <see cref="EnduringCuriosityFactory"/>).
///
/// ## Implemented (v1)
///
/// - <b>Vigilance (CR 702.21)</b>: a <see cref="KeywordAbility"/> marker (same
///   marker-keyword posture used for parsed keywords on JSON-backed creatures).
///   The combat-attack path reads this marker so the creature does not tap to
///   attack.
///
/// - <b>"Creatures you control have '{T}: Add one mana of any color.'"
///   (CR 613.1f)</b>: a Layer-6 group ability-grant via
///   <see cref="Majik.Core.Effects.AbilityEffects.PermanentsHave"/>, held while
///   this is on the battlefield — the same machinery Chromatic
///   Lantern uses for "Lands you control have …", differing only in the scope
///   predicate (every Creature this card's controller controls, INCLUDING
///   Enduring Vitality itself, rather than every Land). Each member is granted
///   five fresh single-colour <see cref="ManaAbility"/> instances (CR 605.1a —
///   "any color" = five distinct single-colour mana abilities); membership is not
///   locked (CR 611.3a), and
///   the granted mana abilities surface through
///   <see cref="EffectiveManaAbilities"/> so each creature taps for any colour.
///
/// - <b>Dies → return as an enchantment (CR 603.4, 603.10a, 205.1a, 613.1d)</b>:
///   a <see cref="TriggeredAbility"/> over <see cref="Triggers.OnDiesAsACreature"/>,
///   which reads the type the card had immediately before it left (CR 603.10a). On resolution the card
///   returns under its owner's control and <see cref="TypeEffects.NotACreature"/>
///   is registered on the object it returned as: it ends when that object leaves
///   (CR 400.7), and a death as an enchantment returns nothing.
///
/// ## Deferred (v1 gaps)
///
/// - <b>Real Vigilance combat behaviour</b> is supplied by the combat path
///   reading the Vigilance marker; the factory only attaches the marker.
/// </summary>
[CardName("Enduring Vitality")]
public static class EnduringVitalityFactory
{
    public const string CardName = "Enduring Vitality";
    public const string Slug = "enduring-vitality";

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource(Slug);

    /// <summary>Enduring Vitality as a game builds it. CR 613.1f, 611.3a —
    /// "Creatures you control have …" is held while this is on the battlefield;
    /// the card's zone binds the dies trigger (CR 603.6).</summary>
    public static Creature Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var card = Create(ctx.Owner);
        ctx.ContinuousEffectWhileOnBattlefield(card, static source => AbilityEffects.PermanentsHave(
            source,
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl,
            GrantedAbility.ActivatedSet("{T}: Add one mana of any color.", member => BuildAnyColorMana(member, source))));
        return card;
    }

    /// <summary>The card, its vigilance and its dies trigger, with no game to hold
    /// the grant.</summary>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Creature +
        // Enchantment types, Elk + Glimmer subtypes, {1}{G}{G}, 3/3). The JSON
        // carries no abilities — Vigilance + the group grant + the dies trigger
        // are layered on below.
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        Permanent abilitySource = card;

        // CR 702.21 — Vigilance. Marker keyword read by the combat-attack path.
        card.AddAbility(new KeywordAbility("Vigilance", card, owner));

        // ----------------------------------------------------------------
        // "When Enduring Vitality dies, if it was a creature, return it to the
        //  battlefield under its owner's control. It's an enchantment. (It's
        //  not a creature.)" (CR 603.6c / 700.4 / 701.20 / 205.2 / 613.1d).
        // ----------------------------------------------------------------
        var diesTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnDiesAsACreature(card),
            effects: new IEffect[]
            {
                Majik.Core.Abilities.Effect.WithContext(
                    $"{CardName}: dies — if it was a creature, return it as a (non-creature) enchantment",
                    rc =>
                    {
                        if (rc.SourceIsStillThatCard(abilitySource, ZoneType.Graveyard))
                            ReturnAsEnchantment(abilitySource, ResolvingGame.Zones(rc, null), ResolvingGame.Effects(rc, null));
                    }),
            },
            activeZones: [ZoneType.Battlefield]);
        card.AddAbility(diesTrigger);

        return card;
    }

    /// <summary>
    /// Resolve the dies trigger: if the card was a creature when it died,
    /// return it from the graveyard to the battlefield under its owner's
    /// control as an enchantment. Exposed for direct invocation by tests.
    /// </summary>
    public static void ReturnAsEnchantment(
        Permanent card,
        ZoneService? zoneService,
        ContinuousEffectsService? effects)
    {
        ArgumentNullException.ThrowIfNull(card);

        // CR 608.2 — the card must still be in the graveyard at resolution.
        if (card.Zone != ZoneType.Graveyard) return;

        var owner = card.Owner;
        if (owner == null) return;

        // CR 701.20 — graveyard → battlefield under its owner's control.
        Fx.ReturnFromGraveyardToBattlefield(card, owner, zoneService);
        if (card.Zone != ZoneType.Battlefield) return;

        // CR 205.1a, 613.1d, 611.2a — "It's an enchantment. (It's not a
        // creature.)": an effect on the object it returned as, until it leaves.
        effects?.Register(TypeEffects.NotACreature(card));
    }

    /// <summary>
    /// CR 605.1a — "Add one mana of any color" modelled as five single-colour
    /// <see cref="ManaAbility"/> instances. Each is sourced on the granting
    /// creature <paramref name="member"/> and controlled by Enduring Vitality's
    /// current controller, with the implicit {T} self-tap baked into the cost.
    /// </summary>
    private static IReadOnlyList<IAbility> BuildAnyColorMana(Permanent member, Permanent source)
    {
        var controller = member.Controller ?? source.Controller
            ?? throw new InvalidOperationException(
                "Cannot grant any-colour mana ability: no controller set.");
        return new IAbility[]
        {
            new ManaAbility(member, controller, ManaCost.Parse("W")),
            new ManaAbility(member, controller, ManaCost.Parse("U")),
            new ManaAbility(member, controller, ManaCost.Parse("B")),
            new ManaAbility(member, controller, ManaCost.Parse("R")),
            new ManaAbility(member, controller, ManaCost.Parse("G")),
        };
    }
}
