using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LookAssignmentsInstructionGame : TriggerInstructionGame
{
    internal const string Key = "look-assignments";
    internal const string Example =
        "look at the top four cards of your library. Put two of them into your hand and the rest into your graveyard";

    internal override string Id => Key;
    internal override IReadOnlyList<string> Words => [Example];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        LookAssignmentsObserver.Stock(game, you, words);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var observer = new LookAssignmentsObserver(game, you, words);
        observer.Queue();
        return observer.Check;
    }
}
