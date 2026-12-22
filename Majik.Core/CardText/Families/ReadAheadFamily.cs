using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>The line "Read ahead" of a one-face Saga that is no creature (CR 702.155): the face's printed read ahead.</summary>
public sealed class ReadAheadFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "read-ahead";

    private const string Line = "Read ahead";

    /// <summary>No pool Saga with read ahead has every chapter read yet, so no game of a card plays the line. The first pool card that does makes the claim guard ask for this to go.</summary>
    public override bool ClaimsNoCardYet => true;

    public ReadAheadFamily() : base(FamilyName, "CR 702.155", "CR 714.3") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348736817",
        Form = ProofForm.Scenarios,
    };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && ChapterLineFamily.IsEnchantmentSaga(card) && printed.RecordText == Line
            ? new LineReading(Name, "") : null;

    protected override string? PrintLine(LineReading reading) =>
        reading.Family == Name && reading.Parameters.Length == 0 && reading.Self is null && reading.Rest is null ? Line : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is null ? null : Seq.Of<AbilityDef>(new ReadAheadDef());

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ReadAheadDef
            ? AbilitySourceCall.Needing("WithAbility(new ReadAheadDef())", ["Majik.Core.Definitions"])
            : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => ability is ReadAheadDef ? Line : null;
}
