using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class AttachmentMoveSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("triggered", "operand/source attachment", "object incarnation", ReadTime.Resolve),
            "Baseball Bat", "family:triggered(watched-event;When ~ enters^ attach it to target creature you control.)",
            "ability[0].Effect", new EffectDef.AttachSource("it", new Affected.Target(0)),
            typeof(AttachSourceInAGameTests), nameof(AttachSourceInAGameTests.StolenBatAttachesToTheCreatureItsTriggerChose),
            [4], ["Glorious Anthem"]),
    ];
}
