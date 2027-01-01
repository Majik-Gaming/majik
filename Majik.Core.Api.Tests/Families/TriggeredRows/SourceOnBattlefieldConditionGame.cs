using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SourceOnBattlefieldConditionGame : TriggerConditionGame
{
    // CR 400.7: returning creates a new permanent, so the original source can only leave.
    internal override bool CanBecomeTrue => false;

    internal override string Id => "source-on-battlefield";
    internal override IReadOnlyList<string> Texts => ["this creature is on the battlefield"];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        if (met) return;
        var source = you.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == "Fixture Source");
        game.Leave(source, ZoneType.Exile);
    }
}
