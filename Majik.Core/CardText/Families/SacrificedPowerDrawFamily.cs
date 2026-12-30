using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Sacrifice one controlled creature as the entire activation cost, then draw its last known power and discard three (CR 602.2b, 608.2c, 608.2h).</summary>
public sealed class SacrificedPowerDrawFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "sacrificed-power-draw";
    private const string Wording = "Sacrifice a creature: Draw cards equal to "
        + ObjectAmountWords.SacrificedCreaturePower + ", then discard three cards.";
    private const string Parameters = "discard-three";

    private static readonly ActivatedAbilityDef Frame = new(
        Seq.Of<CostDef>(new CostDef.Sacrifice(ObjectFilter.Is(CardType.Creature), 1, "a creature")), default,
        new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.Draw(ObjectAmountWords.Read(ObjectAmountWords.SacrificedCreaturePower)!), new EffectDef.Discard(3))),
        TimingDef.AnyTime);

    public SacrificedPowerDrawFamily() : base(FamilyName, "CR 602.2b", "CR 608.2c", "CR 608.2h", "CR 609.3") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349122690" };

    internal static ActivatedAbilityDef? ReadFrame(CardEntity card, PrintedLine printed) =>
        Matches(card, printed, printed.RecordText) && LineText.IsUnconditional(printed) && PrintedLines.Contains(card, printed)
            ? Frame : null;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        Matches(card, printed, text) ? new LineReading(Name, Parameters) : null;

    private static bool Matches(CardEntity card, PrintedLine printed, string text) =>
        text == Wording && printed.Face is null && card is { Faces.Count: 0, Layout: null or "normal" }
        && LineText.IsA(card, "Enchantment");

    protected override string? PrintLine(LineReading reading) => IsReading(reading) ? Wording : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => IsReading(reading) ? Seq.Of<AbilityDef>(Frame) : null;

    private static bool IsReading(LineReading reading) =>
        reading is { Family: FamilyName, Parameters: Parameters, Self: null, Rest: null };

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not ActivatedAbilityDef frame || frame != Frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var cost = ActivationCostSource.Write(frame.Costs[0], cardName, writer.Namespaces);
        return cost is not null && frame.Effect.SourceIn(writer) is { } effect
            ? AbilitySourceCall.Needing($"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({cost}), default,\n            {effect}, TimingDef.AnyTime))",
                [.. writer.Namespaces])
            : null;
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && frame == Frame ? Wording : null;
}
