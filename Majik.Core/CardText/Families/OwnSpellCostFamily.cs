using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>The cost of the spell that prints this line (CR 118.7, 601.2f). Read every clause before defining any modifier.</summary>
public sealed partial class OwnSpellCostFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "own-spell-cost";
    protected override IReadOnlyList<string> RequiredWords { get; } = ["costs {", " to cast"];
    protected override bool ReadsInsetFaces => true;
    internal override bool ReadsOrdinarySplitSpells => true;

    public OwnSpellCostFamily() : base(FamilyName, "CR 118.7", "CR 601.2a", "CR 601.2f", "CR 601.2i") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360729096",
    };

    private const string SecondChange = " and {";
    private const string Also = ". It also costs ";
    private const string OwnTurn = "During your turn";

    [GeneratedRegex(@"\A(?:(?<label>[A-Z][^{}:.,\r\n""—]* — ))?(?:(?<before>If .+?|As long as .+?|During your turn), )?(?<self>[Tt]his spell|~) costs (?<mana>\{X\}|(?:\{[1-9][0-9]*\})?(?:\{[WUBRG]\})*) (?<direction>less|more) to cast(?<after>.+)?\.\z")]
    private static partial Regex Clause();

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        var words = card is null || text.Contains("his spell costs ", StringComparison.Ordinal)
            ? text : Normalised(text, card);
        if (CostModifierFamily.ReadSpellReduction(words) is not null) return null;
        // Done records separate citations with commas.
        return Parse(words, card) is null ? null : new(Name, words.Replace(',', '^'));
    }

    protected override string? PrintLine(LineReading reading) =>
        Frames(reading, null) is null ? null : reading.Parameters.Replace('^', ',');

    public override Seq<AbilityDef>? Define(LineReading reading) => Frames(reading, null);

    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading) => Frames(reading, card);

    private static Seq<AbilityDef>? Frames(LineReading reading, CardEntity? card) =>
        reading is { Family: FamilyName, Self: null, Rest: null } ? Parse(reading.Parameters.Replace('^', ','), card) : null;

    internal static Seq<AbilityDef>? Parse(string line, CardEntity? card = null)
    {
        var at = line.IndexOf(Also, StringComparison.Ordinal);
        if (at >= 0)
            return Pair(line[..(at + 1)], "This spell costs " + line[(at + Also.Length)..], card);

        at = line.IndexOf(SecondChange, StringComparison.Ordinal);
        if (at >= 0)
            return Pair(line[..at] + ".", "This spell costs " + line[(at + " and ".Length)..], card);

        return ReadClause(line, card) is { } frame ? Seq.Of<AbilityDef>(frame) : null;
    }

    private static Seq<AbilityDef>? Pair(string first, string second, CardEntity? card) =>
        ReadClause(first, card) is { } a && ReadClause(second, card) is { } b ? Seq.Of<AbilityDef>(a, b) : null;

    private static CostModifierDef? ReadClause(string line, CardEntity? card)
    {
        if (Clause().Match(line) is not { Success: true } match) return null;
        var before = match.Groups["before"].Value;
        var remaining = match.Groups["after"].Value;
        var conditionWords = before.StartsWith("If ", StringComparison.Ordinal) ? before[3..]
            : before.StartsWith("As long as ", StringComparison.Ordinal) ? before[11..] : null;
        var split = remaining.IndexOf(" if ", StringComparison.Ordinal);
        var length = 4;
        if (split < 0)
        {
            split = remaining.IndexOf(" as long as ", StringComparison.Ordinal);
            length = 12;
        }
        if (split >= 0)
        {
            if (before.Length != 0) return null;
            conditionWords = remaining[(split + length)..];
            remaining = remaining[..split];
        }

        CostTargetPrice? targets = null;
        const string targetCondition = "it targets ";
        if (conditionWords?.StartsWith(targetCondition, StringComparison.Ordinal) == true)
        {
            targets = CostTargetWords.Read(conditionWords[targetCondition.Length..], card);
            if (targets is not { Predicate: not null }) return null;
            conditionWords = null;
        }
        if (remaining == " for each target beyond the first")
        {
            if (targets is not null) return null;
            targets = new(Beyond: 1, Strive: match.Groups["label"].Value == "Strive — ");
            remaining = "";
        }
        else if (match.Groups["label"].Value == "Strive — ") return null;

        var bargain = conditionWords == "it's bargained";
        if (bargain && card is not null && !OptionalCastPriceFamily.PrintsBargain(card)) return null;
        ConditionDef? condition = before == OwnTurn ? new ConditionDef.YourTurn() : null;
        if (conditionWords is not null && !bargain)
        {
            condition = ConditionPhrases.Condition(conditionWords, card);
            if (condition is not { AsksOnlyPlayers: true }) return null;
        }

        var mana = match.Groups["mana"].Value;
        QuantityDef? quantity = null;
        if (mana == "{X}")
        {
            const string where = ", where X is ";
            if (!remaining.StartsWith(where, StringComparison.Ordinal)
                || (quantity = CostQuantityWords.Read(remaining[where.Length..], singular: false, card)) is null) return null;
            mana = "{1}";
        }
        else if (remaining.Length != 0)
        {
            const string each = " for each ";
            if (!remaining.StartsWith(each, StringComparison.Ordinal)
                || (quantity = CostQuantityWords.Read(remaining[each.Length..], singular: true, card)) is null) return null;
        }

        if (mana.Length == 0 || char.IsAsciiDigit(mana[1])
            && !int.TryParse(mana.AsSpan(1, mana.IndexOf('}', StringComparison.Ordinal) - 1), out _)) return null;
        var symbols = ManaCost.Parse(mana);
        if (symbols.TotalValue == 0 || !CostTargetWords.PreservesPrice(symbols, mana, targets is not null)) return null;
        return new(ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always,
            match.Groups["direction"].Value == "less" ? CostOperation.Reduce : CostOperation.Increase, symbols.Generic)
        {
            Targets = targets,
            Pips = new(symbols.White, symbols.Blue, symbols.Black, symbols.Red, symbols.Green),
            Quantity = quantity,
            Requirement = condition,
            LinkedAdditionalPrice = bargain ? OptionalPriceKind.Bargain : null,
        };
    }

    internal static CostModifierDef? One(string text) =>
        Parse(text) is { Count: 1 } frames ? frames[0] as CostModifierDef : null;

    internal static string? PrintClause(CostModifierDef cost)
    {
        if (cost.SourceParagraph is { } paragraph && Parse(paragraph.Text) is { } parsed
            && parsed.Contains(cost with { SourceParagraph = null })) return paragraph.Text;

        var mana = new System.Text.StringBuilder();
        var quantity = cost.Quantity;
        var noun = quantity?.CountedNoun(plural: false);
        if (quantity is not null && noun is null) mana.Append("{X}");
        else
        {
            if (cost.Generic > 0) mana.Append('{').Append(DefinitionLiterals.Number(cost.Generic)).Append('}');
            var pips = cost.Pips;
            Pips(pips.White, "{W}"); Pips(pips.Blue, "{U}"); Pips(pips.Black, "{B}");
            Pips(pips.Red, "{R}"); Pips(pips.Green, "{G}");
        }
        var direction = cost.Operation == CostOperation.Reduce ? "less" : "more";
        var subject = cost.Requirement is ConditionDef.YourTurn ? "During your turn, this spell" : "This spell";
        var line = $"{subject} costs {mana} {direction} to cast";
        if (quantity is not null)
        {
            if (noun is not null) line += $" for each {noun}";
            else if (CountQuantityFamily.CountedWords(quantity) is { } value) line += $", where X is {value}";
            else return null;
        }
        if (cost.Requirement is { } need and not ConditionDef.YourTurn)
        {
            var condition = Grammar.Engine.Start().Render(NodeKind.Condition, need);
            line += $" if {char.ToLowerInvariant(condition[0])}{condition[1..]}";
        }
        if (cost.LinkedAdditionalPrice == OptionalPriceKind.Bargain) line += " if it's bargained";
        if (cost.Targets is { } targets)
        {
            if (targets.Beyond is 1)
                line = (targets.Strive ? "Strive — " : "") + line + " for each target beyond the first";
            else if (targets.Predicate is not null)
                line += CostTargetWords.Condition(targets);
            else return null;
        }
        return line + ".";

        void Pips(int n, string word)
        {
            for (var i = 0; i < n; i++) mana.Append(word);
        }
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not CostModifierDef { Lifetime: ModifierLifetime.ThisSpell, Amount: null } cost) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var quantity = cost.Quantity?.SourceIn(writer);
        var condition = cost.Requirement is { } need ? writer.Condition(need) : null;
        if ((quantity is null && cost.Quantity is not null) || (condition is null && cost.Requirement is not null)) return null;

        var members = new List<string>();
        if (cost.Targets is { } target)
        {
            if (CostTargetWords.Source(target, writer) is not { } read) return null;
            members.Add($"Targets = {read}");
        }
        if (cost.Pips is var pips && pips != default)
            members.Add(FormattableString.Invariant($"Pips = new CostPips({pips.White}, {pips.Blue}, {pips.Black}, {pips.Red}, {pips.Green})"));
        if (quantity is not null) members.Add($"Quantity = {quantity}");
        if (condition is not null) members.Add($"Requirement = {condition}");
        if (cost.LinkedAdditionalPrice is { } kind) members.Add($"LinkedAdditionalPrice = OptionalPriceKind.{kind}");
        var values = members.Count == 0 ? "" : $" {{ {string.Join(", ", members)} }}";
        return AbilitySourceCall.Needing(
            $"WithAbility(new CostModifierDef(ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always,\n"
            + $"                CostOperation.{cost.Operation}, {DefinitionLiterals.Number(cost.Generic)}){values})",
            [.. writer.Namespaces]);
    }
}
