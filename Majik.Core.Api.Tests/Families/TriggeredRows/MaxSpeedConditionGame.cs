using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class MaxSpeedConditionGame : TriggerConditionGame
{
    internal override string Id => "max-speed";

    internal override IReadOnlyList<string> Texts => ["you have max speed"];

    // CR 702.179: speed only goes up.
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        if (met) you.Speed = 4;
        else if (you.Speed < 3) you.Speed = 3;
    }
}
