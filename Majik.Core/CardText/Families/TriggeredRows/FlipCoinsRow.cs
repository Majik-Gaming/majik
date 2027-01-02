using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A call or a face test and its own immediate instructions (CR 608.2c, 705.2). All targets of all arms
/// are declared before the spell or ability resolves (CR 601.2c, 602.2b, 603.3d).</summary>
internal sealed class FlipCoinsRow : TriggerInstructionRow
{
    private const string YouFlip = "flip a coin";
    private const string PerWin = "flip three coins. For each flip you win, ";
    private const string PlayerFlips = "that player flips a coin";

    private static readonly (string Words, CoinOutcome Outcome)[] Conditions =
    [
        ("If you win the flip, ", CoinOutcome.Win),
        ("If you lose the flip, ", CoinOutcome.Loss),
        ("If they win the flip, ", CoinOutcome.Win),
        ("If they lose the flip, ", CoinOutcome.Loss),
        ("If it comes up heads, ", CoinOutcome.Heads),
        ("If it comes up tails, ", CoinOutcome.Tails),
    ];

    internal override string Id => "flip-coins";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.FlipCoins),
        InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation | InstructionHost.TriggerMode,
        [YouFlip, PlayerFlips]);
    internal override bool Records(EffectDef effect) => effect is EffectDef.FlipCoins;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.FlipCoins flip
        && (flip.Count is QuantityDef.Fixed { Value: 1 } || flip.TokensPerWin() is not null);

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        MayBeOptional(effect)
        || trigger is TriggerDef.AttacksSelf { While: null } && condition is null;

    internal override bool MatchesExposed(EffectDef effect) =>
        effect is EffectDef.FlipCoins { Count: QuantityDef.Fixed { Value: 1 } };

    internal override bool MayBeOptional(EffectDef effect) =>
        effect is not EffectDef.FlipCoins flip || flip.TokensPerWin() is null;
    internal override bool Joins(EffectDef effect) => false;
    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets)
    {
        var declared = new HashSet<int>();
        foreach (var arm in ((EffectDef.FlipCoins)effect).Clauses)
            if (!TakesArm(arm.Effect, targets, declared)) return false;
        return declared.Count == targets.Count;
    }

    private static bool TakesArm(EffectDef effect, IReadOnlyList<TargetSpec> targets, HashSet<int> declared)
    {
        if (effect is EffectDef.Instructions joined)
            return joined.Steps.All(step => TakesArm(step, targets, declared));
        if (effect.JoinedTargetSlot is not { } slot) return true;
        if (slot < 0 || slot >= targets.Count) return false;
        var local = JoinedTargets.Local(effect);
        if (TriggerProduct.InstructionOf(local) is { } row && !JoinedInstructionSteps.TakesSlot(row, local, targets[slot]))
            return false;
        declared.Add(slot);
        return true;
    }
    internal override bool UsesControllerAlone(EffectDef effect) => Needs(effect) == TriggerOffer.None;

    internal override TriggerOffer Needs(EffectDef effect)
    {
        var flip = (EffectDef.FlipCoins)effect;
        var needs = flip.EventAmountNeeds;
        if (flip.Flipper is Drawers.TriggeringPlayer) needs |= TriggerOffer.Player;
        foreach (var clause in flip.Clauses)
            needs |= NeedsOf(clause.Effect);
        return needs;
    }

    private static TriggerOffer NeedsOf(EffectDef effect)
    {
        if (effect is EffectDef.Instructions joined)
            return joined.Steps.Aggregate(TriggerOffer.None, (offers, step) => offers | NeedsOf(step));
        if (effect is EffectDef.Destroy { Who: Affected.TriggeringPermanent { PrintedReference: "that creature" } })
            return TriggerOffer.BattlefieldCreature;
        return TriggerProduct.InstructionOf(JoinedTargets.Local(effect)) is { } row
            ? row.Needs(JoinedTargets.Local(effect)) : effect.EventAmountNeeds;
    }

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (phrase.Text.StartsWith(PerWin, StringComparison.Ordinal))
            return session.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect,
                    phrase with { Text = phrase.Text[PerWin.Length..], ReadsWinningFlipToken = true })
                is { } tokens && CreatureTokenEffectFamily.IsOneAttackingToken(tokens)
                ? new EffectDef.FlipCoins(new Drawers.You(), QuantityDef.Of(3), true, Seq.Of(new CoinFlipClause(CoinOutcome.Win, tokens)))
                : null;
        // Every triggered line of the pool passes here: turn the others down before anything is built.
        if (!phrase.Text.StartsWith(YouFlip, StringComparison.OrdinalIgnoreCase)
            && !phrase.Text.StartsWith(PlayerFlips, StringComparison.OrdinalIgnoreCase)) return null;
        var words = SliceInfo.Lower(phrase.Text);
        var delimiter = words.IndexOf(". ", StringComparison.Ordinal);
        var head = delimiter < 0 ? words : words[..delimiter];
        Drawers? flipper = head switch
        {
            YouFlip => new Drawers.You(),
            PlayerFlips => new Drawers.TriggeringPlayer(),
            _ => null,
        };
        if (flipper is null) return null;
        var clauses = new List<CoinFlipClause>();
        var local = Grammar.Engine.Start(phrase.Card);
        local.UseTargets(session.Targets);
        var called = true;
        if (delimiter >= 0)
        {
            var remaining = words[(delimiter + 2)..];
            while (remaining.Length > 0)
            {
                var outcome = ReadCondition(remaining, flipper, out var start);
                if (outcome is not { } condition) return null;
                var end = remaining.IndexOf(". If ", start, StringComparison.OrdinalIgnoreCase);
                var arm = remaining[start..(end < 0 ? remaining.Length : end)];
                var calls = condition is CoinOutcome.Win or CoinOutcome.Loss;
                if (clauses.Count == 0) called = calls;
                if (calls != called || clauses.Any(clause => clause.Outcome == condition)
                    || ReadArm(phrase with { Text = arm, AsStep = false }, local) is not { } effect) return null;
                clauses.Add(new(condition, effect));
                if (end < 0) break;
                remaining = remaining[(end + 2)..];
            }
        }

        for (var i = session.Targets.Count; i < local.Targets.Count; i++) session.DeclareTarget(local.Targets[i]);
        return new EffectDef.FlipCoins(flipper, QuantityDef.Of(1), called, new(clauses));
    }

    private static CoinOutcome? ReadCondition(string words, Drawers flipper, out int start)
    {
        foreach (var (head, outcome) in Conditions)
        {
            if (!words.StartsWith(head, StringComparison.OrdinalIgnoreCase)) continue;
            var personal = outcome is CoinOutcome.Win or CoinOutcome.Loss;
            if (personal && head.StartsWith("If they ", StringComparison.Ordinal) != (flipper is Drawers.TriggeringPlayer)) continue;
            start = head.Length;
            return outcome;
        }
        start = 0;
        return null;
    }

    private static EffectDef? ReadArm(Phrase phrase, Grammar.Session session)
    {
        if (phrase.Text.Contains("flip a coin", StringComparison.OrdinalIgnoreCase)) return null;
        return ReadStep(phrase, session)
            ?? OrderedSteps.Read(phrase, session, CoinArmSteps.Instance);
    }

    private static EffectDef? ReadStep(Phrase phrase, Grammar.Session session) => phrase switch
    {
        { Text: "take an extra turn after this one" } => new EffectDef.TakeExtraTurn(),
        _ => TriggerProduct.ReadOwnWords(phrase, session)
            ?? session.Read<EffectDef>(NodeKind.Effect, phrase)
            ?? TurnChangeRows.Read(phrase, session),
    };

    private sealed class CoinArmSteps : IStepReader
    {
        internal static CoinArmSteps Instance { get; } = new();
        public bool ReadsEarlierTargets => true;

        public EffectDef? Read(Phrase phrase, IGrammar grammar) =>
            grammar is Grammar.Session session ? ReadStep(phrase, session) : null;

        public string? Render(EffectDef step, IRenderer renderer) => RenderArm(step, renderer);

        public bool Joins(EffectDef step, IReadOnlyList<TargetSpec> targets) =>
            step is EffectDef.SacrificeSource or EffectDef.Destroy or EffectDef.Untap
                || JoinedInstructionSteps.Trigger.Joins(step, targets);
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (effect is not EffectDef.FlipCoins flip || !Matches(flip)) return null;
        if (flip.TokensPerWin() is { } tokens) return PerWin + renderer.Render(NodeKind.Effect, tokens);
        var named = flip.Flipper is Drawers.TriggeringPlayer;
        if (!named && flip.Flipper is not Drawers.You) return null;
        var words = new List<string> { named ? PlayerFlips : YouFlip };
        foreach (var clause in flip.Clauses)
        {
            if (RenderArm(clause.Effect, renderer) is not { } arm) return null;
            var at = (clause.Outcome, named) switch
            {
                (CoinOutcome.Win, false) => 0,
                (CoinOutcome.Loss, false) => 1,
                (CoinOutcome.Win, true) => 2,
                (CoinOutcome.Loss, true) => 3,
                (CoinOutcome.Heads, _) => 4,
                _ => 5,
            };
            words.Add(Conditions[at].Words + arm);
        }
        return string.Join(". ", words);
    }

    private static string? RenderArm(EffectDef effect, IRenderer renderer)
    {
        if (effect is EffectDef.Instructions joined)
            return OrderedSteps.Render(joined, renderer, CoinArmSteps.Instance);
        if (effect is EffectDef.TakeExtraTurn) return "take an extra turn after this one";
        if (TriggerProduct.RenderOwnWords(effect, renderer) is { } printed) return printed;
        try { return renderer.Render(NodeKind.Effect, effect); }
        catch (InvalidOperationException) { return null; }
    }
}
