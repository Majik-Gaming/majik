using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Mother of Runes: "{T}: Target creature you control gains protection from the color of your choice until end of turn."
/// The controller chooses the colour as the ability resolves (CR 608.2d), through <see cref="ChosenProtection"/>.
/// </summary>
[CardName("Mother of Runes")]
public static class MotherOfRunesFactory
{
    public const string CardName = "Mother of Runes";
    public const string Slug = "mother-of-runes";

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);

        // The cost and target request rebind with the ability (CR 707.2, 613.1f): the {T} taps the bearer and
        // "you" is the bearer's controller, read off the activation.
        var ability = new ActivatedAbility(
            source: card,
            controller: owner,
            costs: new ICost[] { AdditionalCost.Tap(card) },
            effects: new IEffect[] { new Effect($"{CardName}: grant protection until end of turn", ResolveAsync) },
            targetRequests:
            [
                TargetRequest.For(
                    TargetSpec.Matching(
                        "target creature you control",
                        static view => view.Viewer.Zones.Battlefield.GetCards()
                            .Where(c => CurrentCharacteristics.HasType(c, CardType.Creature))
                            .Cast<object>()
                            .ToList()),
                    BotIntent.Protection),
            ],
            rebindSafe: true);

        card.AddAbility(ability);
        return card;
    }

    private static ValueTask ResolveAsync(ResolutionContext context) =>
        context.ChosenTargets is [[Permanent target, ..], ..]
            ? ChosenProtection.GrantChosenAsync(context, context.Controller, CardName, [target], ChosenProtection.Colors)
            : ValueTask.CompletedTask;
}
