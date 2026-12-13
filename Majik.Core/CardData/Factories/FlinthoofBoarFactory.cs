using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 613.4c and 702.10 — a Mountain-dependent modifier and an activated haste grant.</summary>
[CardName("Flinthoof Boar")]
public static class FlinthoofBoarFactory
{
    public const string CardName = "Flinthoof Boar";
    public const string Slug = "flinthoof-boar";
    public const int Power = 2;
    public const int Toughness = 2;
    public const int MountainBonusPower = 1;
    public const int MountainBonusToughness = 1;
    public const string HasteCost = "{R}";
    public const string Haste = "Haste";

    private static readonly CardDefinition Definition = CardDefinitionLoader.FromEmbeddedResource(Slug);

    public static Creature Create(Player owner)
    {
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.DefinePowerToughnessModifier(PowerToughnessModifier.Each(static ctx => ControlsMountain(ctx.You) ? MountainBonusPower : 0));

        Permanent source = card;
        var haste = Effect.WithContext("This creature gains haste until end of turn", ctx =>
        {
            var bearer = ctx.Source as Permanent ?? source;
            if (!ctx.SourceIsStillThatPermanent(bearer)) return; // CR 400.7
            ResolvingGame.Effects(ctx, bearer.ActiveEffects)?.Register(AbilityEffects.GrantUntilEndOfTurn(bearer, Haste));
        });
        card.AddAbility(new ActivatedAbility(card, owner, costs: [new ManaCostCost(HasteCost)], effects: [haste]));
        return card;
    }

    public static bool ControlsMountain(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        foreach (var c in controller.Zones.Battlefield.GetCards())
        {
            if (CurrentTypes.HasSubtype(c, CardSubtype.Mountain)) return true;
        }
        return false;
    }
}
