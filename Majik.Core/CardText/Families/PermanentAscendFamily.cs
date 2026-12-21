using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 702.131b. The intrinsic rules ability of a permanent that prints Ascend.</summary>
public sealed class PermanentAscendFamily : WholeLineFamily
{
    internal const string FamilyName = "permanent-ascend";
    internal const string Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349469935";

    public PermanentAscendFamily() : base(FamilyName, "CR 702.131b", "CR 702.131c", "CR 702.131d")
    {
        Info = Info with { Item = PermanentAscendFamily.Item };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        LineText.Bare(text) == AscendRules.Keyword && card is { Faces.Count: 0 }
            && LineText.HasOneFace(card) && !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery")
            ? new LineReading(Name, "this") : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: "this", Self: null, Rest: null } ? AscendRules.Keyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is null ? null : Seq.Of<AbilityDef>(new AbilityDef.Keyword(AscendRules.Keyword));
}
