using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>Fixed mana from tapping or sacrificing a selection of permanents (CR 605.1a, 701.21a, 701.26a).</summary>
public sealed class MaterialForManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "material-for-mana";

    public MaterialForManaFamily() : base(FamilyName, "CR 605.1a", "CR 701.21a", "CR 701.26a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350981015" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [FixedManaActivation.Add];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith("Tap ", StringComparison.Ordinal) && !text.StartsWith("Sacrifice ", StringComparison.Ordinal)
            && !text.StartsWith("{T}, ", StringComparison.Ordinal)) return null;
        return FixedManaActivation.Read(text, card) is { MaterialCost: CostDef.Sacrifice or CostDef.TapPermanents, Limit: null }
            ? new LineReading(Name, text.Replace(",", "%2C", StringComparison.Ordinal)) : null;
    }

    private static FixedManaActivation? ActivationOf(LineReading reading) =>
        reading is { Self: null, Rest: null }
            && FixedManaActivation.Read(reading.Parameters.Replace("%2C", ",", StringComparison.Ordinal), null)
                is { MaterialCost: CostDef.Sacrifice or CostDef.TapPermanents, Limit: null } activation ? activation : null;

    protected override string? PrintLine(LineReading reading) => ActivationOf(reading)?.Print();

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && ActivationOf(reading) is { } activation ? Seq.Of<AbilityDef>(activation.Define()) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef { MaterialCost: (CostDef.Sacrifice or CostDef.TapPermanents) and { } material, Rider: null, SpendOnly: null } mana)
            return null;
        var activation = new FixedManaActivation(FixedManaActivation.OutputOf(mana), mana.Price?.Cost, mana.Tap,
            mana.SacrificeSelf ? "this permanent" : null, mana.OnceEachTurn, material);
        if (activation.Print() is not { } printed || FixedManaActivation.Read(printed, null) is not { } roundTrip
            || !roundTrip.Define().Equals(mana)) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        return ActivationCostSource.Write(material, cardName, namespaces) is { } cost
            ? AbilitySourceCall.Needing(FixedManaActivation.Write(mana, cost), [.. namespaces]) : null;
    }
}
