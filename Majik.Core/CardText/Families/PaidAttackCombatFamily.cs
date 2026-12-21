using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A creature's declared attack offers a fixed mana payment for untapping the attacking creatures
/// and inserting an additional combat phase. The payment is made as each firing resolves.</summary>
public sealed class PaidAttackCombatFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "paid-attack-combat";
    private const string Self = "this creature";
    private const string Offer = "Whenever " + Self + " attacks, you may pay ";
    private const string Paid = ". If you do, untap all attacking creatures and after this phase, there is an additional combat phase.";

    public PaidAttackCombatFamily() : base(FamilyName, "CR 118.12", "CR 500.8", "CR 508.3a", "CR 608.2g", "CR 701.26b") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349386449" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || card.Faces.Count != 0 || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")
            || text.Length <= Offer.Length + Paid.Length || !text.StartsWith(Offer, StringComparison.Ordinal)
            || !text.EndsWith(Paid, StringComparison.Ordinal))
            return null;

        var price = text[Offer.Length..^Paid.Length];
        return ManaCostFamily.IsFixedCost(price) ? new LineReading(Name, price) : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        PriceOf(reading) is { } price ? Offer + price + Paid : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PriceOf(reading) is { } price ? Seq.Of<AbilityDef>(Frame(price)) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        Reads(ability) is { } price ? Offer + price + Paid : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (Reads(ability) is null) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf((TriggeredAbilityDef)ability, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces])
            : null;
    }

    private static TriggeredAbilityDef Frame(string price) =>
        new(new TriggerDef.AttacksSelf(Self), new EffectDef.PayForAdditionalCombat(new CostDef.Mana(price)));

    private static string? PriceOf(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null, Parameters: var price } && ManaCostFamily.IsFixedCost(price)
            ? price : null;

    private static string? Reads(AbilityDef ability) =>
        ability is TriggeredAbilityDef { Effect: EffectDef.PayForAdditionalCombat { Price.Cost: var price } } frame
            && ManaCostFamily.IsFixedCost(price) && frame == Frame(price) ? price : null;
}
