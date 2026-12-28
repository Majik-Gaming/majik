using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CopyCreatorCase : RecordCase<CopyCreator>
{
    protected override CopyCreator Make() => new(CopyCreatorKind.Target, 0);

    internal override IEnumerable<object> Different() =>
    [
        new CopyCreator(CopyCreatorKind.EachExceptOriginalController),
        new CopyCreator(CopyCreatorKind.Target, 1),
    ];
}
