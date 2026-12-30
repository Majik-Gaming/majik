using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 303.4e, 605.1a, 611.3a, 613.1f. A group or the current host of an attachment gets a tap
/// ability with fixed mana outputs. The bearer and its controller pay the cost and receive the mana.</summary>
public sealed class QuotedManaGrantFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "quoted-mana-grant";
    private const string TapForMana = "{T}: Add ";
    private const string OwnedTokens = "Tokens you control";
    private const string Comma = "%2C";

    public QuotedManaGrantFamily() : base(FamilyName, "CR 303.4e", "CR 302.6", "CR 605.1a", "CR 611.3a", "CR 613.1f") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360590702",
            Form = ProofForm.Scenarios,
            Exclusions =
            [
                new(Scenario.LastKnownInformation, "CR 611.3a: this ability requires a current giver."),
                new(Scenario.Replacement, "CR 613.1f: a grant changes abilities and produces no event."),
            ],
        };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["\"" + TapForMana];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || LineText.IsInstantOrSorcery(card)) return null;
        var line = LineText.Bare(text);
        var open = QuotedAbility.OpeningOf(line);
        if (open <= 1 || line[open - 1] != ' ' || line[^1] != '"' || line.Length <= open + 1) return null;
        var reading = new LineReading(Name, line[..(open - 1)] + ";" + line[(open + 1)..^1]);
        return Parse(reading, card) is not null ? reading : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        Parse(reading) is { } parts ? $"{parts.Head} \"{parts.Quote}\"" : null;

    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", Comma, StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace(Comma, ",", StringComparison.Ordinal), card);

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Parse(reading) is { } parts ? new Seq<AbilityDef>(parts.Bonus.Append(parts.Grant)) : null;

    private sealed record Parts(string Head, string Quote, StaticTapManaGrant Grant, Seq<AbilityDef> Bonus);

    private static Parts? Parse(LineReading reading, CardEntity? card = null)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }
            || reading.Parameters.Split(';') is not [var head, var quote]
            || !quote.StartsWith(TapForMana, StringComparison.Ordinal) || quote.Contains('"', StringComparison.Ordinal))
            return null;

        Seq<AbilityDef> bonus = default;
        var and = head.EndsWith(" and", StringComparison.Ordinal);
        var end = and ? head.IndexOf(" gets ", StringComparison.Ordinal) : head.LastIndexOf(' ');
        if (and && end < 0) end = head.IndexOf(" has ", StringComparison.Ordinal);
        if (end <= 0) return null;
        var subject = head[..end];
        ObjectFilter filter;
        if (StaticRuleSubject.Host(subject) is AttachedToSelector attachment)
        {
            if (card is not null && (!StaticRuleSubject.HasAttachmentType(card, subject) || LineText.IsA(card, "Creature")))
                return null;
            filter = ObjectFilter.AttachedHost & attachment.Filter;
            if (and)
            {
                var words = head[..^" and".Length] + ".";
                var source = new CardEntity { Name = "", TypeLine = subject.StartsWith("Equipped ", StringComparison.Ordinal)
                    ? "Artifact — Equipment" : "Enchantment — Aura", OracleText = words };
                if (QuotedAbility.ReadPermanentLine(source, words) is not { Reading.Family: StaticBonusFamily.FamilyName } read)
                    return null;
                bonus = read.Abilities;
            }
            else if (head[end..] != " has") return null;
        }
        else
        {
            if (and || ReadGroup(subject) is not { Filter: ZoneSelector group } recipients
                || head[end..] != (recipients.Distributive ? " has" : " have")) return null;
            filter = group.Filter;
        }

        if (QuotedAbility.ReadTapMana(quote, StaticGrantFamily.Bearer(filter).TypeLine) is not { } mana) return null;
        var grant = new StaticTapManaGrant(filter, mana);
        return CanWrite(grant) ? new(head, quote, grant, bonus) : null;
    }

    private static Affected.Each? ReadGroup(string subject)
    {
        // A token without a type can be any permanent (CR 111.1). A group of creature tokens is read normally.
        if (subject == OwnedTokens) return new(Selector.Permanents(ObjectFilter.Token & ObjectFilter.YouControl));
        var grammar = Grammar.Engine.Start();
        if (grammar.Read<Affected>(NodeKind.Filter, new Phrase(subject)) is not Affected.Each
            { Filter: ZoneSelector { Filter: var filter } } group || !GroupFilter(filter)) return null;
        var printed = grammar.Render(NodeKind.Filter, group);
        return printed.Length > 0 && char.ToUpperInvariant(printed[0]) + printed[1..] == subject ? group : null;
    }

    private static bool GroupFilter(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var first, var second) => GroupFilter(first) && GroupFilter(second),
        ObjectFilter.Or(var first, var second) => GroupFilter(first) && GroupFilter(second),
        ObjectFilter.AnyObject or ObjectFilter.NotTheSource or ObjectFilter.ControlledByYou
            or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.IsAToken
            or ObjectFilter.WithCounters => true,
        _ => false,
    };

    private static bool CanWrite(StaticTapManaGrant grant) =>
        grant.Granted == new TapManaDef(grant.Granted.Outputs) && grant.Granted.Outputs.Count > 0
        && (grant.Affected is ObjectFilter.And(ObjectFilter.IsTheAttachedHost, _) || GroupFilter(grant.Affected))
        && !GroupTapManaFamily.Owns(grant) && !CounteredCreatureManaFamily.Owns(grant);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not StaticTapManaGrant grant || !CanWrite(grant)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var outputs = string.Join(", ", grant.Granted.Outputs.Select(DefinitionLiterals.Literal));
        return writer.Filter(grant.Affected) is { } filter ? AbilitySourceCall.Needing(
            $"WithAbility(new StaticTapManaGrant({filter}, new TapManaDef(Seq.Of({outputs}))))",
            ["Majik.Core.Cards.Types", .. writer.Namespaces]) : null;
    }
}
