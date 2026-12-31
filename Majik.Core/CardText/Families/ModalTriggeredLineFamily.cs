using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A triggered event whose instructions are chosen and targeted on announcement (CR 603.3c–d, 700.2).</summary>
public sealed class ModalTriggeredLineFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string Instructions = "instructions;";

    public ModalTriggeredLineFamily() : base("modal-triggered", "CR 603.3c", "CR 603.6c", "CR 700.2", "CR 508.3a", "CR 509.3a",
        "CR 111.10a", "CR 406", "CR 611.2a")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348754113" };
    }

    protected override bool ReadsModalParagraphs => true;
    protected override IReadOnlyList<string> RequiredWords { get; } = ["• "];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed is not { Face: null, IsModal: true } || card.Layout is not (null or "normal")
            || card.Faces.Count != 0 || !LineText.HasOneFace(card)) return null;
        if (ReadInstructions(text, card) is not { } frame || RenderInstructions(text, frame) != text
            || WriteInstructions(frame, card.Name) is null) return null;
        var self = text.Contains(card.Name, StringComparison.Ordinal) ? card.Name
            : TriggeredLineFamily.SelfOfFrame(frame);
        var reading = new LineReading(Name, Instructions + Uri.EscapeDataString(self ?? "") + ";"
            + text.Replace(",", "%2C", StringComparison.Ordinal));
        return PrintLine(reading) == text ? reading : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        Frame(reading) is { } frame ? RenderInstructions(InstructionText(reading), frame) : null;

    private TriggeredAbilityDef? Frame(LineReading reading, CardEntity? card = null)
    {
        if (reading.Family != Name || reading.Rest is not null
            || !reading.Parameters.StartsWith(Instructions, StringComparison.Ordinal)) return null;
        var end = reading.Parameters.IndexOf(';', Instructions.Length);
        if (end < 0) return null;
        var text = InstructionText(reading);
        var self = Uri.UnescapeDataString(reading.Parameters[Instructions.Length..end]);
        return ReadInstructions(text, card ?? TriggeredLineFamily.Host(self.Length == 0 ? null : self));
    }

    private static string InstructionText(LineReading reading) =>
        reading.Parameters[(reading.Parameters.IndexOf(';', Instructions.Length) + 1)..]
            .Replace("%2C", ",", StringComparison.Ordinal);

    private static TriggeredAbilityDef? ReadInstructions(string text, CardEntity card) =>
        TriggeredFrameFamily.ReadModal(new Phrase(text, card)) is { Effect: EffectDef.Modal modal } frame
            && TriggeredAbilityDef.CanBindModes(modal) ? frame : null;

    private static string RenderInstructions(string text, TriggeredAbilityDef frame)
    {
        var choice = text.IndexOf(", choose ", StringComparison.Ordinal);
        var first = text.IndexOf(ModalAbilityInstructions.Bullet, StringComparison.Ordinal);
        return TriggeredFrameFamily.RenderModalHead(frame) + text[choice..first]
            + string.Concat(((EffectDef.Modal)frame.Effect).Modes.Select(mode => ModalAbilityInstructions.Bullet + mode.Text));
    }

    internal static TriggeredAbilityDef? FrameOf(CardEntity card, PrintedLine line)
    {
        var family = new ModalTriggeredLineFamily();
        return family.Read(card, line) is { } reading ? family.Frame(reading, card) : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading) =>
        Frame(reading, card) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TriggeredAbilityDef frame && ModalAbilityInstructions.Matches(frame) ? WriteInstructions(frame, cardName) : null;

    private static AbilitySourceCall? WriteInstructions(TriggeredAbilityDef frame, string cardName)
    {
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(frame, writer, targetedModes: true) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }
}
