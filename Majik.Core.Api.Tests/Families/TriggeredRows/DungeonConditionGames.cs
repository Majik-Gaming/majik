using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class HasInitiativeConditionGame : TriggerConditionGame
{
    internal const string Words = "you have the initiative";
    internal override string Id => "has-initiative";
    internal override IReadOnlyList<string> Texts => [Words];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var holder = met ? you : game.Players.First(player => player != you);
        if (game.Game.Initiative != holder)
        {
            DungeonGameBoard.Arrange(game);
            using (game.Game.EnterScope()) Assert.True(game.Game.TakeInitiative(holder));
        }
    }
}

internal sealed class CompletedDungeonConditionGame : TriggerConditionGame
{
    internal const string Words = "you've completed a dungeon";
    internal override string Id => "completed-dungeon";
    internal override IReadOnlyList<string> Texts => [Words];
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        // This test is of the intervening condition. Event tests complete dungeons through the room stack.
        var adventurer = met ? you : game.Players.First(player => player != you);
        if (adventurer.Venture.Completed.Count == 0) adventurer.Venture.AddCompleted("Fixture Mine");
    }
}

internal sealed class DungeonTurnConditionGame : TriggerConditionGame
{
    internal const string Death = "a creature died this turn";

    internal override string Id => "dungeon-turn-history";
    internal override IReadOnlyList<string> Texts =>
        ["you had a land enter the battlefield under your control this turn", Death];
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        if (text == Texts[0])
        {
            var entrant = met ? you : game.Players.Last(seat => seat != you);
            game.Enter(entrant, "Forest");
        }
        else if (met) game.Leave(game.Place(you, "Memnite"), Core.Zones.ZoneType.Graveyard);
        else game.Leave(game.Place(you, "Forest"), Core.Zones.ZoneType.Graveyard);
    }
}
