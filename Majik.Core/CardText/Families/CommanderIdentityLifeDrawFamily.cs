using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A land's "{3}, {T}, Pay life equal to the number of colors in your commanders' color identity: Draw a card."
/// The payer uses their commanders' combined starting identity (CR 903.4, 702.124c) and pays all costs
/// before the ability resolves and draws (CR 602.2b, 119.4). The reader requires the complete line and all three printed costs.</summary>
public sealed class CommanderIdentityLifeDrawFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "commander-identity-life-draw";
    private const string Printed = "{3}, {T}, Pay life equal to the number of colors in your commanders' color identity: Draw a card.";
    private const string Parameters = "{3};1";

    public CommanderIdentityLifeDrawFamily() : base(FamilyName, "CR 903.4", "CR 702.124c", "CR 602.2b", "CR 119.4", "CR 119.8") =>
        Info = Info with { Item = "Majik-Gaming/majik#5003" };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text == Printed && card is not null && LineText.HasOneFace(card) && LineText.IsA(card, "Land")
            && LineText.UnconditionalParagraph(card, text) is { Face: null }
            ? new LineReading(Name, Parameters) : null;

    protected override string? PrintLine(LineReading reading) => IsReading(reading) ? Printed : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => IsReading(reading) ? Seq.Of<AbilityDef>(Frame) : null;

    private static bool IsReading(LineReading reading) =>
        reading is { Family: FamilyName, Parameters: Parameters, Self: null, Rest: null };

    private static readonly ActivatedAbilityDef Frame = new(
        Seq.Of<CostDef>(new CostDef.Mana("{3}"), new CostDef.TapSelf(), new CostDef.LifeForCommanderIdentity()),
        default, new EffectDef.Draw(QuantityDef.Of(1)), TimingDef.AnyTime);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not ActivatedAbilityDef frame || frame != Frame) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        var costs = string.Join(", ", frame.Costs.Select(cost => ActivationCostSource.Write(cost, cardName, namespaces)));
        return new AbilitySourceCall($"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({costs}), default, "
            + "new EffectDef.Draw(QuantityDef.Of(1)), TimingDef.AnyTime))");
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && frame == Frame ? Printed : null;
}
