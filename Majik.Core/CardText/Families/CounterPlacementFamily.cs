using Majik.Core.Layers;
using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 122.6, 614.1a. Changes counter placements by the controller or an opponent.</summary>
public sealed class CounterPlacementFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "counter-placement-by-player";
    private const string Head = " would put one or more counters on a permanent or player, ";
    private const string Tail = " of each of those kinds of counters on that permanent or player instead";
    private const string Double = "twice that many" + Tail + ".";
    private const string Half = "half that many" + Tail + ", rounded down.";

    public CounterPlacementFamily() : base(FamilyName, "CR 107.1a", "CR 122.6", "CR 614.1a", "CR 616.1") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=361693680" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Head];

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.HasOneFace(card) && !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery")
            && ReadFrame(text) is not null ? new(Name, text.Replace(',', '^')) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && ReadFrame(reading.Parameters.Replace('^', ',')) is not null
            ? reading.Parameters.Replace('^', ',') : null;

    internal static CounterPlacementDef? ReadFrame(string text) => text switch
    {
        "If you" + Head + "put " + Double => new(TriggerPlayer.You, CounterPlacementScale.Twice),
        "If you" + Head + "put " + Half => new(TriggerPlayer.You, CounterPlacementScale.HalfRoundedDown),
        "If an opponent" + Head + "they put " + Double => new(TriggerPlayer.AnOpponent, CounterPlacementScale.Twice),
        "If an opponent" + Head + "they put " + Half => new(TriggerPlayer.AnOpponent, CounterPlacementScale.HalfRoundedDown),
        _ => null,
    };

    public override Seq<AbilityDef>? Define(LineReading reading) => reading.Family == Name
        && ReadFrame(reading.Parameters.Replace('^', ',')) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is CounterPlacementDef counter
            ? AbilitySourceCall.Needing($"WithAbility({counter.SourceIn(new DefinitionSourceWriter(cardName))})", "Majik.Core.Definitions")
            : null;
}
