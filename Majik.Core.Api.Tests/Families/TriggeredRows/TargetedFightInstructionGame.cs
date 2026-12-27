using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TargetedFightInstructionGame : TriggerInstructionGame
{
    internal const string OptionalFight =
        "choose another target creature you control and target creature an opponent controls. You may have the chosen creatures fight each other";
    internal const string BoundedFight =
        "another target creature you control fights up to one target creature an opponent controls";

    internal override string Id => "targeted-fight";
    internal override IReadOnlyList<string> Words => [OptionalFight, BoundedFight];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        head == "When this creature enters" ? null : "CR 603.6a: these fights have games for the creature's own entry.";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        PlaceFighters(game, you, words == OptionalFight);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var actions = game.Record<KeywordActionEvent>();
        return times => Assert.Equal(times, actions.Count(action => action.Action == KeywordActionFamilies.Fight));
    }

    internal static void PlaceFighters(TestGame game, Player you, bool optional)
    {
        var other = game.Players.Last(seat => seat != you);
        var mine = game.Place(you, new Creature("Fixture First Fighter", "", 1, 9));
        var theirs = game.Place(other, new Creature("Fixture Second Fighter", "", 2, 9));
        game.Script(you).QueueTargets([mine]);
        game.Script(you).QueueTargets([theirs]);
        if (optional) game.Script(you).QueueYesNo(true);
    }
}
