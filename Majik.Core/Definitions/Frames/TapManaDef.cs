using Majik.Core.Abilities;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>
/// CR 605.1a, 106.1. A printed mana ability whose cost is {T}: one entry of <paramref name="Outputs"/> is all the mana one
/// activation makes ("{C}{G}" is made together), and more than one entry is a choice, one <see cref="ManaAbility"/> each in
/// printed order. The one record of the shape, for a generated card (the tap-for-mana family) and a printed transform face.
/// </summary>
public sealed record TapManaDef(Seq<string> Outputs) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        foreach (var output in Outputs)
            context.Add(new ManaAbility(context.Card, context.Owner, ManaCost.Parse(output)));
    }
}
