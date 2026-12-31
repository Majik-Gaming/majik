using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Standing prevention of each matching damage occurrence (CR 611.3a, 615.1, 615.10).</summary>
public sealed partial class StaticDamagePreventionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "static-damage-prevention";
    protected override IReadOnlyList<string> RequiredWords { get; } = ["damage"];

    public StaticDamagePreventionFamily() : base(FamilyName, "CR 611.3a", "CR 615.1", "CR 615.10", "CR 616.1") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360724806" };

    [GeneratedRegex(@"\A[Pp]revent all (?:(?<kind>combat|noncombat) )?damage that would be dealt (?:(?<both>to and dealt by) (?<either>.+)|to (?<to>.+?)(?: by (?<from>.+))?|by (?<from>.+))\.\z")]
    private static partial Regex Passive();

    [GeneratedRegex(@"\A[Pp]revent all (?:(?<kind>combat|noncombat) )?damage that (?<from>.+?) would deal to (?<to>.+)\.\z")]
    private static partial Regex Active();

    [GeneratedRegex(@"\A[Ii]f (?<from>.+?) would deal (?:(?<limit>[1-9][0-9]*) or less )?(?:(?<kind>combat|noncombat) )?damage to (?<to>.+?), prevent (?:(?<allbut>all but )?(?<amount>[1-9][0-9]*) of that damage|(?<all>that damage)|(?<spell>1 damage that spell would deal to that permanent or player))\.\z")]
    private static partial Regex PerSource();

    private const string SharedColor = "Prevent all damage that would be dealt to a creature by another creature if they share a color.";

    private static bool Header(string text) =>
        text.StartsWith("Prevent all ", StringComparison.Ordinal) || text.StartsWith("If ", StringComparison.Ordinal);

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")
            || !Header(text) && !StaticClause.MayHaveGuard(text) && !text.Contains(StaticClause.WordDash, StringComparison.Ordinal)) return null;
        var normalized = Normalised(text, card);
        if (Parse(normalized) is not { } frame || SourceOf(frame, new DefinitionSourceWriter(card.Name)) is null) return null;
        if (frame.Which.From.Kind is DamageEndpointKind.Attached || frame.Which.To.Kind is DamageEndpointKind.Attached)
        {
            var subtype = normalized.Contains("equipped creature", StringComparison.Ordinal) ? "Equipment" : "Aura";
            if (!card.TypeLine.Split(' ').Contains(subtype)) return null;
        }
        return new(Name, normalized.Replace(",", "%2C", StringComparison.Ordinal));
    }

    private static string Text(LineReading reading) => reading.Parameters.Replace("%2C", ",", StringComparison.Ordinal);

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && Parse(Text(reading)) is not null ? Text(reading) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && Parse(Text(reading)) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static StaticDamagePreventionDef? Parse(string text)
    {
        if (!StaticClause.TryStripLabel(text, out var body, out _)) return null;
        if (Header(body) && ReadDamage(body) is { } plain) return plain;
        if (!StaticClause.MayHaveGuard(body)) return null;
        StaticDamagePreventionDef? found = null;
        foreach (var (guard, rest) in StaticClause.SplitGuard(body))
        {
            if (StaticClause.ReadCondition(guard.Words, null) is not { } condition
                || ReadDamage(rest) is not { } frame) continue;
            if (found is not null) return null;
            // The static frame reads its own permanent. The normalized reference carries no printed noun (CR 201.5).
            if (condition is ConditionDef.SourceTapState status) condition = status with { Source = new Affected.ThisObject() };
            found = frame with { Condition = condition };
        }
        return found;
    }

    private static StaticDamagePreventionDef? ReadDamage(string text)
    {
        if (text == SharedColor)
        {
            var creature = ObjectFilter.Is(Cards.Types.CardType.Creature);
            return new(new DamageMatch(new(DamageEndpointKind.Permanent, creature), new(DamageEndpointKind.Filtered, creature))
                { Relation = DamagePairRelation.DifferentAndShareColor });
        }
        var reading = Passive().Match(text);
        if (!reading.Success) reading = Active().Match(text);
        var conditional = !reading.Success;
        if (conditional) reading = PerSource().Match(text);
        if (!reading.Success) return null;

        var both = reading.Groups["both"].Success;
        var fromWords = both ? reading.Groups["either"].Value : reading.Groups["from"].Value;
        var toWords = both ? reading.Groups["either"].Value : reading.Groups["to"].Value;
        if (DamageMatchWords.Source(fromWords) is not { } from || DamageMatchWords.Recipient(toWords) is not { } to) return null;
        if (from.Kind is DamageEndpointKind.BlockingSelf or DamageEndpointKind.BlockedBySelf or DamageEndpointKind.SpellTargetingSelf
            && to.Kind != DamageEndpointKind.Self) return null;
        var kind = reading.Groups["kind"].Value switch
        {
            "combat" => DamageKind.Combat, "noncombat" => DamageKind.Noncombat, _ => DamageKind.Any,
        };
        var match = new DamageMatch(from, to, kind, both);
        if (!conditional) return new(match);
        if (reading.Groups["spell"].Success)
            return from.Kind == DamageEndpointKind.Spell && toWords == "a permanent or player"
                ? new(match, StandingPrevention.UpTo, 1) : null;
        if (reading.Groups["all"].Success)
            return Number(reading.Groups["limit"].Value) is { } limit ? new(match, MaximumDamage: limit) : null;
        if (reading.Groups["limit"].Success || Number(reading.Groups["amount"].Value) is not { } amount) return null;
        return new(match, reading.Groups["allbut"].Success ? StandingPrevention.AllBut : StandingPrevention.UpTo, amount);
    }

    private static int? Number(string digits) =>
        int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) && amount > 0 ? amount : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        var writer = new DefinitionSourceWriter(cardName);
        return ability is StaticDamagePreventionDef frame && SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", ["Majik.Core.Definitions", .. writer.Namespaces]) : null;
    }

    private static string? SourceOf(StaticDamagePreventionDef frame, DefinitionSourceWriter writer)
    {
        var match = DamageMatchWords.WriteSource(frame.Which, writer);
        var condition = frame.Condition is { } test ? writer.Condition(test) : "null";
        if (match is null || condition is null) return null;
        var limit = frame.MaximumDamage is { } max ? DefinitionLiterals.Number(max) : "null";
        return $"new StaticDamagePreventionDef({match}, StandingPrevention.{frame.Prevent}, "
            + $"{DefinitionLiterals.Number(frame.Amount)}, {condition}, {limit})";
    }
}
