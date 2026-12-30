using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class GraveyardExileDefCase : FrameCase<GraveyardExileDef>
{
    protected override GraveyardExileDef Make() =>
        new(GraveyardExiled.Colored, GraveyardScope.Any, FromAnywhere: true, Seq.Of(ManaColor.Black, ManaColor.Red));

    internal override IEnumerable<object> Different() =>
    [
        new GraveyardExileDef(GraveyardExiled.Card, GraveyardScope.Any, FromAnywhere: true),
        new GraveyardExileDef(GraveyardExiled.Colored, GraveyardScope.Opponents, FromAnywhere: true,
            Seq.Of(ManaColor.Black, ManaColor.Red)),
        new GraveyardExileDef(GraveyardExiled.Colored, GraveyardScope.Any, FromAnywhere: false,
            Seq.Of(ManaColor.Black, ManaColor.Red)),
        new GraveyardExileDef(GraveyardExiled.Colored, GraveyardScope.Any, FromAnywhere: true, Seq.Of(ManaColor.Black)),
    ];

    protected override Shown<BuiltAbility> Built(GraveyardExileDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(GraveyardExileDef frame) =>
        Shown<CopySighting>.Nothing("the copy gets its own replacement, counted by Replacements");

    protected override int Replacements(GraveyardExileDef frame) => 1;
}
