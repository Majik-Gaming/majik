using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A line that is wholly "Station" (CR 702.184a) of a card with one face; reminder text is not rules text (CR 207.2). The
/// threshold the reminder names belongs to the station symbols (CR 721), which this family does not read. The frame is
/// the one a definition names with <c>WithStation</c> (<see cref="Station.Frame"/>).
/// </summary>
public sealed class StationFamily : WholeLineFamily, IAbilitySourceWriter
{
    public StationFamily() : base("station", "CR 702.184a")
    {
        Info = Info with { Item = "Majik-Gaming/majik.project#124" };
    }

    public override bool ClaimsNoCardYet => true;

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && text.StartsWith(Station.Keyword, StringComparison.Ordinal)
        && LineText.Bare(text) == Station.Keyword && LineText.HasOneFace(card) && card.Faces.Count == 0
            ? new LineReading(Name, "")
            : null;

    protected override string? PrintLine(LineReading reading) => reading.Parameters.Length == 0 ? Station.Keyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Parameters.Length == 0 ? Seq.Of<AbilityDef>(Station.Frame()) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => Station.Is(ability) ? Station.Keyword : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        Station.Is(ability) ? new AbilitySourceCall("WithStation()") : null;
}
