using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

[CardName("Llanowar Loamspeaker")]
public static class LlanowarLoamspeakerFactory
{
    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("llanowar-loamspeaker");

    private static readonly TargetSpec ControlledLand = new(
        Selector.Permanents(ObjectFilter.Is(CardType.Land) & ObjectFilter.YouControl), 1, 1, TargetRules.None)
    {
        Description = "target land you control",
    };

    public const int AnimatedPower = 3;
    public const int AnimatedToughness = 3;

    public static Creature Create(Player owner)
    {
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);

        var animate = Effect.WithContext(
            "Llanowar Loamspeaker: target land becomes a 3/3 Elemental with haste until end of turn",
            rc =>
            {
                // The activation pipeline rechecks the announced target (CR 608.2b).
                if (rc.ChosenTargets.FirstOrDefault()?.FirstOrDefault() is not Permanent land
                    || ResolvingGame.Effects(rc, null) is not { } effects) return;

                using var change = Fx.ChangeTogether(effects);
                TypeEffects.RegisterLandAnimation(effects, land, CardSubtype.Elemental,
                    AnimatedPower, AnimatedToughness, grantsHaste: true, expiresAtEndOfTurn: true);
            });

        card.AddAbility(new ActivatedAbility(
            source: card,
            controller: owner,
            costs: [Primitives.Costs.TapSelf(card)],
            effects: [animate],
            targetRequests: [TargetRequest.For(ControlledLand, BotIntent.Buff)],
            sorcerySpeed: true));
        return card;
    }
}
