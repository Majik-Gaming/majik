using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 702.85a, 113.7a. Delirium is checked when this spell is cast, before queueing its cascade.</summary>
[CardName("Bloodbraid Marauder")]
public static class BloodbraidMarauderFactory
{
    public const string CardName = "Bloodbraid Marauder";

    /// <summary>JSON slug for the embedded base-shape definition.</summary>
    public const string Slug = "bloodbraid-marauder";

    /// <summary>Cascade source mana value — Bloodbraid Marauder is MV 2 ({1}{R}).</summary>
    public const int CascadeSourceManaValue = 2;

    /// <summary>
    /// Single-arg dispatcher path (used by <see cref="NamedCardFactory"/>).
    /// Attaches the intrinsic block restriction and the cascade trigger. The full build wires cascade resolution.
    /// </summary>
    public static Creature Create(Player owner) =>
        Create(owner, effects: null, triggers: null);

    /// <summary>
    /// Construct with a <see cref="ContinuousEffectsService"/> for the
    /// can't-block rider (CR 509.1c) but no live trigger wiring.
    /// </summary>
    public static Creature Create(Player owner, ContinuousEffectsService? effects) =>
        Create(owner, effects, triggers: null);

    /// <summary>
    /// Fully-wired construction.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="effects">The calling card builder’s effects service.</param>
    /// <param name="triggers">TriggerManager to register the cascade trigger
    /// against. May be null — the trigger is still attached to the card
    /// shape.</param>
    public static Creature Create(
        Player owner,
        ContinuousEffectsService? effects,
        TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape (name / Creature / Human Berserker / {1}{R} / 3/1) from
        // the embedded JSON.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var built = CardDefinitionFactory.Build(definition, owner);
        if (built is not Creature card)
        {
            throw new InvalidOperationException(
                $"Expected '{CardName}' to materialise as a Creature but got "
                + $"'{built.GetType().Name}'.");
        }
        Permanent abilitySource = card;

        card.AddAbility(new KeywordAbility(CombatAbilities.CantBlock, card, owner));

        var cascadeCondition = new EventTriggerCondition<SpellCastEvent>(
            (e, _) => ReferenceEquals(e.Spell.Card, abilitySource)
                && Majik.Core.Rules.CardTypeCount.Distinct(e.Spell.Controller.Zones.Graveyard.CardsView) >= 4);

        var cascadeEffect = new Effect(
            $"{CardName} — Delirium Cascade (CR 702.85 / CR 702.105)",
            rc => CascadeAction.CascadeAsync(rc, rc.Controller, CascadeSourceManaValue));

        var cascadeTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: cascadeCondition,
            effects: new IEffect[] { cascadeEffect },
            activeZones: new[] { ZoneType.Stack }) { KeywordName = CascadeHelper.Keyword };

        card.AddAbility(cascadeTrigger);
        triggers?.RegisterTriggeredAbility(cascadeTrigger);

        return card;
    }
}
