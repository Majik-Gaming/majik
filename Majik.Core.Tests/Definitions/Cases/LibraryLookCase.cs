using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class LibraryLookCase : RecordCase<EffectDef.LibraryLook>
{
    protected override EffectDef.LibraryLook Make() => new(LibraryOperation.Scry, QuantityDef.Of(2));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.LibraryLook(LibraryOperation.Surveil, QuantityDef.Of(2)),
        new EffectDef.LibraryLook(LibraryOperation.Scry, QuantityDef.Of(3)),
    ];

    internal override IEnumerable<Action> Refused() =>
    [
        () => _ = new EffectDef.LibraryLook(LibraryOperation.Draw, QuantityDef.Of(1)),
        () => _ = new EffectDef.LibraryLook(LibraryOperation.Scry, null!),
    ];
}
