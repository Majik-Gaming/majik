using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>Beastbond Outcaster's self-entry draw checks its controller's creatures at entry and on
/// resolution (CR 603.4). Plot remains unproved.</summary>
[CardName(CardName)]
public static class BeastbondOutcasterFactory
{
    public const string CardName = "Beastbond Outcaster";
    public const string Slug = "beastbond-outcaster";
    public const int PowerThreshold = 4;

    private static readonly TriggeredAbilityDef SelfEntry = new(
        new TriggerDef.EntersSelf("this creature"),
        new EffectDef.Draw(new QuantityDef.Fixed(1)))
    {
        If = new ConditionDef.YouControl(ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(PowerThreshold)),
    };

    public static Creature Create(Player owner) => Create(owner, triggers: null);

    public static Creature Create(Player owner, TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);
        var entry = SelfEntry.Build(card, owner);
        card.AddAbility(entry);
        triggers?.RegisterTriggeredAbility(entry);
        return card;
    }
}
