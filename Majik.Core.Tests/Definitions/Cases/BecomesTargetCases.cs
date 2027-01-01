using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class BecomesTargetCase : RecordCase<TriggerDef.BecomesTarget>
{
    protected override TriggerDef.BecomesTarget Make() => new(ObjectFilter.Is(CardSubtype.Dragon));

    internal override IEnumerable<object> Different() =>
    [
        new TriggerDef.BecomesTarget(ObjectFilter.Is(CardSubtype.Bird)),
        new TriggerDef.BecomesTarget(ObjectFilter.Any, "this creature", TriggerPlayer.You, FirstEachTurn: true),
        new TriggerDef.BecomesTarget(ObjectFilter.Any, "this creature", SpellOnly: true),
        new TriggerDef.BecomesTarget(ObjectFilter.Any, "this creature", TriggerPlayer.APlayer, SpellOnly: true) { AuraSpell = true },
        Make() with { Whose = TriggerPlayer.APlayer },
        Make() with { Another = true },
        Make() with { InstantOrSorcery = true },
        Make() with { AbilityOnly = true },
        Make() with { Players = TriggerPlayer.You },
        Make() with { Together = true },
    ];
}

internal sealed class TriggeringPlayerCase : RecordCase<Affected.TriggeringPlayer>
{
    protected override Affected.TriggeringPlayer Make() => new();
}

internal sealed class TriggeringPermanentControllerCase : RecordCase<Affected.TriggeringPermanentController>
{
    protected override Affected.TriggeringPermanentController Make() => new();

    internal override IEnumerable<object> Different() =>
        [new Affected.TriggeringPermanentController { PrintedReference = "that artifact's controller" }];
}
