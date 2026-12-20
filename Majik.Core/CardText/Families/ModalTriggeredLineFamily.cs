using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Tokens;

namespace Majik.Core.CardText.Families;

/// <summary>A mandatory self-death trigger with one choice between two targetless modes (CR 603.3c, 700.2).
/// The proved partition is two cards playable through your next turn or three Treasure tokens.</summary>
public sealed class ModalTriggeredLineFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string ChooseOne = ", choose one —";
    private const string Bullet = "• ";
    private const string Partition = "dies;exile-two-through-next-turn;three-treasures";

    private static readonly EffectDef.ExileTopForPlay Exile = new(2) { Expiry = ExilePlayExpiry.EndOfYourNextTurn };
    private static readonly EffectDef.CreatePredefinedTokens Treasure = new(QuantityDef.Of(3), PredefinedToken.Treasure);

    public ModalTriggeredLineFamily() : base("modal-triggered", "CR 603.3c", "CR 603.6c", "CR 700.2",
        "CR 111.10a", "CR 406", "CR 611.2a")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348754113" };
    }

    protected override bool ReadsModalParagraphs => true;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed is not { Face: null, IsModal: true } || card.Layout is not (null or "normal") || card.Faces.Count != 0
            || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")
            || printed.Parts is not [var header, var first, var second]
            || !header.Text.EndsWith(ChooseOne, StringComparison.Ordinal)
            || first.Section is not { Kind: SectionKind.Mode, Label: "1" }
            || second.Section is not { Kind: SectionKind.Mode, Label: "2" }) return null;

        var grammar = Grammar.Engine.Start(card);
        if (grammar.Read<TriggerDef.DiesSelf>(NodeKind.Trigger, new Phrase(header.Text[..^ChooseOne.Length])) is not
            { PrintedReference: { } self } || ReadMode<EffectDef.ExileTopForPlay>(first, grammar) != Exile
            || ReadMode<EffectDef.CreatePredefinedTokens>(second, grammar) != Treasure
            || grammar.Targets.Count != 0) return null;

        var reading = new LineReading(Name, Partition, self);
        return PrintLine(reading) == text ? reading : null;
    }

    private static TEffect? ReadMode<TEffect>(LinePart mode, Grammar.Session grammar)
        where TEffect : EffectDef, IEquatable<TEffect>
    {
        var text = mode.Text;
        if (text.Length <= Bullet.Length + 1 || !text.StartsWith(Bullet, StringComparison.Ordinal)
            || !text.EndsWith('.')) return null;
        return grammar.Read<TEffect>(NodeKind.Effect, new Phrase(SliceInfo.Lower(text[Bullet.Length..^1])));
    }

    private bool HasPartition(LineReading reading) =>
        reading.Family == Name && reading.Parameters == Partition && reading.Rest is null;

    protected override string? PrintLine(LineReading reading) => HasPartition(reading)
        ? $"{Grammar.Engine.Start().Render(NodeKind.Trigger, new TriggerDef.DiesSelf(reading.Self))}{ChooseOne}"
            + $" {Bullet}{EffectDef.Modal.ModeText(Exile)} {Bullet}{EffectDef.Modal.ModeText(Treasure)}"
        : null;

    private TriggeredAbilityDef? Frame(LineReading reading) =>
        HasPartition(reading) && !string.IsNullOrWhiteSpace(reading.Self)
            ? new(new TriggerDef.DiesSelf(reading.Self), EffectDef.Modal.ChooseOne(Exile, Treasure)) : null;

    internal static TriggeredAbilityDef? FrameOf(CardEntity card, PrintedLine line)
    {
        var family = new ModalTriggeredLineFamily();
        return family.Read(card, line) is { } reading ? family.Frame(reading) : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TriggeredAbilityDef
            {
                When: TriggerDef.DiesSelf { PrintedReference: not null }, If: null, Optional: false,
                Word: null, Targets.Count: 0, Effect: EffectDef.Modal { Min: 1, Max: 1 } modal,
            } frame || modal.Modes is not [var first, var second] || first.Effect != Exile || second.Effect != Treasure)
            return null;

        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }
}
