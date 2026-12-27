using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A spell's generic reduction for each distinct opponent its caster attacked this turn.</summary>
public sealed class AttackedOpponentsReductionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "attacked-opponents-reduction";
    private const string Battlefront = "Battlefront — ";

    protected override IReadOnlyList<string> RequiredWords { get; } = [" less to cast for each opponent you attacked this turn."];

    public AttackedOpponentsReductionFamily() : base(FamilyName, "CR 118.7", "CR 207.2c", "CR 508.6", "CR 601.2f", "CR 800.4i") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348809182" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card) ? ReadLine(text, card) : null;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        var battlefront = text.StartsWith(Battlefront, StringComparison.Ordinal);
        var clause = battlefront ? text[Battlefront.Length..] : text;
        return CostModifierFamily.ReadAttackedOpponentsReduction(clause) is { } amount
            ? new(Name, DefinitionLiterals.Number(amount) + (battlefront ? ";Battlefront" : "")) : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        PartsOf(reading) is { } parts
            ? (parts.Battlefront ? Battlefront : "") + CostModifierFamily.PrintAttackedOpponentsReduction(parts.Amount)
            : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PartsOf(reading) is { } parts ? Seq.Of<AbilityDef>(CostModifierFamily.AttackedOpponentsReduction(parts.Amount)) : null;

    private static (int Amount, bool Battlefront)? PartsOf(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }) return null;
        var parts = reading.Parameters.Split(';');
        return (parts is [_] or [_, "Battlefront"])
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var amount) && amount > 0
            && parts[0] == DefinitionLiterals.Number(amount) ? (amount, parts.Length == 2) : null;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is CostModifierDef { Generic: > 0 and var amount, Amount: CostAmount.OpponentsAttackedThisTurn } frame
        && frame == CostModifierFamily.AttackedOpponentsReduction(amount)
            ? AbilitySourceCall.Needing(
                "WithAbility(new CostModifierDef(ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always,\n"
                + $"                CostOperation.Reduce, {DefinitionLiterals.Number(amount)}, Amount: new CostAmount.OpponentsAttackedThisTurn()))")
            : null;
}
