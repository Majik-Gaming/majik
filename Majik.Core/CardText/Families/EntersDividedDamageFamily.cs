using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The named entrant divides fixed damage as its trigger goes on the stack (CR 603.3d, 601.2d).</summary>
public sealed class EntersDividedDamageFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "enters-divided-damage";
    private const string Action = " enters, it deals ";
    private const string Division = " damage divided as you choose among ";
    private static readonly TargetSpec Recipients = TargetSpec.AnyNumberOfCreaturesOrPlaneswalkersOpponentsControl;
    private static readonly string Ending = Division + Recipients.Description + ".";

    public EntersDividedDamageFamily() : base(FamilyName, "CR 603.6a", "CR 107.1c", "CR 603.3d", "CR 601.2d", "CR 608.2b") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349218853" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || card is not { Faces.Count: 0, Layout: null or "normal" }
            || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")) return null;
        var prefix = "When " + card.Name + Action;
        if (text.Length <= prefix.Length + Ending.Length
            || !text.StartsWith(prefix, StringComparison.Ordinal) || !text.EndsWith(Ending, StringComparison.Ordinal)) return null;
        var amount = text[prefix.Length..^Ending.Length];
        return PositiveAmount(amount) is not null ? new LineReading(Name, amount, card.Name) : null;
    }

    protected override string SelfOf(CardEntity? card) => card?.Name ?? OwnName;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: { Length: > 0 } own, Rest: null } && PositiveAmount(reading.Parameters) is not null
            ? "When " + own + Action + reading.Parameters + Ending : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null && PositiveAmount(reading.Parameters) is { } amount
            ? Seq.Of<AbilityDef>(Frame(reading.Self!, amount)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TriggeredAbilityDef
            {
                When: TriggerDef.EntersSelf { PrintedReference: { } own },
                Effect: EffectDef.DivideDamage { Amount: QuantityDef.Fixed { Value: > 0 } damage },
            } frame || own != cardName || frame != Frame(own, damage.Value)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }

    private static TriggeredAbilityDef Frame(string own, int amount) =>
        new(new TriggerDef.EntersSelf(own), new EffectDef.DivideDamage(0, new QuantityDef.Fixed(amount)), Seq.Of(Recipients));

    private static int? PositiveAmount(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
        && amount > 0 && text == DefinitionLiterals.Number(amount) ? amount : null;
}
