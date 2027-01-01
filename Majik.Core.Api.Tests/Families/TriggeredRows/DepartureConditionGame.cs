using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Met: a permanent another player owns leaves from under your control. Not met: your own card leaves from under
/// another player's control (CR 603.10a).</summary>
internal sealed class DepartureConditionGame : TriggerConditionGame
{
    internal const string UnderYourControl = "a permanent left the battlefield under your control this turn";
    internal const string YouControlled = "a permanent you controlled left the battlefield this turn";

    internal override string Id => "permanent-left";

    internal override IReadOnlyList<string> Texts => [UnderYourControl, YouControlled];

    // A departure stays recorded for the turn.
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var other = game.Players.First(seat => seat != you);
        var (owner, controller) = met ? (other, you) : (you, other);
        var relic = Put(game, owner, Artifact());
        relic.ChangeController(controller);
        game.Leave(relic, ZoneType.Exile);
    }
}
