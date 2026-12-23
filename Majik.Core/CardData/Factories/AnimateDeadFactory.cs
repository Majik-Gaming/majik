using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Animate Dead enchants a graveyard card as it enters. Its triggered ability
/// returns that card and changes which object it can enchant (Rule 303.4c).
/// </summary>
[CardName("Animate Dead")]
public static class AnimateDeadFactory
{
    public const string CardName = "Animate Dead";
    public const string PrintedManaCost = "{1}{B}";

    /// <summary>The enchant ability used for casting, entry and continued attachment.</summary>
    public const string OracleText =
        "Enchant creature card in a graveyard.\n" +
        "When Animate Dead enters, if it's on the battlefield, it loses " +
        "\"enchant creature card in a graveyard\" and gains \"enchant " +
        "creature put onto the battlefield with Animate Dead\". Return " +
        "enchanted creature card to the battlefield under your control " +
        "and attach Animate Dead to it.\n" +
        "When Animate Dead leaves the battlefield, that creature's " +
        "controller sacrifices it.\n" +
        "Enchanted creature gets -1/-0.";

    /// <summary>
    /// The card as a game builds it: "Enchanted creature gets -1/-0" (CR 613
    /// Layer 7c) is registered while the Aura is on the battlefield (CR 611.3a).
    /// </summary>
    public static Enchantment Create(CardBuildContext ctx)
    {
        var card = Create(ctx.Owner);
        ctx.ContinuousEffectWhileOnBattlefield(card, static source =>
            PtEffects.AttachedBoost(source, power: -1, toughness: 0));
        return card;
    }

    /// <summary>The printed card with its "enters" and "leaves the battlefield" triggers.</summary>
    public static Enchantment Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Enchantment(
            CardName,
            PrintedManaCost,
            supertypes: null,
            subtypes: new[] { CardSubtype.Aura });
        Permanent abilitySource = card;
        card.SetOwner(owner);
        card.SetController(owner);

        var reanimate = new TriggeredAbility(card, owner, Triggers.OnEnterBattlefieldSelf(card),
            effects: [new Effect("Return enchanted creature card and attach this Aura to it", async rc =>
            {
                var source = rc.Source ?? abilitySource;
                if (!rc.SourceIsStillThatPermanent(source) || source.Enchanted is not Permanent { Zone: ZoneType.Graveyard } host) return;
                await ZoneService.PutOntoBattlefieldAsync(host, rc.You(source), rc, ResolvingGame.Zones(rc, null));
                // CR 303.4c — the Aura now enchants only the creature this ability put onto the battlefield,
                // also when the card could not be returned: it is then on an object it cannot enchant.
                source.LiveState.EnchantOnly = TrackedObject.Of(host);
                if (AuraEnchant.CanEnchant(source, host)) source.AttachAura(host);
            })]);
        card.AddAbility(reanimate);

        // -----------------------------------------------------------------
        // LTB triggered ability — CR 603.6c / CR 603.10c.
        //   "When Animate Dead leaves the battlefield, that creature's
        //    controller sacrifices it."
        // Match any FromZone == Battlefield movement, regardless of
        // destination (CR 603.10c).
        // -----------------------------------------------------------------
        var ltbCondition = Triggers.OnLeavesBattlefield(
            (e, _) => ReferenceEquals(e.Card, abilitySource)
                      && e.FromZone == ZoneType.Battlefield);

        var ltbEffect = new Effect(
            $"{CardName} — sacrifice attached creature on LTB (CR 701.16)",
            async rc => await SacrificeAttachedAsync(rc.SourceView(abilitySource).Status.EnchantOnly?.Current as Permanent, rc).ConfigureAwait(false));

        var ltbAbility = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: ltbCondition,
            effects: new IEffect[] { ltbEffect },
            // CR 603.6d — LTB triggers see the permanent as it last
            // existed on the battlefield. Same shape as Spell Queller's
            // LTB trigger (Spell Queller factory).
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(ltbAbility);

        return card;
    }

    /// <summary>Rule 303.4a. The resolving Aura spell enchants its graveyard target.</summary>
    public static SpellDefinition BuildSpellDefinition(
        Permanent aura, IEnumerable<Player> graveyardSources, ZoneService? zoneService = null) =>
        AuraEnchant.Definition(OracleText)!;

    /// <summary>
    /// LTB sacrifice helper: when Animate Dead leaves the battlefield,
    /// the attached creature's controller sacrifices it (CR 701.16).
    /// v1: send the attached creature to its owner's graveyard via
    /// ZoneService (so dies-triggers / SBAs fire). No-op if no creature
    /// is currently attached or the attached creature already left
    /// (CR 603.10c — LTB sees the aura's last on-battlefield state, but
    /// the attached permanent may have moved before the sac resolves).
    /// </summary>
    private static async ValueTask SacrificeAttachedAsync(Permanent? bearer, ResolutionContext rc)
    {
        if (bearer == null) return;
        if (bearer.Zone != ZoneType.Battlefield) return;

        // "That creature's controller sacrifices it."
        if (bearer.Controller is { } holder)
            await Majik.Core.Primitives.Fx.SacrificeIfYouControlAsync(bearer, holder, rc).ConfigureAwait(false);
    }
}
