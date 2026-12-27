using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>A private look at the top of the controller's library (CR 401.4, 401.5).</summary>
public sealed class LibraryTopLookFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "library-top-look";
    internal const string Wording = "You may look at the top card of your library any time.";
    private const string Reveal = "Play with the top card of your library revealed.";
    private static readonly LibraryTopLookDef Frame = new();
    private static readonly LibraryTopLookDef PublicFrame = new(Public: true);

    public LibraryTopLookFamily() : base(FamilyName, "CR 401.4", "CR 401.5", "CR 611.3a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349097328" };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["the top card of your library"];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        !LibraryTopCreatureHasteFamily.IsPermanentFace(card, printed) ? null : text switch
        {
            Wording => new(Name, "private"),
            Reveal => new(Name, "public"),
            _ => null,
        };

    protected override string? PrintLine(LineReading reading) =>
        reading is not { Self: null, Rest: null } ? null : reading.Parameters switch
        {
            "private" => Wording,
            "public" => Reveal,
            _ => null,
        };

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name ? PrintLine(reading) switch
        {
            Wording => Seq.Of<AbilityDef>(Frame),
            Reveal => Seq.Of<AbilityDef>(PublicFrame),
            _ => null,
        } : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is LibraryTopLookDef look
            ? new(look.Public ? "WithAbility(new LibraryTopLookDef(Public: true))" : "WithAbility(new LibraryTopLookDef())")
            : null;
}

/// <summary>Static land plays and spell casts from the controller's library top or graveyard (CR 305, 601.3, 712.9).</summary>
public sealed class StandingZonePlayFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "standing-zone-play";
    private const string TopLand = "You may play lands from the top of your library.";
    private const string TopCreature = "You may cast creature spells from the top of your library.";
    private sealed record Row(string Id, string Text, StandingZonePlayDef Permission, bool IncludesLook = false);

    private static readonly StandingZonePlayDef LandFromTop = new(ZoneType.Library, StandingZoneAction.PlayLand);
    private static readonly StandingZonePlayDef CreatureFromTop = new(ZoneType.Library, StandingZoneAction.Cast, CardType.Creature);
    private static readonly Row[] Rows =
    [
        new("top-land", TopLand, LandFromTop),
        new("graveyard-land", "You may play lands from your graveyard.", new(ZoneType.Graveyard, StandingZoneAction.PlayLand)),
        new("top-creature", TopCreature, CreatureFromTop),
        new("coven", "Coven — As long as you control three or more creatures with different powers, "
            + "you may cast creature spells from the top of your library.", CreatureFromTop with { While = StandingZoneCondition.Coven }),
        new("attached", "As long as this Equipment is attached to a creature, you may cast creature spells "
            + "from the top of your library.", CreatureFromTop with { While = StandingZoneCondition.AttachedToCreature }),
        new("fewer-lands", "As long as an opponent controls more lands than you, you may play lands "
            + "from the top of your library.", LandFromTop with { While = StandingZoneCondition.OpponentControlsMoreLands }),
        new("look-and-land", "You may look at the top card of your library any time, and you may play lands "
            + "from the top of your library.", LandFromTop, IncludesLook: true),
    ];

    public StandingZonePlayFamily() : base(FamilyName, "CR 305.2", "CR 401.5", "CR 601.3", "CR 611.3a", "CR 712.9") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348865823" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [" from ", " your "];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (!LibraryTopCreatureHasteFamily.IsPermanentFace(card, printed)) return null;
        var wording = LineText.Bare(text);
        foreach (var row in Rows)
            if (row.Text == wording) return new(Name, row.Id);
        return null;
    }

    private static Row? Of(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null }
            ? Array.Find(Rows, row => row.Id == reading.Parameters) : null;

    protected override string? PrintLine(LineReading reading) => Of(reading)?.Text;

    public override Seq<AbilityDef>? Define(LineReading reading) => Of(reading) switch
    {
        { IncludesLook: true } row => Seq.Of<AbilityDef>(new LibraryTopLookDef(), row.Permission),
        { } row => Seq.Of<AbilityDef>(row.Permission),
        _ => null,
    };

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not StandingZonePlayDef permission) return null;
        var type = permission.OfType is { } filter ? $", OfType: CardType.{filter}" : "";
        var condition = permission.While is { } when ? $", While: StandingZoneCondition.{when}" : "";
        return new($"WithAbility(new StandingZonePlayDef(ZoneType.{permission.From}, StandingZoneAction.{permission.Action}{type}{condition}))",
            ["Majik.Core.Zones"]);
    }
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
