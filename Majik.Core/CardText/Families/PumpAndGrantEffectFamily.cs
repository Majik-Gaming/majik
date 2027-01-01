using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>"~ gets +2/+2 and gains trample until end of turn": the two instructions of one sentence about one subject for one
/// duration, in the order printed, each done in full before the next (CR 608.2c). It is a sequence of the nodes
/// of <see cref="PumpEffectFamily"/> and <see cref="GrantEffectFamily"/> with the subject and the duration shared, so a
/// target is read once (CR 115.3). It also reads two pumps of one sentence, a target's and the source's.</summary>
public sealed class PumpAndGrantEffectFamily : INodeFamily<EffectDef.Sequence>
{
    private const string AndAttack = " and " + AttackPermissionEffectFamily.Words;
    private const string ThenAttack = ". It " + AttackPermissionEffectFamily.Words;
    private const string AndSource = " until end of turn and ";

    private static readonly System.Text.RegularExpressions.Regex Printed = EffectPhrases.Compile(
        $@"^(?<s>[^.]+?) (?<v>gets?) (?<p>{EffectPhrases.Pt})/(?<t>{EffectPhrases.Pt}) and (?<w>gains?) (?<k>[^.]+?) (?<d>{EffectPhrases.DurationWords})$");

    public string Id => "effect.pump-and-grant";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.Sequence);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 608.2c", "CR 608.2h", "CR 613.4c", "CR 613.1f", "CR 514.2", "CR 702.3b"],
        Item = SliceInfo.Item,
        Form = ProofForm.Scenarios,
        Exclusions = [new ScenarioExclusion(Scenario.Replacement, "CR 613.1f, 613.4c, 614.1: its two steps are continuous effects (CR 611.1), not events; no replacement effect modifies them")],
    };

    public EffectDef.Sequence? Read(Phrase phrase, IGrammar grammar)
    {
        if (phrase.Text.Contains('"', StringComparison.Ordinal))
            return QuotedTurnChange.Read(phrase, grammar, joined: true) as EffectDef.Sequence;
        if (phrase.Text.EndsWith(AndAttack, StringComparison.Ordinal))
            return grammar.Read<EffectDef.ModifyPt>(NodeKind.Effect, phrase with { Text = phrase.Text[..^AndAttack.Length] })
                is { } pump && CanAppendPermission(pump)
                ? new EffectDef.Sequence(Seq.Of<EffectDef>(pump, new EffectDef.AttackAsThoughNoDefender(pump.Who)))
                : null;
        if (phrase.Text.EndsWith(ThenAttack, StringComparison.Ordinal))
            return ReadPumpAndGrant(phrase with { Text = phrase.Text[..^ThenAttack.Length] }, grammar)?.Steps
                is [EffectDef.ModifyPt first, var grant] && CanAppendPermission(first)
                ? new EffectDef.Sequence(Seq.Of(first, grant, new EffectDef.AttackAsThoughNoDefender(first.Who)))
                : null;
        if (phrase.Text.IndexOf(AndSource, StringComparison.Ordinal) is > 0 and var split
            && ReadTargetAndSource(phrase, grammar, split + AndSource.Length) is { } pair) return pair;
        return ReadPumpAndGrant(phrase, grammar);
    }

    // "Target creature gets -0/-X until end of turn and Drana gets +X/+0 until end of turn": two pumps of one sentence,
    // the target's and then the source's (CR 608.2c, 601.2c).
    private static EffectDef.Sequence? ReadTargetAndSource(Phrase phrase, IGrammar grammar, int second)
    {
        var first = grammar.Read<EffectDef.ModifyPt>(NodeKind.Effect,
            phrase with { Text = phrase.Text[..(second - " and ".Length)] });
        return first is { Who: Affected.Target }
            && grammar.Read<EffectDef.ModifyPt>(NodeKind.Effect, phrase with { Text = phrase.Text[second..] })
                is { Who: Affected.ThisObject } own
                ? new EffectDef.Sequence(Seq.Of<EffectDef>(first, own))
                : null;
    }

    private static bool CanAppendPermission(EffectDef.ModifyPt pump) =>
        pump.Duration == DurationDef.UntilEndOfTurn && AttackPermissionEffectFamily.IsSingular(pump.Who);

    private static EffectDef.Sequence? ReadPumpAndGrant(Phrase phrase, IGrammar grammar)
    {
        if (Printed.Match(phrase.Text) is not { Success: true } m) return null;
        if (EffectPhrases.Subject(grammar, phrase, m.Groups["s"].Value) is not { } who) return null;
        if (!EffectPhrases.Agrees(who, m.Groups["v"].Value, "get") || !EffectPhrases.Agrees(who, m.Groups["w"].Value, "gain")) return null;
        if (EffectPhrases.Duration(grammar, phrase, m.Groups["d"].Value) is not { } duration) return null;
        if (EffectPhrases.Keywords(grammar, phrase, m.Groups["k"].Value) is not { } keywords) return null;
        return EffectPhrases.Pump(grammar, phrase, who, m.Groups["p"].Value, m.Groups["t"].Value, duration) is { } pump
            ? new EffectDef.Sequence(Seq.Of<EffectDef>(pump, new EffectDef.GrantKeywords(who, keywords, duration)))
            : null;
    }

    public string Render(EffectDef.Sequence node, IRenderer renderer)
    {
        if (node.Steps is [.., EffectDef.GrantQuotedThisTurn given])
            return QuotedTurnChange.Render(node.Steps.AsEnumerable().OfType<EffectDef.ModifyPt>().SingleOrDefault(),
                [.. node.Steps.AsEnumerable().OfType<EffectDef.GrantKeywords>().SelectMany(grant => grant.Keywords.AsEnumerable())],
                given, renderer);
        if (node.Steps is [EffectDef.ModifyPt pump, EffectDef.AttackAsThoughNoDefender permission]
            && CanAppendPermission(pump) && pump.Who == permission.Who)
            return renderer.Render(NodeKind.Effect, pump) + AndAttack;
        if (node.Steps is [EffectDef.ModifyPt first, EffectDef.GrantKeywords grant, EffectDef.AttackAsThoughNoDefender last]
            && CanAppendPermission(first) && first.Who == last.Who && Together(first, grant))
            return RenderPumpAndGrant(first, grant, renderer) + ThenAttack;
        if (node.Steps is [EffectDef.ModifyPt change, EffectDef.GrantKeywords keywords] && Together(change, keywords))
            return RenderPumpAndGrant(change, keywords, renderer);
        if (node.Steps is [EffectDef.ModifyPt { Who: Affected.Target } aimed, EffectDef.ModifyPt { Who: Affected.ThisObject } own])
            return renderer.Render(NodeKind.Effect, aimed) + " and " + renderer.Render(NodeKind.Effect, own);
        throw new InvalidOperationException("These instructions do not share a printed pump, grant, or defender permission shape.");
    }

    private static bool Together(EffectDef.ModifyPt pump, EffectDef.GrantKeywords grant) =>
        pump.Who == grant.Who && pump.Duration == grant.Duration;

    private static string RenderPumpAndGrant(EffectDef.ModifyPt pump, EffectDef.GrantKeywords grant, IRenderer renderer) =>
        $"{renderer.Render(NodeKind.Filter, pump.Who)} {EffectPhrases.Verb(pump.Who, "get")} " +
        $"{EffectPhrases.Pair(renderer, pump.Power, pump.Toughness)} and {EffectPhrases.Verb(pump.Who, "gain")} " +
        $"{EffectPhrases.KeywordList(renderer, grant.Keywords)} {renderer.Render(NodeKind.Duration, pump.Duration)}";

    private static readonly System.Text.RegularExpressions.Regex VerbBoundary =
        EffectPhrases.Compile(@"(?:, and |, | and )(?=(?:gets?|gains?|becomes?) )");
    private static readonly System.Text.RegularExpressions.Regex SubjectBoundary =
        EffectPhrases.Compile(@" (?=(?:gets?|gains?|becomes?) )");

    internal static EffectDef.Sequence? ReadColorSequence(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.Contains(" become", StringComparison.Ordinal)) return null;
        const string prefix = "until end of turn, ";
        const string suffix = " until end of turn";
        var first = text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        if (!first && !text.EndsWith(suffix, StringComparison.Ordinal)) return null;
        var sentence = first ? text[prefix.Length..] : text[..^suffix.Length];
        if (SubjectBoundary.Match(sentence) is not { Success: true } boundary) return null;
        var list = sentence[(boundary.Index + 1)..];
        var parts = VerbBoundary.Split(list);
        if (parts.Length is < 2 or > 3 || JoinPredicates(parts) != list) return null;

        // A trial keeps this reader from claiming a target on the failure path.
        var trial = Grammar.Engine.Start(phrase.Card);
        trial.UseTargets(grammar.Targets);
        if (ChangeColorsRow.ReadSubject(phrase, trial, sentence[..boundary.Index]) is not { } who) return null;
        var duration = DurationDef.UntilEndOfTurn;
        var effects = new List<EffectDef>();
        foreach (var part in parts)
        {
            var space = part.IndexOf(' ');
            var verb = part[..space];
            var argument = part[(space + 1)..];
            EffectDef? step = verb switch
            {
                "become" or "becomes" when EffectPhrases.Agrees(who, verb, "become") =>
                    ChangeColorsRow.ReadChange(argument, who, duration) is { } color
                        ? color with { DurationFirst = first } : null,
                "gain" or "gains" when EffectPhrases.Agrees(who, verb, "gain") =>
                    EffectPhrases.Keywords(trial, phrase, argument) is { } keywords
                        ? new EffectDef.GrantKeywords(who, keywords, duration) : null,
                "get" or "gets" when EffectPhrases.Agrees(who, verb, "get") && argument.Split('/') is [var power, var toughness] =>
                    EffectPhrases.Pump(trial, phrase, who, power, toughness, duration),
                _ => null,
            };
            if (step is null) return null;
            effects.Add(step);
        }

        var sequence = new EffectDef.Sequence(new Seq<EffectDef>(effects));
        if (ColorStep(sequence) is null) return null;
        foreach (var target in trial.Targets.Skip(grammar.Targets.Count)) grammar.DeclareTarget(target);
        return sequence;
    }

    internal static EffectDef.ChangeColors? ColorStep(EffectDef.Sequence sequence)
    {
        if (sequence.Steps.Count is < 2 or > 3) return null;
        EffectDef.ChangeColors? colors = null;
        foreach (var step in sequence.Steps)
        {
            if (step is not EffectDef.ChangeColors change) continue;
            if (colors is not null || change.Duration != DurationDef.UntilEndOfTurn) return null;
            colors = change;
        }

        if (colors is null) return null;
        return sequence.Steps.All(step =>
            ReferenceEquals(step, colors)
            || step is EffectDef.GrantKeywords grant && grant.Who == colors.Who && grant.Duration == colors.Duration
            || step is EffectDef.ModifyPt pump && pump.Who == colors.Who && pump.Duration == colors.Duration)
            ? colors : null;
    }

    internal static string RenderColorSequence(EffectDef.Sequence sequence, IRenderer renderer)
    {
        var colors = ColorStep(sequence)!;
        var predicates = sequence.Steps.Select(step => RenderColorSequenceStep(step, colors, renderer)).ToArray();
        var sentence = colors.Who.InstructionWords(renderer) + " " + JoinPredicates(predicates);
        return colors.DurationFirst ? "Until end of turn, " + SliceInfo.Lower(sentence) : sentence + " until end of turn";
    }

    private static string RenderColorSequenceStep(EffectDef step, EffectDef.ChangeColors colors, IRenderer renderer)
    {
        if (step is EffectDef.ModifyPt pump)
            return $"{EffectPhrases.Verb(pump.Who, "get")} {EffectPhrases.Pair(renderer, pump.Power, pump.Toughness)}";
        if (step is EffectDef.GrantKeywords grant)
            return $"{EffectPhrases.Verb(grant.Who, "gain")} {EffectPhrases.KeywordList(renderer, grant.Keywords)}";
        return ChangeColorsRow.Predicate(colors);
    }

    private static string JoinPredicates(string[] parts) => parts is [var first, var last]
        ? first + " and " + last : $"{parts[0]}, {parts[1]}, and {parts[2]}";
}
