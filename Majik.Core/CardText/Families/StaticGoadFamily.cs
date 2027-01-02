using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 611.3a–b, 613.4c, 613.11, 701.15. One static ability goads its Aura's current host or a live group,
/// optionally giving it a power and toughness bonus. A relative power qualifier and other joined clauses need their own proof.</summary>
public sealed class StaticGoadFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string Host = "Enchanted creature";
    private const string FamilyName = "static-goad";

    protected override IReadOnlyList<string> RequiredWords { get; } = [" goaded."];

    public StaticGoadFamily() : base(FamilyName, "CR 303.4", "CR 611.3a", "CR 611.3b", "CR 613.4c", "CR 613.11", "CR 701.15")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985194" };
    }

    private sealed record Parts(string Subject, Selector Affects, (int Power, int Toughness)? Change)
    {
        internal bool Attached => Affects is AttachedToSelector;
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || card.Faces.Count != 0
            || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        var line = LineText.Bare(text);
        var attached = line.StartsWith(Host + " ", StringComparison.Ordinal);
        if (attached && (!TypeLineParser.Parse(card.TypeLine).Subtypes.Contains(CardSubtype.Aura)
            || LineText.IsA(card, "Creature"))) return null;

        var end = attached ? " is goaded." : " are goaded.";
        if (!line.EndsWith(end, StringComparison.Ordinal)) return null;
        var body = line[..^end.Length];
        var verb = attached ? " gets " : " get ";
        var split = body.IndexOf(verb, StringComparison.Ordinal);
        const string join = " and";
        if (split >= 0 && (!body.EndsWith(join, StringComparison.Ordinal)
            || split + verb.Length >= body.Length - join.Length)) return null;
        var parameters = split < 0 ? body : body[..split] + ";" + body[(split + verb.Length)..^join.Length];
        var reading = new LineReading(Name, parameters);
        return PrintLine(reading) == line ? reading : null;
    }

    private static Parts? Parse(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }) return null;
        var split = reading.Parameters.IndexOf(';');
        var subject = split < 0 ? reading.Parameters : reading.Parameters[..split];
        var change = split < 0 ? null : StaticBonusFamily.ParseBonus(reading.Parameters.AsSpan(split + 1));
        if (split >= 0 && change is null) return null;
        if (subject == Host) return new(subject, StaticRuleSubject.Host(Host)!, change);
        if (subject.Length == 0) return null;

        // The shared declaration reader uses bare plurals. The printed "All [subtype]s" is the same live group.
        var all = subject.StartsWith("All ", StringComparison.Ordinal);
        var noun = all ? subject["All ".Length..] : subject;
        if (StaticRuleSubject.Group(noun, attackGroup: true) is not { } group || !CreatureGroup(group.Filter)
            || all && group.Filter is not (ObjectFilter.HasCardSubtype or ObjectFilter.HasCardType)
            || !StaticBonusFamily.GroupTerms.Reads(group.Filter, grantsKeywords: false)) return null;
        return new(subject, group, change);
    }

    private static bool CreatureGroup(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: CardType.Creature } => true,
        ObjectFilter.HasCardSubtype { Subtype: var subtype } => CreatureTypes.IsCreatureType(subtype),
        ObjectFilter.And(var a, var b) => CreatureGroup(a) || CreatureGroup(b),
        ObjectFilter.Or(var a, var b) => CreatureGroup(a) && CreatureGroup(b),
        _ => false,
    };

    protected override string? PrintLine(LineReading reading)
    {
        if (Parse(reading) is not { } parts) return null;
        var goaded = parts.Attached ? "is goaded." : "are goaded.";
        if (parts.Change is not { } change) return $"{parts.Subject} {goaded}";
        var verb = parts.Attached ? "gets" : "get";
        return $"{parts.Subject} {verb} {StaticBonusFamily.Signed(change.Power)}/{StaticBonusFamily.Signed(change.Toughness)} and {goaded}";
    }

    public override Seq<AbilityDef>? Define(LineReading reading) => Parse(reading) is { } parts
        ? Seq.Of<AbilityDef>(RuleEffects.StaticGoad(parts.Affects, parts.Change)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not RuleEffects.GoadDesignation { Characteristics.Count: 0 } goad
            || StaticRuleSubject.Write(goad.Definition.Affects) is not { } selector) return null;
        var bonus = goad.Bonus is { } pt
            ? $", ({DefinitionLiterals.Number(pt.Power)}, {DefinitionLiterals.Number(pt.Toughness)})" : "";
        return AbilitySourceCall.Needing($"WithAbility(RuleEffects.StaticGoad({selector}{bonus}))",
            ["Majik.Core.Cards.Types", "Majik.Core.Effects", "Majik.Core.Targeting", .. TargetSpecSource.NamespacesOf(selector)]);
    }
}
