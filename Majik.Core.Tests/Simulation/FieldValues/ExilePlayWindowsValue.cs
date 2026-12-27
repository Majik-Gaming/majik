using System.Collections.Immutable;
using Majik.Core.Keywords;

namespace Majik.Core.Tests.Simulation;

internal sealed class ExilePlayWindowsValue : FieldValue<ImmutableArray<ExilePlayWindow>>
{
    protected override ImmutableArray<ExilePlayWindow> Make(FieldPosition position) =>
        [new(position.Second ? 2 : 1, ExilePlayExpiry.EndOfYourNextTurn, position.Second)];
}
