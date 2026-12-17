using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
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

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);
        card.AddAbility(Growth.Build(card, owner));
        return card;
    }
}
