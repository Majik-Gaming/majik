using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CasterConditionGame : TriggerConditionGame
{
    internal override string Id => "caster";
    internal override IReadOnlyList<string> Texts => ["you cast it"];
    internal override bool HasDedicatedGame => true;
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met) =>
        throw new NotSupportedException("The caster is recorded as the spell is cast.");
}
