using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"[Group] you control has/have "{T}: Add {G}."": each current member of the group has one tap mana ability of
/// one fixed output of colored or colorless mana (CR 605.1a, 611.3a, 613.1f), including multiple pips. A creature of
/// the group needs to have been controlled since the turn began to tap (CR 302.6). The group is the words of
/// <see cref="AffectedGroupFamily"/>, named by card types and subtypes (CR 109.2).</summary>
public sealed partial class GroupTapManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "group-tap-mana";

    [GeneratedRegex("^(?<subject>[^\"]+?) (?:has|have) \"\\{T\\}: Add (?<symbol>(?:" + FixedManaOutputRow.Symbol + ")+)\\.\"$")]
    private static partial Regex Printed();

    [GeneratedRegex("^(?:" + FixedManaOutputRow.Symbol + @")+\z")]
    private static partial Regex FixedOutput();

    protected override IReadOnlyList<string> RequiredWords { get; } = ["{T}: Add "];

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
    private static (string Output, Affected.Each Group)? Parse(string parameters)
    {
        if (parameters.Split(Separator) is not [var output, var subject]
            || !FixedOutput().IsMatch(output) || subject.Length == 0) return null;
        var session = Grammar.Engine.Start();
        return session.Read<Affected>(NodeKind.Filter, new Phrase(subject, null)) is Affected.Each group
            && group.Filter is ZoneSelector selector && Reads(selector.Filter)
            && Capitalize(session.Render(NodeKind.Filter, group)) == subject
            ? (output, group) : null;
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

    internal static bool Owns(StaticTapManaGrant grant) => grant.Granted.Outputs is [var symbol]
        && FixedOutput().IsMatch(symbol) && Reads(grant.Affected) && grant == Grant(grant.Affected, symbol);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not StaticTapManaGrant { Granted.Outputs: [var symbol] } grant || !Owns(grant)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return writer.Filter(grant.Affected) is not { } filter ? null : AbilitySourceCall.Needing(
            $"WithAbility(new StaticTapManaGrant({filter}, new TapManaDef(Seq.Of({DefinitionLiterals.Literal(symbol)}))))",
            ["Majik.Core.Cards.Types", .. writer.Namespaces]);
    }
}
