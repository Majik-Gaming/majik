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

    internal TriggerInstructionRow? Row(EffectDef step)
    {
        var legacy = _trigger ? TriggerProduct.InstructionOf(step) : null;
        if (legacy is not null) return legacy;
        foreach (var row in JoinedRows)
            if (row.Records(step) && row.MatchesJoined(step)) return row;
        return null;
    }

    public EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (grammar is not Grammar.Session session) return null;
        // Rows with their own words first. The legacy trigger rows retain their precedence.
        return _trigger
            ? TriggerProduct.ReadOwnWords(words, session, TriggerRows)
                ?? grammar.Read<EffectDef>(NodeKind.Effect, words)
                ?? InstructionRows.Read(words, grammar, host, (TriggerOffer)int.MaxValue)
                ?? ReadJoined(words, session)
            : InstructionRows.Read(words, grammar, host, (TriggerOffer)int.MaxValue)
                ?? ReadJoined(words, session)
                ?? TriggerProduct.ReadOwnWords(words, session, ActivationRows)
                ?? grammar.Read<EffectDef>(NodeKind.Effect, words);
    }

    private IReadOnlyList<TriggerInstructionRow> JoinedRows => host switch
    {
        InstructionHost.Trigger => JoinedTriggerRows,
        InstructionHost.Spell => SpellRows,
        _ => ActivationRows,
    };

    internal EffectDef? ReadJoined(Phrase words, IGrammar grammar)
    {
        foreach (var row in JoinedRows)
            if (row.ReadJoined(words, grammar) is { } step) return step;
        return null;
    }

    public string? Render(EffectDef step, IRenderer renderer) =>
        Row(step)?.Render(step, renderer) ?? renderer.Render(NodeKind.Effect, step);

    public bool Joins(EffectDef step, IReadOnlyList<TargetSpec> targets) =>
        _trigger ? JoinedRow.MayJoinIndependently(step) || JoinedRow.HasLegacySpecialStep(step) : Row(step) is not null;

    internal bool Fits(EffectDef.Instructions joined, IReadOnlyList<TargetSpec> targets, TriggerOffer offers)
    {
        if (joined.Steps.Count is < 2 or > 3 || targets.Count > 1 || targets is [{ Max: not 1 }]) return false;
        var addressed = false;
        var saidSource = false;
        foreach (var step in joined.Steps)
        {
            if (Row(step) is not { } row) return false;
            var needs = row.Needs(step, host);
            if (saidSource) needs &= ~TriggerOffer.It;
            if ((needs & ~offers) != 0) return false;
            saidSource = OrderedSteps.Antecedent(step, saidSource ? Referent.Source : Referent.None) == Referent.Source;
            if (row.TakesJoined(step, [])) continue;
            if (addressed || targets.Count == 0 || !row.TakesJoined(step, targets)) return false;
            addressed = true;
        }
        return addressed == (targets.Count == 1);
    }
}
