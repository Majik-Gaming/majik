using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SelfAttackWithAnotherBearerEventGame : TriggerEventGame
{
    internal const string Head = "Whenever this creature attacks while you control another creature with a Communicator attached to it";
    internal const string Effect = "this creature can't be blocked this turn";

    internal override string Id => "self-attack-with-another-bearer";
    internal override bool ItNamesSource => true;
    internal override IReadOnlyList<string> Heads => [Head];
    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        words == Effect || then is OptionalTopRevealLifeLossInstructionGame or SearchInstructionGame or LookAndTakeInstructionGame or LookAssignmentsInstructionGame
            || then is JoinedInstructionGame joined && joined.UsesOnlyController(words) ? null
            : "The qualified attack is paired with making the source unblockable, revealing the top card, looking at the top cards, or searching the library.";

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var other = (Permanent)game.Place(you, "Goblin Piker");
        CountedDrawThenHandEntryInAGameTests.Attach(game, game.Players.Last(seat => seat != you), other);
        return new SelfAttackEventGame().Cause(game, you, source, head, watch);
    }
}
