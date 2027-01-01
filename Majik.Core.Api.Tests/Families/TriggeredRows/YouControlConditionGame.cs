using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class YouControlConditionGame : TriggerConditionGame
{
    private const string Source = "Fixture Source";
    internal const string NoUntappedLands = "you control no untapped lands";
    internal const string ExactlyOneCreature = "you control exactly one creature";
    internal const string TwoTappedCreatures = "you control two or more tapped creatures";
    private const string NamedCreature = "you control another creature named Fixture Named Creature";

    internal override string Id => "you-control";

    internal override IReadOnlyList<string> Texts =>
        ["you control an artifact", "you control another artifact", "you control three or more artifacts",
            "you control another creature", "you control no other creatures", NoUntappedLands, ExactlyOneCreature,
            TwoTappedCreatures, NamedCreature];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        if (text == NamedCreature)
        {
            const string name = "Fixture Named Creature";
            Remove(game, you, card => card.Name is name or "Fixture Named Creature Lookalike");
            Put(game, you, Creature(1, met ? name : "Fixture Named Creature Lookalike"));
            return;
        }
        if (text == NoUntappedLands)
        {
            Remove(game, you, card => card.Name == "Fixture Land");
            var land = Put(game, you, Core.Definitions.CardDefinition.Land("Fixture Land").Build());
            if (met) land.Tap();
            return;
        }
        if (text == TwoTappedCreatures)
        {
            // Two creatures either way: both tapped, or one of them.
            const string sentry = "Fixture Sentry";
            Remove(game, you, card => card.Name == sentry);
            for (var i = 0; i < 2; i++)
            {
                var creature = Put(game, you, Creature(1, sentry));
                if (met || i == 0) creature.Tap();
            }
            return;
        }
        if (text == ExactlyOneCreature)
        {
            const string enabler = "Fixture Control Creature";
            Remove(game, you, card => card.Name == enabler);
            var remaining = you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsEffectivelyCreature());
            var wantedCount = met ? 1 : 2;
            for (var i = remaining; i < wantedCount; i++) Put(game, you, Creature(1, enabler));
            return;
        }
        var none = text.StartsWith("you control no ", StringComparison.Ordinal);
        var creatures = text.EndsWith("creature", StringComparison.Ordinal) || none;
        Func<Permanent, bool> counted = creatures
            ? card => card is Creature && card.Name != Source
            : card => card.HasType(CardType.Artifact);
        // Exactly the needed number, or one too few: "three or more" is not met by two.
        var needed = text.Contains("three", StringComparison.Ordinal) ? 3 : 1;
        var wanted = none ? (met ? 0 : 1) : met ? needed : needed - 1;
        Remove(game, you, counted);
        for (var i = 0; i < wanted; i++) Put(game, you, creatures ? Creature(1) : Artifact($"Fixture Relic {i}"));
    }
}
