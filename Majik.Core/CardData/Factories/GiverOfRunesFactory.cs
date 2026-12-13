using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>Giver of Runes — another creature you control gains protection until end of turn.</summary>
[CardName("Giver of Runes")]
public static class GiverOfRunesFactory
{
    public const string CardName = "Giver of Runes";
    public const string Slug = "giver-of-runes";

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);

        // The cost and target request rebind with the ability. Resolution reads its
        // controller and source from the activation (CR 109.5, 113.7a, 602.2b).
        var ability = new ActivatedAbility(
            source: card,
            controller: owner,
            costs: new ICost[] { AdditionalCost.Tap(card) },
            effects: new IEffect[] { new Effect($"{CardName}: grant protection until end of turn", ResolveAsync) },
            targetRequests:
            [
                TargetRequest.For(
                    TargetSpec.Matching(
                        "another target creature you control",
                        static view => view.Viewer.Zones.Battlefield.GetCards()
                            .Where(c => c.HasType(CardType.Creature))
                            .Cast<object>()
                            .ToList()),
                    BotIntent.Protection),
            ],
            rebindSafe: true);

        card.AddAbility(ability);
        return card;
    }

    private static async ValueTask ResolveAsync(ResolutionContext context)
    {
        // The stack has rechecked the declared target (CR 608.2b). Keep the
        // same incarnation while the controller makes the choice (CR 400.7).
        if (context.ChosenTargets.Count == 0 || context.ChosenTargets[0].Count == 0 ||
            context.ChosenTargets[0][0] is not Permanent target || ReferenceEquals(target, context.Source))
            return;

        var held = HeldTarget.Take(target);
        var quality = await ChosenProtection.ChooseAsync(
            context, context.Controller, CardName, ChosenProtection.ColorsAndColorless).ConfigureAwait(false);
        if (held.Current is Permanent { Zone: ZoneType.Battlefield } current)
            ChosenProtection.GrantUntilEndOfTurn(current, quality);
    }

    /// <summary>Applies an explicitly supplied quality for direct factory tests.</summary>
    internal static Permanent? Resolve(object? rawTarget, string quality, Permanent? source = null)
    {
        if (rawTarget is not Permanent { Zone: ZoneType.Battlefield } target ||
            !CurrentTypes.HasType(target, CardType.Creature) || ReferenceEquals(target, source))
            return null;

        ChosenProtection.GrantUntilEndOfTurn(target, quality);
        return target;
    }
}
