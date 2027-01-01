using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Everybody has one land; met, one opponent alone has a second.</summary>
internal sealed class MoreLandsConditionGame : TriggerConditionGame
{
    private const string Land = "Fixture Land";

    internal override string Id => "opponent-more-lands";

    internal override IReadOnlyList<string> Texts => ["an opponent controls more lands than you"];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        foreach (var player in game.Players)
        {
            Remove(game, player, card => card.Name == Land);
            Put(game, player, CardDefinition.Land(Land).Build());
        }

        if (met) Put(game, game.Players.Last(player => game.Game.AreOpponents(you.Id, player.Id)), CardDefinition.Land(Land).Build());
    }
}
