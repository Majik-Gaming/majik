using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

public sealed partial class CostModifierFamily
{
    private const string ColoredOnly = " This effect reduces only the amount of colored mana you pay.";
    private const string Each = " for each ";
    private const string Where = ", where X is ";

    [GeneratedRegex(@"\A(?<subject>.+?) costs? (?<mana>\{X\}|(?:\{[1-9][0-9]*\})?(?:\{[WUBRG]\})*) (?<direction>less|more) to cast(?<count> for each .+|, where X is .+)?\.\z", RegexOptions.CultureInvariant)]
    private static partial Regex BattlefieldPrice();

    [GeneratedRegex(@"\A(?:(?<kind>.+?) )?[Ss]pells(?: with (?<keyword>[a-z][a-z -]*?))?(?: (?<caster>you|your opponents) cast)?(?: (?<qualifier>with mana value [1-9][0-9]* or greater|from your graveyard))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex BattlefieldSubject();

    [GeneratedRegex(@"\AThe (?<ordinal>first|second)(?: (?<kind>.+?))? spell you cast (?<period>each turn|during each of your turns)\z", RegexOptions.CultureInvariant)]
    private static partial Regex BattlefieldOrdinal();

    internal static CostModifierDef? ReadBattlefieldPrice(string text, CardEntity? card = null)
    {
        if (text.Length == 0 || text.Contains('"') || text.StartsWith("This spell ", StringComparison.Ordinal)) return null;

        // A label and a guard are part of the clause; read the same guards as other static abilities.
        if (!StaticClause.TryStripLabel(text, out var clause, out var label)) return null;
        text = clause;
        if (StaticClause.MayHaveGuard(text))
        {
            foreach (var (guard, body) in StaticClause.SplitGuard(text))
                if (StaticClause.ReadCondition(guard.Words, card) is { AsksTheAttack: false, AsksTheEventObject: false } condition
                    && ReadBattlefieldBody(body, card) is { Requirement: null } frame)
                    return frame with { Requirement = condition };
            return null;
        }

        // Keep the established generic controller-only readings and their citations.
        if (label is null && ReadSpellsYouCast(text, out var repeats) is { } old
            && RenderSpellsYouCast(old, repeats) == text) return null;
        return ReadBattlefieldBody(text, card);
    }

    private static CostModifierDef? ReadBattlefieldBody(string line, CardEntity? card)
    {
        const string prefix = "Each spell costs {";
        const string suffixWords = "} more to cast except during its controller's turn.";
        if (line.StartsWith(prefix, StringComparison.Ordinal) && line.EndsWith(suffixWords, StringComparison.Ordinal))
        {
            var digits = line.AsSpan(prefix.Length, line.Length - prefix.Length - suffixWords.Length);
            return !digits.IsEmpty && digits[0] is >= '1' and <= '9'
                && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var tax)
                ? new(ModifierLifetime.Battlefield, AffectedCaster.Any, CostCondition.OutsideCastersTurn, CostOperation.Increase, tax)
                : null;
        }

        var coloredOnly = line.EndsWith(ColoredOnly, StringComparison.Ordinal);
        if (coloredOnly) line = line[..^ColoredOnly.Length];
        var match = BattlefieldPrice().Match(line);
        if (!match.Success) return null;

        var mana = match.Groups["mana"].Value;
        var suffix = match.Groups["count"].Value;
        CostTargetPrice? targets = null;
        if (suffix == " for each target")
        {
            targets = new(Beyond: 0);
            suffix = "";
        }
        QuantityDef? quantity = null;
        if (mana == "{X}")
        {
            if (!suffix.StartsWith(Where, StringComparison.Ordinal) ||
                (quantity = CostQuantityWords.Read(suffix[Where.Length..], singular: false, card)) is null) return null;
            mana = "{1}";
        }
        else if (suffix.Length > 0 &&
            (!suffix.StartsWith(Each, StringComparison.Ordinal) ||
             (quantity = CostQuantityWords.Read(suffix[Each.Length..], singular: true, card)) is null)) return null;

        if (mana.Length == 0 || char.IsAsciiDigit(mana[1])
            && !int.TryParse(mana.AsSpan(1, mana.IndexOf('}', StringComparison.Ordinal) - 1), out _)) return null;
        var price = ManaCost.Parse(mana);
        if (price.TotalValue == 0) return null;

        var reduce = match.Groups["direction"].Value == "less";
        if (coloredOnly && (!reduce || price.Generic != 0)) return null;

        var subject = match.Groups["subject"].Value;
        const string aiming = " that target ";
        var targetAt = subject.IndexOf(aiming, StringComparison.Ordinal);
        var subjectLength = subject.Length;
        if (targetAt >= 0)
        {
            if (targets is not null
                || (targets = CostTargetWords.Read(subject[(targetAt + aiming.Length)..], card)) is null) return null;
            subject = subject[..targetAt];
        }
        if (!CostTargetWords.PreservesPrice(price, mana, targets is not null)) return null;
        var plural = BattlefieldSubject().Match(subject);
        var ordinal = BattlefieldOrdinal().Match(subject);
        if (!plural.Success && !ordinal.Success) return null;
        // Require the printed verb and the number of its subject to agree.
        if (match.Value.AsSpan(subjectLength).StartsWith(" costs ", StringComparison.Ordinal) != ordinal.Success) return null;

        var kind = (plural.Success ? plural : ordinal).Groups["kind"].Value;
        var filter = kind.Length == 0 ? null : ReadBattlefieldKind(kind);
        if (kind.Length > 0 && filter is null) return null;
        if (plural.Groups["keyword"] is { Success: true, Value: var keyword })
        {
            if (!StaticBonusFamily.IsReadKeyword(keyword)) return null;
            var withKeyword = new CostSpellFilter.Keyword(new ObjectFilter.WithKeyword(keyword));
            filter = filter is null ? withKeyword : new CostSpellFilter.Both(filter, withKeyword);
        }
        var who = ordinal.Success ? AffectedCaster.Controller : plural.Groups["caster"].Value switch
        {
            "you" => AffectedCaster.Controller,
            "your opponents" => AffectedCaster.Opponents,
            _ => AffectedCaster.Any,
        };

        CostAmount.SpellsCast? history = null;
        ConditionDef? requirement = null;
        if (ordinal.Success)
        {
            if (quantity is not null) return null;
            var counted = filter switch
            {
                null => CostSpellHistory.Any,
                CostSpellFilter.Type { Value: CardType.Creature } => CostSpellHistory.Creature,
                CostSpellFilter.Either { Left: CostSpellFilter.Type { Value: CardType.Instant },
                    Right: CostSpellFilter.Type { Value: CardType.Sorcery } } => CostSpellHistory.InstantOrSorcery,
                _ => (CostSpellHistory?)null,
            };
            if (counted is not { } known) return null;
            history = new CostAmount.SpellsCast(known, Exactly: ordinal.Groups["ordinal"].Value == "first" ? 0 : 1);
            if (ordinal.Groups["period"].Value == "during each of your turns") requirement = new ConditionDef.YourTurn();
        }

        var qualifier = plural.Groups["qualifier"].Value;
        const string valueHead = "with mana value ";
        const string valueTail = " or greater";
        int? minimumManaValue = null;
        if (qualifier.StartsWith(valueHead, StringComparison.Ordinal))
        {
            if (!int.TryParse(qualifier.AsSpan(valueHead.Length, qualifier.Length - valueHead.Length - valueTail.Length),
                NumberStyles.None, CultureInfo.InvariantCulture, out var minimum)) return null;
            minimumManaValue = minimum;
        }

        return new CostModifierDef(ModifierLifetime.Battlefield, who, CostCondition.Always,
            reduce ? CostOperation.Reduce : CostOperation.Increase, price.Generic, filter, history)
        {
            Targets = targets,
            ColoredOnly = coloredOnly,
            Pips = new(price.White, price.Blue, price.Black, price.Red, price.Green),
            Quantity = quantity,
            Requirement = requirement,
            MinimumManaValue = minimumManaValue,
            From = qualifier == "from your graveyard" ? ZoneType.Graveyard : null,
        };
    }

    private static CostSpellFilter? ReadBattlefieldKind(string words)
    {
        if (ReadSpellNounWords(words, eachSpell: false, out _) is { } current) return current;
        foreach (var join in new[] { " spells and ", " and ", " or " })
        {
            var at = words.IndexOf(join, StringComparison.Ordinal);
            if (at >= 0 && ReadBattlefieldKind(words[..at]) is { } left
                && ReadBattlefieldKind(words[(at + join.Length)..]) is { } right)
                return new CostSpellFilter.Either(left, right, join != " or ");
        }
        return ReadCardWords(char.ToLowerInvariant(words[0]) + words[1..]);
    }
}

/// <summary>CR 109.5, 118.7, 601.2f. A permanent's static increase or reduction of the cost of another spell.</summary>
public sealed class BattlefieldSpellPriceFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "battlefield-spell-price";
    protected override IReadOnlyList<string> RequiredWords { get; } = [" cost", " to cast"];

    public BattlefieldSpellPriceFamily() : base(FamilyName, "CR 109.5", "CR 118.7", "CR 601.2f", "CR 601.2i") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348938527",
    };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        ReadPrice(text, card);

    private LineReading? ReadPrice(string text, CardEntity? card)
    {
        if (card is not null && text.Contains(" that target ", StringComparison.Ordinal))
            text = Normalised(text, card);
        return CostModifierFamily.ReadBattlefieldPrice(text, card) is not null
            ? new(Name, text.Replace(',', '^'), text.Contains('~') ? card?.Name : null)
            : null;
    }

    protected override string? PrintLine(LineReading reading) => Frame(reading, null) is not null
        ? reading.Parameters.Replace('^', ',') : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => DefineOnCard(reading, null);

    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading) => DefineOnCard(reading, card);

    private static Seq<AbilityDef>? DefineOnCard(LineReading reading, CardEntity? card) =>
        Frame(reading, card) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static CostModifierDef? Frame(LineReading reading, CardEntity? card) =>
        reading is { Family: FamilyName, Rest: null }
            ? CostModifierFamily.ReadBattlefieldPrice(reading.Parameters.Replace('^', ','), card) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not CostModifierDef { Lifetime: ModifierLifetime.Battlefield,
                SourceParagraph: null, PaidPrice: null } cost || cost.EachSpell) return null;

        var writer = new DefinitionSourceWriter(cardName);
        var filter = cost.Filter is { } noun ? SpellCostReductionFamily.SourceOf(noun, writer.Namespaces) : "null";
        var quantity = cost.Quantity?.SourceIn(writer);
        var need = cost.Requirement switch
        {
            ConditionDef.StaticStatus status => $"new ConditionDef.StaticStatus(StaticStatusKind.{status.Status})",
            { } requirement => writer.Condition(requirement),
            _ => null,
        };
        if (filter is null || quantity is null && cost.Quantity is not null || need is null && cost.Requirement is not null)
            return null;

        var amount = cost.Amount switch
        {
            null => "null",
            CostAmount.SpellsCast { Exactly: { } exactly } tally =>
                $"new CostAmount.SpellsCast(CostSpellHistory.{tally.History}, Exactly: {DefinitionLiterals.Number(exactly)})",
            _ => null,
        };
        if (amount is null) return null;

        var members = new List<string>();
        if (cost.Targets is { } target)
        {
            if (CostTargetWords.Source(target, writer) is not { } read) return null;
            members.Add($"Targets = {read}");
        }
        if (cost.Pips is var pips && pips != default)
            members.Add(FormattableString.Invariant($"Pips = new CostPips({pips.White}, {pips.Blue}, {pips.Black}, {pips.Red}, {pips.Green})"));
        if (cost.ColoredOnly) members.Add("ColoredOnly = true");
        if (need is not null) members.Add($"Requirement = {need}");
        if (quantity is not null) members.Add($"Quantity = {quantity}");
        if (cost.MinimumManaValue is { } minimum) members.Add($"MinimumManaValue = {DefinitionLiterals.Number(minimum)}");
        if (cost.From is { } zone) members.Add(writer.Using("Majik.Core.Zones", $"From = ZoneType.{zone}"));
        var values = members.Count == 0 ? "" : $" {{ {string.Join(", ", members)} }}";

        // Preserve the generated form of the frames the established writer can round-trip.
        if (cost.Filter is { } existing && SpellCostReductionFamily.UsesEstablishedForm(cost, existing)) return null;

        return AbilitySourceCall.Needing(
            $"WithAbility(new CostModifierDef(ModifierLifetime.Battlefield, AffectedCaster.{cost.Caster}, CostCondition.{cost.Condition},\n"
            + $"                CostOperation.{cost.Operation}, {DefinitionLiterals.Number(cost.Generic)}, {filter}, {amount}){values})",
            [.. writer.Namespaces]);
    }
}
