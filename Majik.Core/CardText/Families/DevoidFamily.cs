using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// The standalone Devoid keyword on a single face (CR 702.114a, 604.3).
/// The definition applies it as the object's base color in every zone, before other color-changing effects (CR 613.3).
/// The mana cost and color identity retain their printed symbols (CR 202.1, 903.4).
/// </summary>
public sealed class DevoidFamily : WholeLineFamily
{
    private const string Parameter = "devoid";

    public DevoidFamily() : base(Parameter, "CR 702.114a", "CR 604.3", "CR 613.3") => Info = Info with
    {
        Item = "Majik-Gaming/majik#6102",
        Form = ProofForm.Scenarios,
        Exclusions = [new(Scenario.Replacement, "CR 604.3, 614.1: defining color creates no event to replace")],
    };

    protected override IReadOnlyList<string> RequiredWords { get; } = [CardColors.DevoidKeyword];

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is { Faces.Count: <= 1 } && LineText.HasOneFace(card) && LineText.Bare(text) == CardColors.DevoidKeyword
            ? new LineReading(Name, Parameter)
            : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: Parameter, Self: null, Rest: null } ? CardColors.DevoidKeyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is null ? null : Seq.Of<AbilityDef>(new AbilityDef.Keyword(CardColors.DevoidKeyword));
}
