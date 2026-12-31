using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Simulation;

internal sealed class PrintedSquadInstancesValue : FieldValue<ImmutableArray<SquadInstance>>
{
    protected override ImmutableArray<SquadInstance> Make(FieldPosition p) =>
        [new(p.Card.PrintedName, 0, ManaCost.Parse("{2}")), new(p.Card.PrintedName, 1, ManaCost.Parse("{1}{U}"))];
}

internal sealed class PaidSquadCountsValue : FieldValue<ImmutableArray<SquadPayment>>
{
    protected override ImmutableArray<SquadPayment> Make(FieldPosition p) =>
        [new(new SquadInstance(p.Card.PrintedName, 0, ManaCost.Parse("{2}")), 3)];
}

internal sealed class PrintedKickersValue : FieldValue<ImmutableArray<KickerDef>>
{
    protected override ImmutableArray<KickerDef> Make(FieldPosition p) => [new("{2}"), new("{U}")];
}

internal sealed class KickerChoicesValue : FieldValue<KickerChoices>
{
    protected override KickerChoices Make(FieldPosition p) => new(1, 1);
}
