using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A private look at the top of the controller's library (CR 401.4, 401.5).</summary>
public sealed class LibraryTopLookFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "library-top-look";
    private const string Wording = "You may look at the top card of your library any time.";
    private static readonly LibraryTopLookDef Frame = new();

    public LibraryTopLookFamily() : base(FamilyName, "CR 401.4", "CR 401.5", "CR 611.3a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349097328" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        LibraryTopCreatureHasteFamily.IsPermanentFace(card, printed) && text == Wording ? new(Name, "private") : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: "private", Self: null, Rest: null } ? Wording : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && PrintLine(reading) is not null ? Seq.Of<AbilityDef>(Frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability == Frame ? new("WithAbility(new LibraryTopLookDef())") : null;
}

/// <summary>Casts from the top of the library that gain haste through this permission (CR 601.3e, 400.7a).</summary>
public sealed class LibraryTopCreatureHasteFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "library-top-creature-haste";
    private const string Wording = "You may cast creature spells with power 4 or greater from the top of your library. "
        + "If you cast a creature spell this way, it gains haste until end of turn.";
    private static readonly LibraryTopCreatureHasteDef Frame = new(4);

    public LibraryTopCreatureHasteFamily() : base(FamilyName, "CR 601.3e", "CR 601.2i", "CR 400.7a", "CR 702.10") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349097328" };

    internal static bool IsPermanentFace(CardEntity card, PrintedLine printed) =>
        printed.Face is null && card.Layout is null or "normal" && card.Faces.Count == 0
        && LineText.HasOneFace(card) && !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery");

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        IsPermanentFace(card, printed) && text == Wording ? new(Name, "4") : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: "4", Self: null, Rest: null } ? Wording : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && PrintLine(reading) is not null ? Seq.Of<AbilityDef>(Frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability == Frame ? new("WithAbility(new LibraryTopCreatureHasteDef(4))") : null;
}
