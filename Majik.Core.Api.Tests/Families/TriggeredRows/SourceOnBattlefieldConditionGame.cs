using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SourceOnBattlefieldConditionGame : TriggerConditionGame
{
    internal override string Id => "source-on-battlefield";
    internal override IReadOnlyList<string> Texts => ["this creature is on the battlefield"];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var source = you.Zones.Battlefield.CardsView.Concat(you.Zones.Exile.CardsView)
            .OfType<Permanent>().Single(card => card.Name == "Fixture Source");
        if (met && source.Zone == ZoneType.Exile) game.MoveOntoBattlefield(you, source);
        if (!met && source.Zone == ZoneType.Battlefield) game.Leave(source, ZoneType.Exile);
    }
}
