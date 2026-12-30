using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DungeonCompletedEventGame : TriggerEventGame
{
    private const string Head = "Whenever you complete a dungeon";
    internal override string Id => "dungeon-completed";
    internal override IReadOnlyList<string> Heads => [Head];

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var opponent = game.Players.First(player => player != you);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        await DungeonGameBoard.Finish(game, opponent);
        Assert.DoesNotContain(firings, firing => firing.Ability.Source == source);

        you.Venture.SetOutsideTheGame([DungeonGameBoard.Halls(false, 1)]);
        await game.Game.VentureAsync(you, VentureQuality.AnyDungeon, default);
        // CR 701.49c. Venture beyond the pending final room so completion is queued before
        // the proof can remove the source and then resolve the watched trigger.
        you.Venture.SetOutsideTheGame([DungeonGameBoard.Halls(false), DungeonGameBoard.Halls(true)]);
        await game.Game.VentureAsync(you, VentureQuality.AnyDungeon, default);
        var assert = watch();
        await game.ResolveAsync();
        Assert.Single(you.Venture.Completed);
        assert(1);
    }
}
