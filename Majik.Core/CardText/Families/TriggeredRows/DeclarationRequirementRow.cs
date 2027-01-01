using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 508.1d, 509.1c, 611.2c. Resolved requirements use the usual declaration judge. A pair names
/// one attacker, or each eligible blocker of a creature. Costs and restrictions are checked by the offer.</summary>
internal sealed class DeclarationRequirementRow : TriggerInstructionRow
{
    internal const string Partition = "declaration-requirement";
    private const string Turn = " this turn";
    private const string Combat = " this combat";
    private const string IfAble = " if able";
    private const string Able = " able to block ";
    private const string DoSo = " do so";

    internal override string Id => Partition;

    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.RestrictCombat),
        InstructionHost.Activation | InstructionHost.Spell | InstructionHost.Trigger, [], Turn + IfAble)
    {
        AdditionalSuffixes = [Combat + IfAble, Turn + DoSo, Combat + DoSo],
    };

    internal override bool Records(EffectDef effect) => effect is EffectDef.RestrictCombat { Requirement: not null };
    internal override bool Matches(EffectDef effect) => Records(effect);
    internal override bool Joins(EffectDef effect) => Records(effect);
    internal override InstructionHost JoinedHosts => InstructionHost.Spell | InstructionHost.Activation | InstructionHost.Trigger;
    internal override IReadOnlyList<string> JoinedWords => [" attacks ", " attack ", " blocks ", "all creatures "];

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) => ReadClause(phrase, grammar);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.RestrictCombat { Requirement: { } requirement } rule
        && (requirement.GroupController is not null ? targets is [var player] && player == TargetSpec.Player()
        : targets.Count == (rule.Who is Affected.Target ? 1 : 0) + (requirement.Opposite is Affected.Target ? 1 : 0)
        && targets.All(target => target is { Max: 1,
            Filter: ZoneSelector { Zone: ZoneType.Battlefield } or DefendingPlayerPermanentSelector }));

    internal override int? TargetSlot(EffectDef effect) => ((EffectDef.RestrictCombat)effect).JoinedTargetSlot;

    internal override TriggerOffer Needs(EffectDef effect) => effect is EffectDef.RestrictCombat rule
        ? rule.Who.DeclarationOffers | (rule.Requirement?.Opposite?.DeclarationOffers ?? TriggerOffer.None)
        : TriggerOffer.None;

    internal override bool MayBeOptional(EffectDef effect) => effect is EffectDef.RestrictCombat
        { Who: Affected.Target, Requirement.Action: DeclarationAction.Block };

    internal override string OptionalWords(string words) => "have " + words.Replace(" blocks ", " block ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => ReadClause(phrase, session);

    internal static EffectDef.RestrictCombat? ReadClause(Phrase phrase, IGrammar grammar, Affected.Target? earlier = null)
    {
        var text = phrase.Text;
        var all = text.EndsWith(DoSo, StringComparison.Ordinal) && text.StartsWith("all creatures", StringComparison.OrdinalIgnoreCase);
        var suffix = all ? DoSo : IfAble;
        if (!text.EndsWith(suffix, StringComparison.Ordinal)) return null;
        var body = text[..^suffix.Length];
        var (lasts, duration) = body.EndsWith(Turn, StringComparison.Ordinal) ? (DurationDef.UntilEndOfTurn, Turn)
            : body.EndsWith(Combat, StringComparison.Ordinal) ? (DurationDef.UntilEndOfCombat, Combat) : (null, null);
        if (lasts is null) return null;
        body = body[..^duration!.Length];
        if (all)
        {
            if (ReadAllAble(body) is not { } clause || ReadNamed(clause.Attacker, phrase, grammar) is not { } attacker)
                return null;
            return EffectDef.RestrictCombat.Requires(attacker,
                new(DeclarationAction.BeBlocked, lasts, Eligible: clause.Filter));
        }

        var optional = body.StartsWith("have ", StringComparison.Ordinal);
        if (optional) body = body[5..];
        var (at, verb) = ClauseVerb(body, optional);
        if (at <= 0) return null;
        var subject = body[..at];
        var opponent = body[(at + verb.Length)..].TrimStart();
        if (verb.StartsWith(" block", StringComparison.Ordinal))
        {
            if (ReadNamed(subject, phrase, grammar) is not Affected.Target blocker
                || (earlier ?? ReadNamed(opponent, phrase, grammar)) is not { } blocked) return null;
            return EffectDef.RestrictCombat.Requires(blocker, new(DeclarationAction.Block, lasts, blocked, EarlierOpposite: earlier is not null));
        }

        if (opponent is not ("" or "you")) return null;
        if (subject.Equals("creatures target player controls", StringComparison.OrdinalIgnoreCase))
            return opponent.Length == 0 && verb == " attack"
                ? EffectDef.RestrictCombat.Requires(ReadAttackGroup("creatures you control")!,
                    new(DeclarationAction.Attack, lasts, GroupController: new Affected.Target(grammar.DeclareTarget(TargetSpec.Player()))))
                : null;
        var who = ReadNamed(subject, phrase, grammar) ?? ReadAttackGroup(subject);
        if (who is null || verb.Trim() != EffectPhrases.Verb(who, "attack")
            || who is Affected.Each && opponent == "you") return null;
        return EffectDef.RestrictCombat.Requires(who,
            new(DeclarationAction.Attack, lasts, Player: opponent == "you" ? AttackPlayer.You : null));
    }

    private static (int Index, string Verb) ClauseVerb(string text, bool optional)
    {
        foreach (var verb in (ReadOnlySpan<string>)[" attacks", " attack", optional ? " block" : " blocks"])
        {
            var at = text.IndexOf(verb, StringComparison.Ordinal);
            if (at > 0 && (at + verb.Length == text.Length || text[at + verb.Length] == ' ')) return (at, verb);
        }
        return (-1, "");
    }

    private static Affected? ReadNamed(string words, Phrase phrase, IGrammar grammar)
    {
        // In a trigger the pronoun in "target creature blocks it" refers to the event, not the just-declared blocker.
        if (words == "it") return phrase.Referent switch
        {
            Referent.Source => new Affected.ThisObject(words),
            Referent.TriggeringPermanent => new Affected.TriggeringPermanent(),
            _ => null,
        };
        if (words == TargetSpec.CreatureDefendingPlayerControls.Description)
            return new Affected.Target(grammar.DeclareTarget(TargetSpec.CreatureDefendingPlayerControls));
        if (words == TargetSpec.UpToOneCreatureDefendingPlayerControls.Description)
            return new Affected.Target(grammar.DeclareTarget(TargetSpec.UpToOneCreatureDefendingPlayerControls));
        return EffectPhrases.Subject(grammar, phrase, words) is
            (Affected.ThisObject or Affected.Target { Distributive: false } or Affected.AttachedHost) and var who ? who : null;
    }

    private static Affected.Each? ReadAttackGroup(string words)
    {
        var lower = SliceInfo.Lower(words);
        if (lower.StartsWith("each ", StringComparison.Ordinal))
            return AffectedGroupFamily.ReadInstructionGroup(lower, null) is { ManaValue: null } each ? each : null;
        return AffectedGroupFamily.ReadDeclarationGroup(lower) is { } group ? new Affected.Each(group) : null;
    }

    internal static (string Attacker, ObjectFilter? Filter)? ReadAllAble(string words)
    {
        var split = words.IndexOf(Able, StringComparison.Ordinal);
        if (split < 0 || !words.StartsWith("all creatures", StringComparison.OrdinalIgnoreCase)) return null;
        var subject = SliceInfo.Lower(words[4..split]);
        var attacker = words[(split + Able.Length)..];
        if (subject == "creatures") return (attacker, null);
        return AffectedGroupFamily.ReadDeclarationGroup(subject, modifiers: true) is { Filter: var filter }
            ? (attacker, filter) : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.RestrictCombat { Requirement: { } requirement } rule ? Print(rule.Who, requirement, renderer) : null;

    internal static string? Print(Affected who, DeclarationRequirement duty, IRenderer renderer)
    {
        var subject = duty.GroupController is not null ? "creatures target player controls" : who.DeclarationWords(renderer);
        if (subject is null) return null;
        var duration = duty.Lasts == DurationDef.UntilEndOfCombat ? Combat : Turn;
        return duty.Action switch
        {
            DeclarationAction.Attack when duty.Player is not AttackPlayer.Chosen =>
                $"{subject} {EffectPhrases.Verb(who, "attack")}{(duty.Player == AttackPlayer.You ? " you" : "")}{duration}{IfAble}",
            DeclarationAction.Block => $"{subject} blocks {(duty.EarlierOpposite ? "it" : duty.Opposite!.DeclarationWords(renderer))}{duration}{IfAble}",
            DeclarationAction.BeBlocked when Blockers(duty.Eligible) is { } noun => $"all {noun}{Able}{subject}{duration}{DoSo}",
            _ => null,
        };
    }

    internal static bool BlocksEarlierCreature(string words) =>
        JoinedTargets.StartsWithOtherTarget(words) && (words.EndsWith(" blocks it" + Turn + IfAble, StringComparison.Ordinal)
            || words.EndsWith(" blocks it" + Combat + IfAble, StringComparison.Ordinal));

    internal static EffectDef.RestrictCombat? AboutEarlier(Phrase phrase, Affected who, string pronoun)
    {
        var words = phrase.Text;
        var all = words.EndsWith(Able + pronoun + Turn + DoSo, StringComparison.Ordinal)
            || words.EndsWith(Able + pronoun + Combat + DoSo, StringComparison.Ordinal);
        if (!all && !(words.StartsWith(pronoun + " attacks", StringComparison.Ordinal)
            && words.EndsWith(IfAble, StringComparison.Ordinal))) return null;
        var named = all ? words.Replace(Able + pronoun + " ", Able + "target creature ", StringComparison.Ordinal)
            : "target creature" + words[pronoun.Length..];
        var apart = Grammar.Engine.Start(phrase.Card);
        return ReadClause(phrase with { Text = named }, apart) is { Requirement: { } rule }
            && apart.Targets is [{ Description: "target creature" }]
            ? EffectDef.RestrictCombat.Requires(who, rule) : null;
    }

    internal static string? Blockers(ObjectFilter? filter) => filter is null ? "creatures"
        : AffectedGroupFamily.PrintDeclarationGroup(filter, modifiers: true) is { } words ? SliceInfo.Lower(words) : null;
}
