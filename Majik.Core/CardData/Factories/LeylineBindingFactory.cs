using Majik.Core.CardText.Families;
using CostModifierDef = Majik.Core.Definitions.CostModifierDef;
using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Leyline Binding (Dominaria United, {5}{W}).
///
/// Enchantment. Oracle text (verified against the embedded seed):
///   "Flash
///    Domain — This spell costs {1} less to cast for each basic land type
///    among lands you control.
///    When this enchantment enters, exile target nonland permanent an
///    opponent controls until this enchantment leaves the battlefield."
///
/// The embedded definition supplies the same exile ability as Banishing Light.
///
/// ## Implemented (v1)
/// - <b>Enchantment {5}{W}</b>. Base shape (name / Enchantment / cost)
///   materialised from the embedded JSON definition via
///   <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
///   <see cref="CardDefinitionFactory.Build"/> — same posture as
///   <see cref="CastOutFactory"/> / <see cref="DetentionSphereFactory"/>.
/// - <b>Flash</b> (CR 702.8) — <see cref="KeywordAbility"/> marker; the
///   spell-casting rules consult the marker to allow casting at instant
///   speed.
/// - <b>Domain reduction (CR 207.2c, 601.2f)</b>: {1} less for each distinct basic land type among lands you control.
/// The enters ability exiles its target until this permanent leaves. The card returns
/// immediately under its owner's control (CR 610.3, 610.3c).
/// </summary>
[CardName("Leyline Binding")]
public static class LeylineBindingFactory
{
    private static readonly CostModifierDef Reduction = CostModifierFamily.ReadPrinted(2,
        "Domain — This spell costs {1} less to cast for each basic land type among lands you control.");

    public const string CardName = "Leyline Binding";
    public const string PrintedManaCost = "{5}{W}";
    public const string Slug = "leyline-binding";

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource(Slug);

    /// <summary>
    /// Build Leyline Binding with flash, domain cost reduction and its enters ability.
    /// </summary>
    public static Enchantment Create(Player owner) =>
        Create(owner, triggers: null);

    /// <summary>
    /// Register the enters ability with <paramref name="triggers"/> when supplied.
    /// </summary>
    public static Enchantment Create(Player owner, TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var built = CardDefinitionFactory.Build(Definition, owner);
        if (built is not Enchantment card)
        {
            throw new InvalidOperationException(
                $"Expected '{CardName}' to materialise as an Enchantment but got "
                + $"'{built.GetType().Name}'.");
        }
        card.SetOwner(owner);
        card.SetController(owner);

        // CR 702.8 — Flash. Allows casting at instant speed.
        card.AddAbility(new KeywordAbility("Flash", card, owner));

        CostModifierFamily.Materialize(card, Reduction);

        // Register the enters ability built from the card definition.
        if (triggers != null)
        {
            foreach (var ability in card.Abilities.OfType<ITriggeredAbility>())
            {
                triggers.RegisterTriggeredAbility(ability);
            }
        }

        return card;
    }
}
