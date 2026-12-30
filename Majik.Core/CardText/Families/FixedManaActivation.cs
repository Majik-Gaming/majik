using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>Bind the fixed output row to a permanent's immediate mana activation (CR 602.1, 605.1a, 605.3b).</summary>
internal readonly record struct FixedManaActivation(string Output, string? Price, bool Tap, string? Sacrifice, bool Once,
    CostDef? MaterialCost = null, string? Limit = null, bool Exert = false, bool CreatureHaste = false)
{
    internal const string Add = ": Add ";
    private static readonly string OnceWords = " " + ActivationRestrictionText.Print(TimingDef.OncePerTurn);
    internal const string CreatureHasteSentence = " If any of that mana is spent on a creature spell, it gains haste until end of turn.";
    private const string ExertWords = "Exert this land";
    private static readonly Regex EnergyPrice = new(@"^Pay (?<e>(?:\{E\})+)\z", RegexOptions.CultureInvariant);
    private static readonly Regex PriceSymbols = new(@"^(?:\{[1-9][0-9]*\})?(?:\{[WUBRGC]\})*\z", RegexOptions.CultureInvariant);

    internal static FixedManaActivation? Read(string printedLine, CardEntity? card)
    {
        var haste = printedLine.EndsWith(CreatureHasteSentence, StringComparison.Ordinal);
        var text = haste ? printedLine[..^CreatureHasteSentence.Length] : printedLine;
        string? limit = null;
        if (SpendLimitPhrase.Split(text, out var line, out var words))
        {
            if (SpendLimitPhrase.Read(words) is not { } limited) return null;
            // CR 607.2d: a limit to the chosen type reads the choice another line of this card makes.
            if (limited.Only.Spells is Definitions.CostSpellFilter.CreatureOfChosenType
                && (card is null || !AsEntersChoiceFamily.ChoosesOnce(card, AsEntersChoiceFamily.CreatureTypeWords))) return null;
            (text, limit) = (line, words);
        }

        var cut = text.IndexOf(Add, StringComparison.Ordinal);
        if (cut <= 0 || !text.EndsWith('.')) return null;

        var once = text.EndsWith(OnceWords, StringComparison.Ordinal);
        var end = once ? text.Length - OnceWords.Length : text.Length;
        var added = text[(cut + Add.Length)..(end - 1)];
        if ((FixedManaOutputRow.Read(added) ?? CountedManaOutput.Read(added)?.Print()) is not { } output) return null;
        string? price = null;
        string? sacrifice = null;
        CostDef? material = null;
        var tap = false;
        var exert = false;
        foreach (var cost in text[..cut].Split(", "))
        {
            if (price is null && IsPrice(cost)) price = cost;
            else if (!tap && cost == "{T}") tap = true;
            else if (!exert && cost == ExertWords && (card is null || LineText.IsA(card, "Land"))) exert = true;
            else if (sacrifice is null && card is not null && IsPermanent(card) && cost.StartsWith("Sacrifice ", StringComparison.Ordinal)
                && Grammar.Engine.Start(card).Read<CostDef.SacrificeSelf>(NodeKind.Cost, new Phrase(cost, card))
                    is { PrintedReference: { } self }) sacrifice = self;
            else if (material is null && (card is null || IsPermanent(card)) && ReadMaterial(cost, card) is { } choice)
                material = choice;
            else return null;
        }

        var activation = new FixedManaActivation(output, price, tap, sacrifice, once, material, limit, exert, haste);
        return activation.Print() == printedLine ? activation : null;
    }

    internal static bool IsPermanent(CardEntity card) =>
        LineText.HasOneFace(card) && !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery");

    internal static bool IsPrice(string price) =>
        price.Length > 0 && PriceSymbols.IsMatch(price) && ManaCostFamily.IsFixedCost(price);

    /// <summary>"Pay 1 life" (CR 119.4) or "Pay {E}{E}" (CR 107.14).</summary>
    internal static CostDef? ReadResource(string text)
    {
        if (LifeCostFamily.ReadPrice(text, "Pay ") is { Amount: <= 9 } life) return life;
        return EnergyPrice.Match(text) is { Success: true } energy
            ? new CostDef.Energy(energy.Groups["e"].Length / "{E}".Length) : null;
    }

    private static CostDef? ReadMaterial(string text, CardEntity? card)
    {
        if (ReadResource(text) is { } resource) return resource;
        var phrase = new Phrase(text, card);
        if (text.StartsWith("Tap ", StringComparison.Ordinal)) return TapPermanentsCostFamily.Read(phrase, resolving: false);
        return text.StartsWith("Sacrifice ", StringComparison.Ordinal)
            && Grammar.Engine.Start(card).Read<CostDef.Sacrifice>(NodeKind.Cost, phrase) is { Group: null } sacrifice
            ? sacrifice : null;
    }

    internal string? Print()
    {
        var resource = MaterialCost?.ResourcePrice()?.Words;
        var counted = CountedManaOutput.Read(Output);
        // {T} alone is a line of this shape only for limited or counted mana; a plain one is tap-for-mana's.
        var alone = Price is null && Sacrifice is null && MaterialCost is null;
        if ((Exert || CreatureHaste) && (!Exert || !Tap || Price is null || Sacrifice is not null
                || Once || MaterialCost is not null || Limit is not null || counted is not null)
            || alone && (!Tap || Once || Limit is null && counted is null || Output == FixedManaOutputRow.AnyColor && NamesACreatureType(Limit))
            || MaterialCost is not null && (Price is not null || Sacrifice is not null || Once)
            || resource is not null && !Tap
            || Limit is not null && MaterialCost is not null && resource is null
            // A counted line pays {T}, with a mana price or without, and nothing is carried with its mana.
            || counted is not null && (!Tap || MaterialCost is not null || Sacrifice is not null || Once || Limit is not null)
            || (FixedManaOutputRow.Print(Output) ?? counted?.Print()) is not { } printed) return null;
        var costs = new List<string>(3);
        if (Price is not null) costs.Add(Price);
        if (Tap) costs.Add("{T}");
        if (Exert) costs.Add(ExertWords);
        if (Sacrifice is not null) costs.Add("Sacrifice " + Sacrifice);
        if (MaterialCost is CostDef.Sacrifice sacrifice) costs.Add("Sacrifice " + sacrifice.Noun);
        if (MaterialCost is CostDef.TapPermanents tap) costs.Add("Tap " + tap.Object);
        if (resource is not null) costs.Add(resource);
        return string.Join(", ", costs) + Add + printed + "." + (Once ? OnceWords : "")
            + (Limit is null ? "" : SpendLimitPhrase.Sentence(Limit)) + (CreatureHaste ? CreatureHasteSentence : "");
    }

    // "Spend this mana only to cast a Goblin creature spell." of any color is tap-for-mana's shape.
    private static bool NamesACreatureType(string? limit) => limit is not null && limit.StartsWith("cast ", StringComparison.Ordinal)
        && PrintedSpendRestriction.ReadFixedCreatureSpell(limit["cast ".Length..]) is not null;

    internal TapManaDef Define()
    {
        var price = Price is null ? null : new CostDef.Mana(Price);
        if (CountedManaOutput.Read(Output) is { } counted) return new(default, price, Counted: counted.Define());
        var limit = Limit is null ? null : SpendLimitPhrase.Read(Limit);
        return new(new Seq<string>(FixedManaOutputRow.Options(Output).Select(LineText.Symbols)), price,
            SacrificeSelf: Sacrifice is not null, Tap: Tap, OnceEachTurn: Once, MaterialCost: MaterialCost,
            SpendOnly: limit?.Only,
            Rider: CreatureHaste ? new ManaRiderDef.HasteForCreatureSubtype()
                : limit is { Uncounterable: true } ? new ManaRiderDef.SpellCantBeCountered() : null, Exert: Exert);
    }

    internal static string Write(TapManaDef mana, string? material = null)
    {
        var options = string.Join(", ", mana.Outputs.Select(DefinitionLiterals.Literal));
        var price = mana.Price is null ? "" : $", new CostDef.Mana({DefinitionLiterals.Literal(mana.Price.Cost)})";
        material ??= mana.MaterialCost?.ResourcePrice()?.Source;
        return $"WithAbility(new TapManaDef(Seq.Of({options}){price}"
            + (mana.SacrificeSelf ? ", SacrificeSelf: true" : "")
            + (mana.Tap ? "" : ", Tap: false")
            + (mana.OnceEachTurn ? ", OnceEachTurn: true" : "")
            + (mana.Exert ? ", Exert: true" : "")
            + (mana.Rider is ManaRiderDef.HasteForCreatureSubtype { Subtype: null } ? ", Rider: new ManaRiderDef.HasteForCreatureSubtype()" : "")
            + (material is null ? "" : $", MaterialCost: {material}") + SpendLimitPhrase.Arguments(mana) + "))";
    }

    internal static string OutputOf(TapManaDef mana) => FixedManaOutputRow.ParametersOf(mana.Outputs.Select(LineText.Letters).ToArray());

    internal static bool CanWrite(TapManaDef mana)
    {
        var haste = mana.Rider is ManaRiderDef.HasteForCreatureSubtype { Subtype: null };
        if (mana.Price is { } price && !IsPrice(price.Cost) || !haste && SpendLimitPhrase.Arguments(mana) is null) return false;
        var limit = mana.SpendOnly is { } only ? SpendLimitPhrase.WordsOf(only, mana.Rider is not null) : null;
        var activation = new FixedManaActivation(OutputOf(mana), mana.Price?.Cost, mana.Tap,
            mana.SacrificeSelf ? "this permanent" : null, mana.OnceEachTurn,
            mana.MaterialCost is CostDef.Life or CostDef.Energy ? mana.MaterialCost : null, limit, mana.Exert, haste);
        return activation.Print() is not null && mana.Equals(activation.Define());
    }
}
