using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>CR 702.46. Each instance targets separately, using the controller at death (CR 603.10a).</summary>
internal static class Soulshift
{
    internal const string Keyword = "Soulshift";
    internal static readonly OptionalTriggerPrompt Prompt = new("Return the chosen Spirit card to your hand?", BotIntent.CardAdvantage);

    internal static TriggeredAbility Build(Permanent bearer, Player controller, int value) => Build(bearer, controller, value, restored: null);

    internal static TriggeredAbility Build(Permanent bearer, Player controller, int value, TriggerIdentity? restored)
    {
        var target = TargetSpec.Matching($"target Spirit card with mana value {value} or less in your graveyard",
            value, static (view, limit) => view.Viewer.Zones.Graveyard.CardsView
                .Where(card => card is not Permanent { IsToken: true } && CurrentCharacteristics.HasSubtype(card, CardSubtype.Spirit)
                    && SpellManaValue.Of(card) <= limit)
                .ToArray());

        return new TriggeredAbility(restored, bearer, controller, ThisLeavesTheBattlefield.Dies,
            effects: [new Effect($"{bearer.Name}: Soulshift {value}", ReturnSpirit)],
            activeZones: [ZoneType.Battlefield],
            targetRequests: [TargetRequest.For(target, BotIntent.CardAdvantage)],
            optionalPrompt: Prompt)
        {
            KeywordName = Keyword,
            KeywordValue = value,
            Program = TriggerProgram.OfKeyword(Keyword, value),
        };
    }

    private static async ValueTask ReturnSpirit(ResolutionContext context)
    {
        // CR 608.2b and 603.5. The stack rechecks its held target before offering the choice.
        if (context.ChosenTargets is [[ICard card]] && ResolvingGame.Zones(context, built: null) is { } zones)
            await zones.MoveCardAsync(card, ZoneType.Graveyard, ZoneType.Hand, context).ConfigureAwait(false);
    }
}
