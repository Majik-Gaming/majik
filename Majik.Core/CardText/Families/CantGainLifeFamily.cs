using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Read a standing prohibition on gaining life (CR 119.7, 614.17).</summary>
public sealed class CantGainLifeFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "cant-gain-life";
    public CantGainLifeFamily() : base(FamilyName, "CR 119.7", "CR 614.17") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=359237637" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [" can't gain life."];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        return text switch
        {
            CantGainLifeDef.All => new(FamilyName, "players"),
            CantGainLifeDef.Opponents => new(FamilyName, "opponents"),
            CantGainLifeDef.Enchanted when card.TypeLine.Contains(" Aura", StringComparison.Ordinal) => new(FamilyName, "enchanted"),
            _ => null,
        };
    }

    protected override string? PrintLine(LineReading reading) =>
        Frame(reading) is { } frame ? frame.PrintedText() : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static CantGainLifeDef? Frame(LineReading reading) => reading.Parameters switch
    {
        "players" => new(),
        "opponents" => new(TriggerPlayer.AnOpponent),
        "enchanted" => new(EnchantedPlayer: true),
        _ => null,
    };

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is CantGainLifeDef frame && frame.PrintedText() is not null
            ? new AbilitySourceCall($"WithAbility({frame.SourceIn(new DefinitionSourceWriter(cardName))})") : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => ability is CantGainLifeDef frame ? frame.PrintedText() : null;
}
