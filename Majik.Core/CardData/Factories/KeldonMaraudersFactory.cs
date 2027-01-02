using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>Keldon Marauders uses the shared entry-or-leave damage frame (CR 603.6a, 603.10a).
/// The Vanishing upkeep and sacrifice still share a legacy effect (CR 702.63a).</summary>
[CardName("Keldon Marauders")]
public static class KeldonMaraudersFactory
{
    public const string CardName = "Keldon Marauders";
    public const string Slug = "keldon-marauders";
    public const int Power = 3;
    public const int Toughness = 3;
    public const int VanishingCount = 2;
    public const int DamageAmount = 1;

    private static readonly Lazy<TriggeredAbilityDef> Damage = TriggeredLineFamily.PrintedFrame(CardName, 2);

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);
        Permanent abilitySource = card;

        // CR 702.63a, 614.1c: the replacement bound from the reminder text puts counters on as it enters.
        // CR 603.3a: the resolving upkeep ability supplies its controller.
        var upkeepEffect = new Effect(
            $"{CardName}: Vanishing — remove a time counter; sacrifice when last removed",
            rc => PerformUpkeepTickAsync(abilitySource, rc.You(abilitySource), rc));

        var upkeepTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnStepBegin(owner, StepStateType.Upkeep),
            effects: [upkeepEffect],
            activeZones: [ZoneType.Battlefield]) { KeywordName = "Vanishing" };

        card.AddAbility(upkeepTrigger);
        card.AddAbility(Damage.Value.Build(card, owner));
        return card;
    }

    /// <summary>CR 702.63a: remove a time counter and sacrifice the permanent when none remain.</summary>
    public static async ValueTask PerformUpkeepTickAsync(Permanent card, Player owner, ResolutionContext ctx)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(owner);

        if (!card.IsPresentOnBattlefield) return;
        if (card.Counters.Count(CounterType.Time) == 0) return;

        CountersService.Remove(card, CounterType.Time, 1);
        if (card.Counters.Count(CounterType.Time) > 0) return;

        // CR 701.21a: only the permanent's controller can sacrifice it.
        await Fx.SacrificeIfYouControlAsync(card, owner, ctx).ConfigureAwait(false);
    }
}
