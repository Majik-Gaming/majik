using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LinkedCreatureReturnInstructionGame : TriggerInstructionGame
{
    internal override string Id => LinkedCreatureReturnRow.Name;
    internal override IReadOnlyList<string> Words => [LinkedCreatureReturnRow.Words];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is SelfCombatDamageEventGame && head.EndsWith("to a player", StringComparison.Ordinal)
            ? null : "CR 607.2a: this reading is proved on the linked source's own combat hit to a player.";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        Seed(game, you, source);

    internal static void Seed(TestGame game, Player you, Permanent source)
    {
        var foe = game.Players.First(player => player != you);
        source.RecordExiledBy(source.Ref, game.Place(you, "Grizzly Bears", ZoneType.Exile));
        source.RecordExiledBy(source.Ref, game.Place(you, "Forest", ZoneType.Exile));
        source.RecordExiledBy(source.Ref, game.Place(foe, "Hill Giant", ZoneType.Exile));
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var cards = source.ExiledBy(source.Ref);
        Assert.Equal(3, cards.Count);
        return times =>
        {
            foreach (var card in cards)
                Assert.Equal(times > 0 && card.Name == "Grizzly Bears" ? ZoneType.Battlefield : ZoneType.Exile, card.Zone);
        };
    }
}
