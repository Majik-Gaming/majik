using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 509.1a, 611.3a. A printed permission on the creature that blocks.</summary>
public sealed class PrintedSelfBlockingFamily : WholeLineFamily
{
    public const string FamilyName = "printed-self-blocking";
    private const string Prefix = "This creature can block ";
    private const string One = Prefix + "an additional creature each combat.";
    private const string Seven = Prefix + "an additional seven creatures each combat.";
    private const string Unlimited = Prefix + "any number of creatures.";
    public PrintedSelfBlockingFamily() : base(FamilyName, "CR 509.1a", "CR 611.3a") =>
        Info = Info with { Item = "Majik-Gaming/majik#5619" };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        ReadParameters(text) is { } parameters ? new(Name, parameters) : null;

    private static string? ReadParameters(string text) => text switch
    {
        One => "1",
        Seven => "7",
        Unlimited => "unlimited",
        _ => null,
    };

    protected override string? PrintLine(LineReading reading) => reading.Parameters switch
    {
        "1" => One,
        "7" => Seven,
        "unlimited" => Unlimited,
        _ => null,
    };

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is { } line && Frame(line) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    internal static FrameDef? Frame(string line) => ReadParameters(line) switch
    {
        "1" => RuleEffects.AdditionalBlocks(Selector.Source, 1),
        "7" => RuleEffects.AdditionalBlocks(Selector.Source, 7),
        "unlimited" => RuleEffects.UnlimitedBlocks(Selector.Source),
        _ => null,
    };

    internal static void Bind(ICard card, CardEntity entity, ContinuousEffectsService? effects)
    {
        if (effects is null || card is not Permanent permanent || entity.OracleText is not { } text
            || !text.Contains(Prefix, StringComparison.Ordinal)) return;

        var context = new FrameBuildContext(permanent, faceOrdinal: 0, effects);
        foreach (var line in LineSplitter.Lines(text))
        {
            if (line.Section.Kind != SectionKind.None || line.IsModal || Frame(line.Text) is not { } frame) continue;
            context.SourceParagraph = new FaceParagraph(line.Number, line.Text);
            frame.Materialize(context);
        }
    }
}
