using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Read a static ability that gives its source's controller hexproof or shroud (CR 702.11c, 702.18a).</summary>
public sealed class PlayerKeywordFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "player-keyword";

    public PlayerKeywordFamily() : base(FamilyName, "CR 109.5", "CR 611.3a", "CR 702.11c", "CR 702.18a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=361693457" };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["You have "];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        return text switch
        {
            "You have hexproof." => new(FamilyName, "hexproof"),
            "You have shroud." => new(FamilyName, "shroud"),
            _ => null,
        };
    }

    protected override string? PrintLine(LineReading reading) => Frame(reading)?.PrintedText();

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static PlayerKeywordDef? Frame(LineReading reading) => reading.Parameters switch
    {
        "hexproof" => new(PlayerKeyword.Hexproof),
        "shroud" => new(PlayerKeyword.Shroud),
        _ => null,
    };

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is PlayerKeywordDef frame
            ? new AbilitySourceCall($"WithAbility({frame.SourceIn(new DefinitionSourceWriter(cardName))})") : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => (ability as PlayerKeywordDef)?.PrintedText();
}
