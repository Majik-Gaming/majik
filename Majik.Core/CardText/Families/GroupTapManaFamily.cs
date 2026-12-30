using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>"[Group] you control has/have "{T}: Add {G}."": each current member of the group has one tap mana ability of
/// one printed colour or colourless symbol (CR 605.1a, 611.3a, 613.1f), and a creature of the group needs to have been
/// controlled since the turn began to tap it (CR 302.6). The group is the words of <see cref="AffectedGroupFamily"/>,
/// named by card types and subtypes: a group by state (counters, combat, tapped) or by being a token is not read here,
/// and neither is more than one symbol, a choice of colour or a limit on the spending.</summary>
public sealed partial class GroupTapManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "group-tap-mana";

    [GeneratedRegex("^(?<subject>[^\"]+?) (?<verb>has|have) \"\\{T\\}: Add (?<symbol>\\{[^{}]\\})\\.\"$")]
    private static partial Regex Printed();

    public GroupTapManaFamily()
        : base(FamilyName, "CR 109.5", "CR 205.3m", "CR 302.6", "CR 605.1a", "CR 611.3a", "CR 613.1f") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348802659",
            Form = ProofForm.Scenarios,
            Exclusions =
            [
                new(Scenario.LastKnownInformation, "CR 611.3a, 613.1f: only a current battlefield ability grants the mana ability."),
                new(Scenario.Replacement, "CR 613.1f, 614.1: the grant changes what a permanent can do and produces no event."),
            ],
        };

    protected override bool ReadsInsetFaces => true;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")
            || Printed().Match(LineText.Bare(text)) is not { Success: true } line) return null;
        var (symbol, subject) = (line.Groups["symbol"].Value, line.Groups["subject"].Value);
        var reading = new LineReading(Name, symbol + Separator + subject);
        // The reading prints back as this line, so no word of it is dropped or widened.
        return PrintLine(reading) == LineText.Bare(text) && !subject.Contains(',') ? reading : null;
    }

    private const char Separator = ';';

    /// <summary>The symbol and group of a reading, or null when the parameters are not ones this family reads.</summary>
    private static (CostSymbol Symbol, Affected.Each Group)? Parse(string parameters)
    {
        if (parameters.Split(Separator) is not [var symbol, var subject]
            || !CostSymbol.TryParse(symbol, out var cost) || cost.Kind is not (CostSymbolKind.Colored or CostSymbolKind.Colorless)
            || cost.ToString() != symbol || subject.Length == 0) return null;
        var session = Grammar.Engine.Start();
        return session.Read<Affected>(NodeKind.Filter, new Phrase(subject, null)) is Affected.Each group
            && group.Filter is ZoneSelector selector && Reads(selector.Filter)
            && Capitalize(session.Render(NodeKind.Filter, group)) == subject
            ? (cost, group) : null;
    }

    // A group of card types and subtypes the controller controls, with an optional "other".
    private static bool Reads(ObjectFilter filter)
    {
        var terms = Terms(filter).ToList();
        return terms.Contains(ObjectFilter.YouControl) && terms.All(term => term == ObjectFilter.YouControl
            || term == ObjectFilter.Other || term is ObjectFilter.AnyObject || Names(term));

        static bool Names(ObjectFilter term) => term switch
        {
            ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype => true,
            ObjectFilter.Or(var left, var right) => Names(left) && Names(right),
            _ => false,
        };

        static IEnumerable<ObjectFilter> Terms(ObjectFilter filter) =>
            filter is ObjectFilter.And(var left, var right) ? Terms(left).Concat(Terms(right)) : [filter];
    }

    private static string Capitalize(string words) =>
        words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];

    protected override string? PrintLine(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null } || Parse(reading.Parameters) is not var (cost, group))
            return null;
        var subject = reading.Parameters.Split(Separator)[1];
        return $"{subject} {(group.Distributive ? "has" : "have")} \"{{T}}: Add {cost}.\"";
    }

    private static StaticTapManaGrant Grant(ObjectFilter affected, string symbol) => new(affected, new TapManaDef(Seq.Of(symbol)));

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is not null && Parse(reading.Parameters) is var (cost, group) && group.Filter is ZoneSelector selector
            && QuotedAbility.ReadTapMana($"{{T}}: Add {cost}.", "Artifact") is { } mana
            ? Seq.Of<AbilityDef>(new StaticTapManaGrant(selector.Filter, mana)) : null;

    internal static bool Owns(StaticTapManaGrant grant) =>
        grant.Granted.Outputs is [var symbol] && CostSymbol.TryParse(symbol, out var cost)
        && cost.Kind is CostSymbolKind.Colored or CostSymbolKind.Colorless
        && Reads(grant.Affected) && grant == Grant(grant.Affected, symbol);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not StaticTapManaGrant { Granted.Outputs: [var symbol] } grant || !Owns(grant)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return writer.Filter(grant.Affected) is not { } filter ? null : AbilitySourceCall.Needing(
            $"WithAbility(new StaticTapManaGrant({filter}, new TapManaDef(Seq.Of({DefinitionLiterals.Literal(symbol)}))))",
            ["Majik.Core.Cards.Types", .. writer.Namespaces]);
    }
}
