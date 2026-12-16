using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>Bloodmad Vampire's combat-damage frame (CR 510.2, 603.2). Madness is intrinsic through
/// <see cref="Majik.Core.Keywords.MadnessCatalog"/> (CR 702.35).</summary>
[CardName("Bloodmad Vampire")]
public static class BloodmadVampireFactory
{
    public const string CardName = "Bloodmad Vampire";
    public const int CountersPerHit = 1;

    private static readonly CardData.Definitions.CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("bloodmad-vampire");

    private static readonly TriggeredAbilityDef Growth = new(
        new TriggerDef.CombatDamageSelf(TriggerPlayer.APlayer, "this creature"),
        new EffectDef.PutCounters(new Affected.ThisObject("it"), CounterType.PlusOnePlusOne, CountersPerHit));

    public static Creature Create(Player owner) => Create(owner, triggers: null);

    /// <summary>The trigger is attached to the card and registered with the supplied manager, if any.
    /// Detached callers can supply their own replacement bus for the counter placement.</summary>
    public static Creature Create(Player owner, TriggerManager? triggers, ReplacementBus? replacements = null)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);

        var trigger = Growth.Build(card, owner, restored: null, replacements: replacements);
        card.AddAbility(trigger);
        triggers?.RegisterTriggeredAbility(trigger);
        return card;
    }
}
