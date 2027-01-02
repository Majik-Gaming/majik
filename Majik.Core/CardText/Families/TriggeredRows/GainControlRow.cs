using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 608.2b–c, 611.2a–b. The controller takes a single permanent for the stated duration.</summary>
internal sealed class GainControlRow : TriggerInstructionRow
{
    internal const string Partition = "gain-control";
    internal const string Prefix = "gain control of ";
    private const string TurnEnd = " until end of turn";
    private const string Conditional = " for as long as ";
    private const InstructionHost Hosts = InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;

    internal override string Id => Partition;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.GainControl), Hosts, [Prefix]);
    internal override bool ReservesLegacyRecords => false;
    internal override bool Records(EffectDef effect) => effect is EffectDef.GainControl;
    internal override bool Matches(EffectDef effect) => MatchesExposed(effect);
    internal override bool MatchesExposed(EffectDef effect) =>
        effect is EffectDef.GainControl { Recipient: Drawers.You,
            Who: Affected.Target { Distributive: false, JoinedSource: null } or Affected.TriggeringPermanent } control
        && (control.Duration is null or DurationDef.Conditional || control.Duration == DurationDef.UntilEndOfTurn);

    internal override InstructionHost JoinedHosts => Hosts;
    internal override IReadOnlyList<string> JoinedWords { get; } = [Prefix];
    internal override bool MatchesJoined(EffectDef effect) => MatchesExposed(effect);
    internal override int? TargetSlot(EffectDef effect) => effect.JoinedTargetSlot;
    internal override TriggerOffer Needs(EffectDef effect) => effect is EffectDef.GainControl { Who: Affected.TriggeringPermanent }
        ? TriggerOffer.Object | TriggerOffer.BattlefieldCreature : TriggerOffer.None;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is not (TriggerDef.DiesSelf or TriggerDef.Expend)
        && (effect is not EffectDef.GainControl { Who: Affected.TriggeringPermanent }
            || trigger is TriggerDef.BecomesTarget { NamesCreature: true });

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.GainControl { Who: Affected.Target }
            ? targets is [var target] && OrderedSteps.IsSinglePermanent(target)
            : targets.Count == 0;

    internal override bool MayBeOptional(EffectDef effect) => MatchesExposed(effect);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => ReadControl(phrase, session);

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        ReadControl(phrase, grammar);

    internal static EffectDef.GainControl? ReadControl(Phrase phrase, IGrammar grammar, Affected? earlier = null,
        string? earlierWords = null)
    {
        if (!phrase.Text.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var words = phrase.Text[Prefix.Length..].TrimEnd('.');
        DurationDef? duration = null;
        if (words.EndsWith(TurnEnd, StringComparison.Ordinal))
        {
            duration = DurationDef.UntilEndOfTurn;
            words = words[..^TurnEnd.Length];
        }
        else if (words.IndexOf(Conditional, StringComparison.Ordinal) is var start and >= 0)
        {
            duration = grammar.Read<DurationDef.Conditional>(NodeKind.Duration, phrase with { Text = words[(start + 1)..] });
            if (duration is null) return null;
            words = words[..start];
        }

        Affected? who;
        if (earlier is not null)
            who = words == earlierWords ? earlier : null;
        else if (phrase.Referent == Referent.TriggeringPermanent && words is "it" or "that creature" or "that permanent")
            who = new Affected.TriggeringPermanent(words);
        else if (ReadTarget(phrase with { Text = words }, grammar) is { } spec
            && OrderedSteps.IsSinglePermanent(spec))
            who = new Affected.Target(grammar.DeclareTarget(spec));
        else
            who = null;
        return who is null ? null : new EffectDef.GainControl(who) { Duration = duration };
    }

    private static TargetSpec? ReadTarget(Phrase target, IGrammar grammar) =>
        grammar.Read<TargetSpec>(NodeKind.Filter, target)
        ?? TargetPhraseFamily.ReadPermanentWithAnnouncedManaValue(target, grammar);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.GainControl control && MatchesExposed(control)
            ? Print(control, control.Who is Affected.Target target ? TargetPhraseFamily.Print(renderer.Target(target.Slot))
                : control.Who.InstructionWords(renderer), renderer)
            : null;

    internal static string? Print(EffectDef.GainControl control, string subject, IRenderer renderer) =>
        control.Duration switch
        {
            null => Prefix + subject,
            var duration when duration == DurationDef.UntilEndOfTurn => Prefix + subject + TurnEnd,
            DurationDef.Conditional condition => Prefix + subject + " " + renderer.Render(NodeKind.Duration, condition),
            _ => null,
        };
}
