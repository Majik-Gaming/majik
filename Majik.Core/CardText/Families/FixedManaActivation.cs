using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>Bind the fixed output row to a permanent's immediate mana activation (CR 602.1, 605.1a, 605.3b).</summary>
internal readonly record struct FixedManaActivation(string Output, string? Price, bool Tap, string? Sacrifice, bool Once,
    CostDef? MaterialCost = null)
{
    internal const string Add = ": Add ";
    private static readonly string Limit = " " + ActivationRestrictionText.Print(TimingDef.OncePerTurn);
    private static readonly Regex PriceSymbols = new(@"^(?:\{[1-9][0-9]*\})?(?:\{[WUBRGC]\})*\z", RegexOptions.CultureInvariant);

    internal static FixedManaActivation? Read(string text, CardEntity? card)
    {
        var cut = text.IndexOf(Add, StringComparison.Ordinal);
        if (cut <= 0 || !text.EndsWith('.')) return null;

        var once = text.EndsWith(Limit, StringComparison.Ordinal);
        var end = once ? text.Length - Limit.Length : text.Length;
        if (FixedManaOutputRow.Read(text[(cut + Add.Length)..(end - 1)]) is not { } output) return null;
        string? price = null;
        string? sacrifice = null;
        CostDef? material = null;
        var tap = false;
        foreach (var cost in text[..cut].Split(", "))
        {
            if (price is null && IsPrice(cost)) price = cost;
            else if (!tap && cost == "{T}") tap = true;
            else if (sacrifice is null && card is not null && IsPermanent(card) && cost.StartsWith("Sacrifice ", StringComparison.Ordinal)
                && Grammar.Engine.Start(card).Read<CostDef.SacrificeSelf>(NodeKind.Cost, new Phrase(cost, card))
                    is { PrintedReference: { } self }) sacrifice = self;
            else if (material is null && (card is null || IsPermanent(card)) && ReadMaterial(cost, card) is { } choice)
                material = choice;
            else return null;
        }

        var activation = new FixedManaActivation(output, price, tap, sacrifice, once, material);
        return activation.Print() == text ? activation : null;
    }

    internal static bool IsPermanent(CardEntity card) =>
        LineText.HasOneFace(card) && !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery");

    internal static bool IsPrice(string price) =>
        price.Length > 0 && PriceSymbols.IsMatch(price) && ManaCostFamily.IsFixedCost(price);

    private static CostDef? ReadMaterial(string text, CardEntity? card)
    {
        var phrase = new Phrase(text, card);
        if (text.StartsWith("Tap ", StringComparison.Ordinal)) return TapPermanentsCostFamily.Read(phrase, resolving: false);
        return text.StartsWith("Sacrifice ", StringComparison.Ordinal)
            && Grammar.Engine.Start(card).Read<CostDef.Sacrifice>(NodeKind.Cost, phrase) is { Group: null } sacrifice
            ? sacrifice : null;
    }

    internal string? Print()
    {
        if (Price is null && Sacrifice is null && MaterialCost is null
            || MaterialCost is not null && (Price is not null || Sacrifice is not null || Once)
            || FixedManaOutputRow.Print(Output) is not { } printed) return null;
        var costs = new List<string>(3);
        if (Price is not null) costs.Add(Price);
        if (Tap) costs.Add("{T}");
        if (Sacrifice is not null) costs.Add("Sacrifice " + Sacrifice);
        if (MaterialCost is CostDef.Sacrifice sacrifice) costs.Add("Sacrifice " + sacrifice.Noun);
        if (MaterialCost is CostDef.TapPermanents tap) costs.Add("Tap " + tap.Object);
        return string.Join(", ", costs) + Add + printed + "." + (Once ? Limit : "");
    }

    internal TapManaDef Define() => new(new Seq<string>(FixedManaOutputRow.Options(Output).Select(LineText.Symbols)),
        Price is null ? null : new CostDef.Mana(Price), SacrificeSelf: Sacrifice is not null, Tap: Tap, OnceEachTurn: Once,
        MaterialCost: MaterialCost);

    internal static string Write(TapManaDef mana, string? material = null)
    {
        var options = string.Join(", ", mana.Outputs.Select(DefinitionLiterals.Literal));
        var price = mana.Price is null ? "" : $", new CostDef.Mana({DefinitionLiterals.Literal(mana.Price.Cost)})";
        return $"WithAbility(new TapManaDef(Seq.Of({options}){price}"
            + (mana.SacrificeSelf ? ", SacrificeSelf: true" : "")
            + (mana.Tap ? "" : ", Tap: false")
            + (mana.OnceEachTurn ? ", OnceEachTurn: true" : "")
            + (material is null ? "" : $", MaterialCost: {material}") + "))";
    }

    internal static string OutputOf(TapManaDef mana) => FixedManaOutputRow.ParametersOf(mana.Outputs.Select(LineText.Letters).ToArray());

    internal static bool CanWrite(TapManaDef mana)
    {
        if (mana.Price is { } price && !IsPrice(price.Cost)) return false;
        var activation = new FixedManaActivation(OutputOf(mana), mana.Price?.Cost, mana.Tap,
            mana.SacrificeSelf ? "this permanent" : null, mana.OnceEachTurn);
        return activation.Print() is not null && mana.Equals(activation.Define());
    }
}
