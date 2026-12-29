using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 509.1a, 611.3a. A printed permission on the creature that blocks.</summary>
public sealed class PrintedSelfBlockingFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "printed-self-blocking";
    private const string Prefix = "This creature can block ";
    private const string One = Prefix + "an additional creature each combat.";
    private const string Additional = Prefix + "an additional ";
    private const string Ending = " creatures each combat.";
    private const string Unlimited = Prefix + "any number of creatures.";
    public PrintedSelfBlockingFamily() : base(FamilyName, "CR 509.1a", "CR 611.3a") =>
        Info = Info with { Item = "Majik-Gaming/majik#5619" };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        ReadParameters(text) is { } parameters ? new(Name, parameters) : null;

    private static string? ReadParameters(string text) => text switch
    {
        One => "1",
        Unlimited => "unlimited",
        _ => text.StartsWith(Additional, StringComparison.Ordinal) && text.EndsWith(Ending, StringComparison.Ordinal)
            && CardCount.Read(text[Additional.Length..^Ending.Length] + " cards", extended: true) is > 1 and var count
            ? count.ToString(CultureInfo.InvariantCulture) : null,
    };

    protected override string? PrintLine(LineReading reading) => reading.Parameters switch
    {
        "1" => One,
        "unlimited" => Unlimited,
        _ => ParseCount(reading.Parameters) is > 1 and var count && CardCount.Words(count, extended: true) is { } words
            ? Additional + words[..^" cards".Length] + Ending : null,
    };

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is { } line && Frame(line) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    internal static FrameDef? Frame(string line) => ReadParameters(line) switch
    {
        "unlimited" => RuleEffects.UnlimitedBlocks(Selector.Source),
        var count => ParseCount(count) is { } additional ? RuleEffects.AdditionalBlocks(Selector.Source, additional) : null,
    };

    private static int? ParseCount(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > 0 ? count : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability == RuleEffects.UnlimitedBlocks(Selector.Source))
            return AbilitySourceCall.Needing("WithAbility(RuleEffects.UnlimitedBlocks(Selector.Source))", "Majik.Core.Effects", "Majik.Core.Targeting");
        if (ability is RuleEffects.BlockPermission
            { Definition.Parts: [LayerPart.Rule { Change: RuleChange.BlockCapacity(Quantity.Constant(var count)) }] }
            && ability == RuleEffects.AdditionalBlocks(Selector.Source, count))
            return AbilitySourceCall.Needing($"WithAbility(RuleEffects.AdditionalBlocks(Selector.Source, {DefinitionLiterals.Number(count)}))",
                "Majik.Core.Effects", "Majik.Core.Targeting");
        return null;
    }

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
