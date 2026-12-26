using Majik.Core.Definitions;
using static Majik.Core.Api.Tests.Families.CastWithTargetsInAGameTests;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class CastTargetCountSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:triggered(watched-event;" + Head + "^ " + Draw + ".)";
    private const string Operand = "ability[0].Effect.Count";

    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("target choices", ReadTime.Event, nameof(CastWithTargetsInAGameTests.CountsBothOccurrencesOfTheSamePlayerAfterTheSpellIsCountered),
            ["Counterspell"]),
        Game("retargeting", ReadTime.Resolve, nameof(CastWithTargetsInAGameTests.RetargetingAndTheftLeaveTheWaitingDrawWithItsOriginalController),
            ["Shock", "Grizzly Bears"]),
    ];

    private static SecondEffectGame Game(string property, ReadTime time, string method, string[] helpers) =>
        new(new("triggered", "operand/cast target count", property, time), Bibliophile, Citation, Operand,
            new QuantityDef.TriggeringCastTargetCount(), typeof(CastWithTargetsInAGameTests), method, [4], helpers);
}
