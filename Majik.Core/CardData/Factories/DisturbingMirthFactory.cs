using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>The printed entry payment and the manifest-dread trigger when this enchantment is sacrificed (CR 603.6, 603.10a).</summary>
[CardName("Disturbing Mirth")]
public static class DisturbingMirthFactory
{
    public const string CardName = "Disturbing Mirth";
    public const string Slug = "disturbing-mirth";
    public const int DrawCount = 2;
    private static readonly Lazy<TriggeredAbilityDef> Entry = TriggeredLineFamily.PrintedFrame(CardName, 1);

    /// <summary>
    /// Construct Disturbing Mirth with no live wiring. The two triggers are
    /// attached for shape observability but not registered with any
    /// <see cref="TriggerManager"/>. This is the overload
    /// <see cref="NamedCardFactory"/> dispatches to.
    /// </summary>
    public static Enchantment Create(Player owner) =>
        Create(owner, triggers: null, zones: null);

    /// <summary>
    /// Construct Disturbing Mirth with optional runtime services.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="triggers">When supplied, both triggers register so the
    /// matching event lands the ability on the stack automatically
    /// (CR 603.3).</param>
    /// <param name="zones">When supplied, manifest dread routes its zone moves
    /// through <see cref="ZoneService"/> so ETB / LTB triggers fire; otherwise
    /// raw-zone moves are used.</param>
    public static Enchantment Create(
        Player owner,
        TriggerManager? triggers,
        ZoneService? zones)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Enchantment,
        // {B}{R}). The JSON carries no abilities — both triggers layer on here.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Enchantment)CardDefinitionFactory.Build(definition, owner, replacements: null);
        Permanent abilitySource = card;

        card.SetController(owner);

        var etbTrigger = Entry.Value.Build(card, owner);
        card.AddAbility(etbTrigger);
        triggers?.RegisterTriggeredAbility(etbTrigger);

        // ----------------------------------------------------------------
        // Self-sacrifice trigger — CR 603.6b / CR 701.16 / CR 701.59.
        //   "When you sacrifice this enchantment, manifest dread."
        // Fires on the dedicated PermanentSacrificedEvent whose
        // SacrificedCard IS this card (reference identity — the self scope;
        // "you sacrifice" coincides with "this is sacrificed" because the
        // sacrificing player is always this card's controller, CR 701.16a).
        // Disturbing Mirth has no sacrifice ability of its own, so this fires
        // only when some OTHER effect sacrifices it (an edict, an aristocrat
        // outlet, etc.). Match the sacrifice before the permanent leaves (CR 603.10a).
        // ----------------------------------------------------------------
        var capturedZones = zones;
        var manifestDreadEffect = Effect.WithContext(
            $"{CardName}: manifest dread (CR 701.59)",
            rc => ManifestDreadEffect.Resolve(
                rc.You(abilitySource), // CR 109.5, 603.3a: not the graveyard card's own controller
                capturedZones));

        var selfSacCondition = Triggers.OnSacrifice(
            (e, _) => ReferenceEquals(e.SacrificedCard, abilitySource));

        var selfSacTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: selfSacCondition,
            effects: new IEffect[] { manifestDreadEffect },
            activeZones: [ZoneType.Battlefield]);

        card.AddAbility(selfSacTrigger);
        triggers?.RegisterTriggeredAbility(selfSacTrigger);

        return card;
    }
}
