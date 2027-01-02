using System.Collections.Immutable;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 608.2b–c, 611.2a–b. A player takes a permanent for the stated duration.</summary>
internal sealed partial class GainControlRow : TriggerInstructionRow
{
    internal const string Partition = "gain-control";
    internal const string Prefix = "gain control of ";
    internal const string YouPrefix = "you " + Prefix;
    private const string TurnEnd = " until end of turn";
    private const string Conditional = " for as long as ";
    private const InstructionHost Hosts = InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;
    private static readonly NamedPlayerWords Players = new("gain control of", "gains control of");
    private static readonly ImmutableArray<string> Prefixes = Players.Prefixes.Add(PerOpponentPrefix).Add(YouPrefix);

    internal override string Id => Partition;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.GainControl), Hosts, Prefixes);
    internal override bool ReservesLegacyRecords => false;
    internal override bool Records(EffectDef effect) => effect is EffectDef.GainControl;
    internal override bool Matches(EffectDef effect) => MatchesExposed(effect);
    internal override bool MatchesExposed(EffectDef effect) =>
        effect is EffectDef.GainControl control && (MatchesGroup(control)
        || control is { Recipient: Drawers.You or Drawers.Target or Drawers.TriggeringPlayer
                or Drawers.ObjectController or Drawers.DefendingPlayer,
            Who: Affected.Target { JoinedSource: null } or Affected.TriggeringPermanent
                or Affected.ThisObject })
        && (control.Duration is null or DurationDef.Conditional || control.Duration == DurationDef.UntilEndOfTurn);

    internal override InstructionHost JoinedHosts => Hosts;
    internal override IReadOnlyList<string> JoinedWords => Prefixes;
    internal override bool MatchesJoined(EffectDef effect) => MatchesExposed(effect);
    internal override int? TargetSlot(EffectDef effect) => effect.JoinedTargetSlot;
    internal override TriggerOffer Needs(EffectDef effect) => effect is EffectDef.GainControl control
        ? NamedPlayerWords.Needs(control.Recipient) | (control.Who.AsAntecedent switch
        {
            Referent.TriggeringPermanent => TriggerOffer.Object | TriggerOffer.BattlefieldCreature,
            Referent.Source => Named(control.Who.SelfWords, TriggerOffer.SourcePermanent),
            _ => TriggerOffer.None,
        }) : TriggerOffer.None;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is not TriggerDef.Expend
        && (trigger is not TriggerDef.DiesSelf || effect is EffectDef.GainControl { Who: Affected.Each })
        && (effect is not EffectDef.GainControl { Who: Affected.TriggeringPermanent }
            || trigger is TriggerDef.BecomesTarget { NamesCreature: true });

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets)
    {
        if (effect is not EffectDef.GainControl control) return false;
        if (control.Recipient is Drawers.Target)
        {
            if (targets.Count == 0 || !LoseLifeEffectFamily.IsPlayer(targets[0])) return false;
            targets = targets.Skip(1).ToArray();
        }
        return control.Who is Affected.Target aim
            ? targets is [var target] && (aim.Distributive ? GroupTarget(target) : OrderedSteps.IsSinglePermanent(target))
            : targets.Count == 0;
    }

    internal override bool MayBeOptional(EffectDef effect) => MatchesExposed(effect);

    internal override string OptionalWords(string words) => Players.Optional(words);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => ReadControl(phrase, session);

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        ReadControl(phrase, grammar);

    internal static EffectDef.GainControl? ReadControl(Phrase phrase, IGrammar grammar, Affected? earlier = null,
        string? earlierWords = null)
    {
        var text = SliceInfo.Lower(phrase.Text);
        var perOpponent = text.StartsWith(PerOpponentPrefix, StringComparison.Ordinal);
        var namesYou = text.StartsWith(YouPrefix, StringComparison.Ordinal);
        if ((perOpponent || namesYou ? ((Drawers Who, TargetSpec? Target, int Offset)?)(new Drawers.You(), null,
            perOpponent ? PerOpponentPrefix.Length : YouPrefix.Length)
            : Players.Read(text, grammar.Targets.Count)) is not { } player) return null;
        var words = text[player.Offset..].TrimEnd('.');
        var exactX = phrase.Text.AsSpan(player.Offset).StartsWith("X ", StringComparison.Ordinal);
        DurationDef? duration = null;
        if (words.EndsWith(TurnEnd, StringComparison.Ordinal))
        {
            duration = DurationDef.UntilEndOfTurn;
            words = words[..^TurnEnd.Length];
        }
        else if (words.IndexOf(Conditional, StringComparison.Ordinal) is var start and >= 0)
        {
            var suffix = words[(start + 1)..];
            duration = grammar.Read<DurationDef.Conditional>(NodeKind.Duration, phrase with { Text = suffix })
                ?? ConditionalDurationFamily.ReadAffected(suffix, readsEnchanted: true);
            if (duration is null) return null;
            words = words[..start];
        }

        Affected? who;
        TargetSpec? permanent = null;
        if (perOpponent)
        {
            permanent = ReadSeatTarget(words, phrase, grammar);
            who = permanent is null ? null : new Affected.Target(grammar.Targets.Count, Distributive: true) { NoEach = true };
        }
        else if (earlier is not null)
            who = words == earlierWords ? earlier : null;
        else if (ReadGroup(words, player.Who, phrase) is { } group)
            who = group;
        else if (phrase.Referent == Referent.TriggeringPermanent && words is "it" or "that creature" or "that permanent")
            who = new Affected.TriggeringPermanent(words);
        else if (phrase.Referent == Referent.Source && words == "it")
            who = new Affected.ThisObject(words);
        else if (grammar.Read<Affected.ThisObject>(NodeKind.Filter, phrase with { Text = words }) is { } source)
            who = source;
        else if (grammar.Read<TargetSpec>(NodeKind.Filter, phrase with
            { Text = exactX ? "X" + words[1..] : words, ExactX = exactX }) is { } spec
            && (OrderedSteps.IsSinglePermanent(spec) || GroupTarget(spec)))
        {
            permanent = spec;
            var grouped = GroupTarget(spec);
            who = new Affected.Target(grammar.Targets.Count + (player.Target is null ? 0 : 1),
                Distributive: grouped) { NoEach = grouped };
        }
        else
            who = null;
        if (who is null) return null;
        if (duration is DurationDef.Conditional { Conditions: [{ Object: DurationObject.Affected, State: var state }] }
            && (who is not Affected.Target { Distributive: false }
                || state == DurationState.Enchanted && words is not ("target creature" or "that creature"))) return null;
        var control = new EffectDef.GainControl(who) { Duration = duration, Recipient = player.Who, NamesYou = namesYou };
        if (namesYou && earlier is null && who is not Affected.Each) return null;
        if (player.Who is Drawers.Each && !MatchesGroup(control)) return null;
        if (player.Target is { } recipient) grammar.DeclareTarget(recipient);
        if (permanent is not null) grammar.DeclareTarget(permanent);
        return control;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.GainControl control && MatchesExposed(control)
            ? Print(control, control.Who.TargetSlot is { } slot
                ? TargetWords(renderer.Target(slot))
                : control.Who is Affected.Each group ? PrintGroup(group, control.Recipient)
                : control.Who.InstructionWords(renderer), renderer)
            : null;

    internal static string? Print(EffectDef.GainControl control, string? subject, IRenderer renderer)
    {
        if (subject is null || Players.Render(control.Recipient, renderer) is not { } prefix) return null;
        var seatGroup = control.TargetSlot is { } slot && renderer.Target(slot).EachOpponent;
        if (seatGroup && control.Recipient is not Drawers.You) return null;
        if (seatGroup) prefix = PerOpponentPrefix;
        else if (control.NamesYou) prefix = YouPrefix;
        return control.Duration switch
        {
            null => prefix + subject,
            var duration when duration == DurationDef.UntilEndOfTurn => prefix + subject + TurnEnd,
            DurationDef.Conditional condition when condition.Conditions.Any(term => term.Object == DurationObject.Affected) =>
                ConditionalDurationFamily.PrintAffected(condition, readsEnchanted: true) is { } held
                    ? prefix + subject + " " + held : null,
            DurationDef.Conditional condition => prefix + subject + " " + renderer.Render(NodeKind.Duration, condition),
            _ => null,
        };
    }
}
