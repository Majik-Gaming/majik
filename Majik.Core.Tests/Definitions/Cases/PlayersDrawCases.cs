using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DrawersTargetCase : RecordCase<Drawers.Target>
{
    internal override IEnumerable<object> Different() => [new Drawers.Target(1)];

    protected override Drawers.Target Make() => new(0);
}

internal sealed class DrawersEachCase : RecordCase<Drawers.Each>
{
    internal override IEnumerable<object> Different() => [new Drawers.Each(DamagedPlayers.Opponents)];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new Drawers.Each(DamagedPlayers.None)),
        Refuse(() => new Drawers.Each(DamagedPlayers.OpponentsExceptTriggeringPlayer)),
    ];

    protected override Drawers.Each Make() => new(DamagedPlayers.Each);
}

internal sealed class DrawersYouAndCase : RecordCase<Drawers.YouAnd>
{
    internal override IEnumerable<object> Different() => [new Drawers.YouAnd(new Drawers.Target(1))];

    protected override Drawers.YouAnd Make() => new(new Drawers.Target(0));
}

internal sealed class DrawersTriggeringPlayerCase : RecordCase<Drawers.TriggeringPlayer>
{
    protected override Drawers.TriggeringPlayer Make() => new();
}

internal sealed class EffectDefPlayersDrawCase : RecordCase<EffectDef.PlayersDraw>
{
    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.PlayersDraw(new Drawers.Target(1), QuantityDef.Of(2)),
        new EffectDef.PlayersDraw(new Drawers.Target(0), QuantityDef.Of(3)),
        new EffectDef.PlayersDraw(new Drawers.Target(0), QuantityDef.Of(2), CountedByDrawer: true),
        new EffectDef.PlayersDraw(new Drawers.TriggeringPlayer(), QuantityDef.Of(2), Additional: true),
    ];

    protected override EffectDef.PlayersDraw Make() => new(new Drawers.Target(0), QuantityDef.Of(2));
}
