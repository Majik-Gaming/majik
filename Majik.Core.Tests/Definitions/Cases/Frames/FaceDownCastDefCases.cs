using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>No generated definition has a face-down keyword yet (#5970); <c>FaceDownCastInAGameTests</c> builds and
/// copies it.</summary>
internal sealed class FaceDownCastDefCase : NoGeneratedCardYetFrameCase<FaceDownCastDef>
{
    protected override FaceDownCastDef Make() => new(FaceDownKind.Morph, new("{2}{W}"));

    internal override IEnumerable<object> Different() =>
    [
        new FaceDownCastDef(FaceDownKind.Morph, new("{2}{U}")),
        new FaceDownCastDef(FaceDownKind.Morph, new("{3}{W}")),
        new FaceDownCastDef(FaceDownKind.Morph, new("{0}")),
    ];

    internal override IEnumerable<Action> Refused() =>
    [
        () => _ = new FaceDownCastDef(FaceDownKind.Morph, new("{X}{B}{B}")),
        () => _ = new FaceDownCastDef(FaceDownKind.Morph, new("{1}{1}")),
        () => _ = new FaceDownCastDef(FaceDownKind.Morph, new("2W")),
        () => _ = new FaceDownCastDef((FaceDownKind)99, new("{2}")),
    ];
}
