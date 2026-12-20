using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>On crossing a printed expend threshold, return up to one permanent card from your graveyard to hand.
/// The trigger chooses zero or one target as it goes on the stack (CR 603.3d, 700.14, 608.2b).</summary>
public sealed class ExpendGraveyardReturnFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "expend-graveyard-return";
    private const string TriggerStart = "Whenever you expend ";
    private const string Return = ", return ";
    private const string ToHand = " to your hand.";
    private static readonly ExpendTriggerFamily Expend = new();

    public ExpendGraveyardReturnFamily() : base(FamilyName, "CR 110.4a", "CR 115.6", "CR 400.7", "CR 603.3d", "CR 608.2b", "CR 700.14")
        => Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349059535" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.StartsWith(TriggerStart, StringComparison.Ordinal)
            || !text.EndsWith(ToHand, StringComparison.Ordinal) || card.Faces.Count != 0
            || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        var split = text.IndexOf(Return, StringComparison.Ordinal);
        if (split < TriggerStart.Length || split + Return.Length > text.Length - ToHand.Length
            || GraveyardTargetPhrase.Read(text[(split + Return.Length)..^ToHand.Length]) != GraveyardTargetPhrase.UpToOnePermanent)
            return null;
        return Expend.Read(new Phrase(text[..split], card), Grammar.Engine.Start()) is { } trigger
            ? new LineReading(Name, DefinitionLiterals.Number(trigger.Threshold)) : null;
    }

    protected override string? PrintLine(LineReading reading) => Trigger(reading) is { } trigger ? Print(trigger) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Trigger(reading) is { } trigger
            ? Seq.Of<AbilityDef>(new TriggeredAbilityDef(trigger, new EffectDef.ReturnCardFromGraveyard(0),
                Seq.Of(GraveyardTargetPhrase.UpToOnePermanent)))
            : null;

    private static TriggerDef.Expend? Trigger(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null }
        && int.TryParse(reading.Parameters, NumberStyles.None, CultureInfo.InvariantCulture, out var threshold)
        && threshold > 0 && DefinitionLiterals.Number(threshold) == reading.Parameters ? new(threshold) : null;

    private static string Print(TriggerDef.Expend trigger) => Expend.Render(trigger, Grammar.Engine.Start())
        + Return + GraveyardTargetPhrase.Print(GraveyardTargetPhrase.UpToOnePermanent) + ToHand;

    private static TriggerDef.Expend? OwnedTrigger(AbilityDef ability) => ability is TriggeredAbilityDef
    {
        When: TriggerDef.Expend { Threshold: > 0 } trigger, Effect: EffectDef.ReturnCardFromGraveyard(0),
        Targets: [var target], Word: null, If: null, Optional: false, FunctionsIn: ZoneType.Battlefield,
    } && target == GraveyardTargetPhrase.UpToOnePermanent ? trigger : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        OwnedTrigger(ability) is { } trigger ? Print(trigger) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TriggeredAbilityDef frame || OwnedTrigger(frame) is null) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }
}
