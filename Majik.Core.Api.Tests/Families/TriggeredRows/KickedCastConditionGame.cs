using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class KickedCastConditionGame : TriggerConditionGame
{
    internal override string Id => "triggering-spell-was-kicked";
    internal override IReadOnlyList<string> Texts => ["That spell was kicked"];
    internal override bool HasDedicatedGame => true;
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met) =>
        throw new NotSupportedException("The cast's kicker receipt fixes this condition.");
}
