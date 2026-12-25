using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class NonlandEntriesConditionGame : TriggerConditionGame
{
    internal override string Id => "nonland-entries";

    internal override IReadOnlyList<string> Texts =>
        ["two or more nonland permanents entered the battlefield under your control this turn"];

    // CR 400.7: an entry that happened still counts.
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        // One entry is one too few.
        for (var i = 0; i < (met ? 2 : 1); i++) Enter(game, you, Artifact($"Fixture Relic {i}"));
    }
}
