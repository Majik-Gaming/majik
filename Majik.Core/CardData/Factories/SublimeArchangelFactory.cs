using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

[CardName("Sublime Archangel")]
public static class SublimeArchangelFactory
{
    public const string CardName = "Sublime Archangel";
    public const string PrintedManaCost = "{2}{W}{W}";
    public const int Power = 4;
    public const int Toughness = 3;

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("sublime-archangel");

    public static Creature Create(Player owner)
    {
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.AddAbility(new KeywordAbility("Exalted", card, owner));
        card.AddAbility(Exalted.Build(card, owner));
        return card;
    }

    public static Creature Create(CardBuildContext context)
    {
        var card = Create(context.Owner);
        // Rules 611.3a and 613.1f. The selector follows control and type changes.
        context.ContinuousEffectWhileOnBattlefield(card, static source => AbilityEffects.PermanentsHave(
            source,
            ObjectFilter.Other & ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl,
            GrantedAbility.Triggered("Exalted", static bearer => Exalted.Build(bearer, bearer.Controller!))));
        return card;
    }
}
