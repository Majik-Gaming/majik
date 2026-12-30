using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class GraveyardExileDefCase : RecordCase<GraveyardExileDef>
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
}
