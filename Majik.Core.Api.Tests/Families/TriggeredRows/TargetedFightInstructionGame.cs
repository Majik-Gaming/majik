using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TargetedFightInstructionGame : TriggerInstructionGame
{
    internal const string OptionalFight =
        "choose another target creature you control and target creature an opponent controls. You may have the chosen creatures fight each other";
    internal const string FightAndWatch = OptionalFight
        + ". Whenever a creature that fought this way dies this turn, you draw a card";
    internal const string FightAndWatchWhen = OptionalFight
        + ". When a creature that fought this way dies this turn, you draw a card";
    internal const string BoundedFight =
        "another target creature you control fights up to one target creature an opponent controls";

    internal override string Id => "targeted-fight";
    internal override IReadOnlyList<string> Words => [OptionalFight, BoundedFight, FightAndWatch, FightAndWatchWhen];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        head == "When this creature enters" ? null : "CR 603.6a: these fights have games for the creature's own entry.";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        PlaceFighters(game, you, optional: words != BoundedFight, lethal: WatchesDeaths(words));

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var actions = game.Record<KeywordActionEvent>();
        var draws = game.Record<CardDrawnEvent>();
        return times =>
        {
            Assert.Equal(times, actions.Count(action => action.Action == KeywordActionFamilies.Fight));
            Assert.Equal(WatchesDeaths(words) ? 2 * times : 0, draws.Count(draw => draw.Player == you));
        };
    }

    private static bool WatchesDeaths(string words) => words is FightAndWatch or FightAndWatchWhen;

    internal static void PlaceFighters(TestGame game, Player you, bool optional, bool lethal = false)
    {
        var other = game.Players.Last(seat => seat != you);
        var mine = game.Place(you, new Creature("Fixture First Fighter", "", 1, lethal ? 1 : 9));
        var theirs = game.Place(other, new Creature("Fixture Second Fighter", "", 2, lethal ? 1 : 9));
        if (lethal)
        {
            game.Place(you, "Forest", ZoneType.Library);
            game.Place(you, "Island", ZoneType.Library);
        }
        game.Script(you).QueueTargets([mine]);
        game.Script(you).QueueTargets([theirs]);
        if (optional) game.Script(you).QueueYesNo(true);
    }
}
