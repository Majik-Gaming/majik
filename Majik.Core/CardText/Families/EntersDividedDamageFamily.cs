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
    private static readonly string Any = Division + TargetSpec.AnyNumberOfCreaturesOrPlaneswalkers.Description + ".";
    private const string Opposing = " your opponents control";
    private static readonly string Opponents = Any[..^1] + Opposing + ".";

    protected override IReadOnlyList<string> RequiredWords { get; } = [Division];

    public EntersDividedDamageFamily() : base(FamilyName, "CR 603.6a", "CR 107.1c", "CR 603.3d", "CR 601.2d", "CR 608.2b") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349218853" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || card is not { Faces.Count: 0, Layout: null or "normal" }
            || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")) return null;
        var at = text.IndexOf(Action, StringComparison.Ordinal);
        if (at <= 5 || !text.StartsWith("When ", StringComparison.Ordinal)) return null;
        var self = text[5..at];
        if (!SelfReference.IsWholeReference(self, card)) return null;
        var opponents = text.EndsWith(Opponents, StringComparison.Ordinal);
        var ending = opponents ? Opponents : Any;
        var start = at + Action.Length;
        if (text.Length <= start + ending.Length || !text.EndsWith(ending, StringComparison.Ordinal)) return null;
        var amount = PositiveAmount(text[start..^ending.Length]);
        return amount is { } n ? new LineReading(Name, Parameter(n, opponents), self) : null;
    }

    protected override string SelfOf(CardEntity? card) => card?.Name ?? OwnName;

    // Keep the existing citation for the older, opposing-only shape.
    private const string All = ";all";

    private static string Parameter(int amount, bool opponents) =>
        DefinitionLiterals.Number(amount) + (opponents ? "" : All);

    private static (int Amount, bool Opponents)? Divide(LineReading reading)
    {
        var opponents = !reading.Parameters.EndsWith(All, StringComparison.Ordinal);
        return reading is { Self.Length: > 0, Rest: null }
            && PositiveAmount(opponents ? reading.Parameters : reading.Parameters[..^All.Length]) is { } amount
                ? (amount, opponents) : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        Divide(reading) is { } choice ? "When " + reading.Self + Action + DefinitionLiterals.Number(choice.Amount)
            + (choice.Opponents ? Opponents : Any) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Divide(reading) is { } choice ? Seq.Of<AbilityDef>(Frame(reading.Self!, choice.Amount, choice.Opponents)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TriggeredAbilityDef
            {
                When: TriggerDef.EntersSelf { PrintedReference: { } own },
                Effect: EffectDef.DivideDamage { Amount: QuantityDef.Fixed { Value: > 0 } damage },
            } frame || own != cardName && own != "this creature"
            || frame != Frame(own, damage.Value, true) && frame != Frame(own, damage.Value, false)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }

    private static TriggeredAbilityDef Frame(string own, int amount, bool opponents) =>
        new(new TriggerDef.EntersSelf(own), new EffectDef.DivideDamage(0, new QuantityDef.Fixed(amount)),
            Seq.Of(opponents ? TargetSpec.AnyNumberOfCreaturesOrPlaneswalkersOpponentsControl
                : TargetSpec.AnyNumberOfCreaturesOrPlaneswalkers));

    private static int? PositiveAmount(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
        && amount > 0 && text == DefinitionLiterals.Number(amount) ? amount : null;
}
