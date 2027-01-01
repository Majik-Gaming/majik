using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

// WatchedEventConditionsInAGameTests crosses a real turn boundary for each of these facts.
internal sealed class PreviousTurnConditionGame : TriggerConditionGame
{
    internal override string Id => "previous-turn";
    internal override IReadOnlyList<string> Texts =>
    [
        "a player cast two or more spells last turn",
        "you had another creature enter the battlefield under your control last turn",
    ];

    internal override bool HasDedicatedGame => true;
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met) =>
        throw new NotSupportedException("Previous-turn facts are recorded when a turn ends.");
}
