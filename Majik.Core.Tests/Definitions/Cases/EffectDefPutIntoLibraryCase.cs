using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefPutIntoLibraryCase : RecordCase<EffectDef.PutIntoLibrary>
{
    protected override EffectDef.PutIntoLibrary Make() => new(new Affected.Target(0), LibraryPlace.Top);

    internal override IEnumerable<object> Different() =>
        [new EffectDef.PutIntoLibrary(new Affected.Target(0), LibraryPlace.Bottom)];
}
