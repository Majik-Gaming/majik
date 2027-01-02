using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Reads the steps of an ordered instruction with the shared rows. The complete frame checks its offers
/// after all the steps and costs are known (CR 602.2b, 603.3d, 608.2b–c).</summary>
internal sealed class JoinedInstructionSteps(InstructionHost host) : IStepReader
{
    internal static readonly JoinedInstructionSteps Activation = new(InstructionHost.Activation);
    internal static readonly JoinedInstructionSteps Trigger = new(InstructionHost.Trigger);
    internal static readonly JoinedInstructionSteps Spell = new(InstructionHost.Spell);
    public bool ReadsEarlierTargets => true;
    public bool ReadsEarlierControlTarget => true;
    public bool ReadsEarlierPlayers => true;

    private readonly InstructionHost _host = host;
    private readonly bool _trigger = host == InstructionHost.Trigger;

    private static readonly IReadOnlyList<TriggerInstructionRow> TriggerRows =
        [.. TriggerProduct.Instructions.Where(row => row is not JoinedRow and not InsteadIfRow)];
    private static readonly IReadOnlyList<TriggerInstructionRow> ActivationRows =
        [.. InstructionRows.All.Where(row => (row.JoinedHosts & InstructionHost.Activation) != 0)];
    private static readonly IReadOnlyList<TriggerInstructionRow> JoinedTriggerRows =
        [.. InstructionRows.All.Where(row => (row.JoinedHosts & InstructionHost.Trigger) != 0)];
    private static readonly IReadOnlyList<TriggerInstructionRow> SpellRows =
        [.. InstructionRows.All.Where(row => (row.JoinedHosts & InstructionHost.Spell) != 0)];

    internal static bool HasJoin(ReadOnlySpan<char> words) => words.Contains(" and ", StringComparison.Ordinal)
        || words.Contains(", ", StringComparison.Ordinal) || words.Contains(". ", StringComparison.Ordinal);

    private static readonly System.Collections.Immutable.ImmutableArray<string> ActivationWords =
        [.. ActivationRows.Where(row => row is not (DelayedObjectActionRow or TurnChangeActivationRow or LookAssignmentsRow))
            .SelectMany(row => row.JoinedWords).Distinct(StringComparer.Ordinal)];
    private static readonly IReadOnlyList<string> LookWords =
        ActivationRows.Single(row => row is LookAssignmentsRow).JoinedWords;

    /// <summary>Whether the words can be two or more steps of an activation: they open with a step's words
    /// (<see cref="TriggerInstructionRow.JoinedWords"/>), each further sentence does too, and so does what follows a
    /// joiner. It allocates nothing; most lines with a comma or an "and" end here.</summary>
    internal static bool MayJoin(ReadOnlySpan<char> words)
    {
        var permanent = OrderedSteps.HasPermanentRider(words);
        if (!Opens(words) && !(permanent && OpensPermanent(words))) return false;
        var joined = false;
        while (NextJoin(words, out var length) is var at and >= 0)
        {
            var sentence = words[at] == '.';
            words = words[(at + length)..];
            if (words.StartsWith("and ", StringComparison.Ordinal)) words = words[4..];
            if (words.StartsWith("then ", StringComparison.OrdinalIgnoreCase)) words = words[5..];
            if (Opens(words) || permanent && OpensPermanent(words)) joined = true;
            else if (sentence) return false;
        }
        return joined;
    }

    private static int NextJoin(ReadOnlySpan<char> words, out int length)
    {
        for (var i = 0; i < words.Length; i++)
        {
            length = words[i] is ',' or '.' && words[i..] is [_, ' ', ..] ? 2
                : words[i] == ' ' && words[i..].StartsWith(" and ", StringComparison.Ordinal) ? 5 : 0;
            if (length > 0) return i;
        }
        length = 0;
        return -1;
    }

    private static bool OpensPermanent(ReadOnlySpan<char> words) =>
        words.StartsWith("it ", StringComparison.OrdinalIgnoreCase)
        || words.StartsWith("its activated abilities can't be activated", StringComparison.OrdinalIgnoreCase)
        || words.StartsWith("that creature ", StringComparison.OrdinalIgnoreCase)
        || words.StartsWith("tap ", StringComparison.OrdinalIgnoreCase)
        || words.StartsWith("untap ", StringComparison.OrdinalIgnoreCase);

    private static bool Opens(ReadOnlySpan<char> words)
    {
        var step = NextJoin(words, out _) is var end and >= 0 ? words[..end] : words;
        foreach (var known in ActivationWords)
            if (known[0] == ' ' ? step.Contains(known, StringComparison.Ordinal)
                : step.StartsWith(known, StringComparison.OrdinalIgnoreCase)) return true;
        // These rows need more than an opening verb. Include text past the first joiner, which may be inside the step.
        if (words.Contains("until end of turn", StringComparison.OrdinalIgnoreCase)
            && (step.Contains(" gets ", StringComparison.Ordinal) || step.Contains(" gains ", StringComparison.Ordinal)
                || step.Contains(" get ", StringComparison.Ordinal) || step.Contains(" gain ", StringComparison.Ordinal)
                || words.StartsWith("until end of turn, ", StringComparison.OrdinalIgnoreCase))) return true;
        if (words.Contains(" into your hand", StringComparison.Ordinal)
            || words.Contains(" onto the battlefield", StringComparison.Ordinal))
            foreach (var known in LookWords)
                if (step.StartsWith(known, StringComparison.OrdinalIgnoreCase)) return true;
        return DelayedObjectActionRow.HasInstructionWords(step) || step.Length != words.Length
            && DelayedObjectActionRow.HasInstructionWords(words);
    }

    internal TriggerInstructionRow? Row(EffectDef step)
    {
        var local = JoinedTargets.Local(step);
        var legacy = _trigger ? TriggerProduct.InstructionOf(local) : null;
        if (legacy is not null) return legacy;
        foreach (var row in JoinedRows)
            if (row.Records(local) && row.MatchesJoined(local, _host)) return row;
        return null;
    }

    public EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (grammar is not Grammar.Session session) return null;
        // Rows with their own words first. The legacy trigger rows retain their precedence.
        return _trigger
            ? TriggerProduct.ReadOwnWords(words, session, TriggerRows)
                ?? grammar.Read<EffectDef>(NodeKind.Effect, words)
                ?? InstructionRows.Read(words, grammar, _host, (TriggerOffer)long.MaxValue)
                ?? ReadJoined(words, session)
            : InstructionRows.Read(words, grammar, _host, (TriggerOffer)long.MaxValue)
                ?? ReadJoined(words, session)
                ?? TriggerProduct.ReadOwnWords(words, session, ActivationRows)
                ?? grammar.Read<EffectDef>(NodeKind.Effect, words);
    }

    private IReadOnlyList<TriggerInstructionRow> JoinedRows => _host switch
    {
        InstructionHost.Trigger => JoinedTriggerRows,
        InstructionHost.Spell => SpellRows,
        _ => ActivationRows,
    };

    internal EffectDef? ReadJoined(Phrase words, IGrammar grammar)
    {
        foreach (var row in JoinedRows)
            if (row.ReadJoined(words, grammar, _host) is { } step) return step;
        return null;
    }

    public EffectDef? ReadChange(Phrase words, IGrammar grammar) =>
        TurnChangeRows.Read(words, grammar) ?? (_trigger && grammar is Grammar.Session apart
            ? BecomeFormRow.ReadModern(words, apart) : null);

    public string? Render(EffectDef step, IRenderer renderer) =>
        Row(step)?.Render(step, renderer) ?? renderer.Render(NodeKind.Effect, step);

    public bool Joins(EffectDef step, IReadOnlyList<TargetSpec> targets) =>
        _trigger ? JoinedRow.MayJoinIndependently(step) || JoinedRow.HasLegacySpecialStep(step) : Row(step) is not null;

    internal bool Fits(EffectDef.Instructions joined, IReadOnlyList<TargetSpec> targets, TriggerOffer offers)
    {
        if (joined.Steps.Count is < 2 or > 3
            || _host == InstructionHost.Activation && targets is [var first, var second]
                && first == TargetSpec.Player() && second == TargetSpec.Player()
            || targets.Count > 1 && !JoinedTargets.Independent(joined, targets)) return false;
        if (_host != InstructionHost.Trigger
            && targets.Any(target => target.Filter is ZoneSelector { UsesGraveyardEventPlayer: true })) return false;
        if (OrderedSteps.HasPermanentRider(joined))
            return targets is not [{ Max: not 1 }]
                && OrderedSteps.PermanentLayoutFits(joined, targets, step => Joins(step, targets))
                && (offers.HasFlag(TriggerOffer.SourcePermanent)
                    || !joined.Steps.Any(step => OrderedSteps.ChangedPermanent(step) is Affected.ThisObject));
        var addressed = 0;
        var saidSource = false;
        for (var i = 0; i < joined.Steps.Count; i++)
        {
            var step = joined.Steps[i];
            if (Row(step) is not { } row) return false;
            var local = JoinedTargets.Local(step);
            var needs = row.Needs(local, _host);
            if (saidSource) needs &= ~TriggerOffer.It;
            if ((needs & ~offers) != 0) return false;
            saidSource = OrderedSteps.Antecedent(step, saidSource ? Referent.Source : Referent.None) == Referent.Source;
            if (!JoinedTargets.FitsStep(joined, i, row, targets, ref addressed)) return false;
        }
        return addressed == targets.Count;
    }

    internal static bool TakesSlot(TriggerInstructionRow row, EffectDef local, TargetSpec target) =>
        row.TakesJoined(local, [target.Rules.DistinctFromRequest is null ? target
            : target with { Rules = target.Rules with { DistinctFromRequest = null, NotItsSource = true } }]);
}
