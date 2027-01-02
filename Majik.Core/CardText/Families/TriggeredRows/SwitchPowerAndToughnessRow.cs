using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 201.5, 608.2b and 613.4d: the subject of a power and toughness switch can be the source, a
/// battlefield group, or an independently chosen slot of creatures.</summary>
internal sealed class SwitchPowerAndToughnessRow : TriggerInstructionRow
{
    internal const string Partition = "switch-power-and-toughness";
    private const string Prefix = "switch ";
    private const string Values = "power and toughness";
    private const string SeveralTargets = "the " + Values + " of each of ";
    private const string Possessive = "'s " + Values;
    private const string Its = "its " + Values;
    private const string EndOfTurn = " until end of turn";
    private const InstructionHost Hosts = InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;

    internal override string Id => Partition;
    internal override InstructionExposure Exposure { get; } =
        new(typeof(EffectDef.SwitchPowerAndToughness), Hosts, [Prefix], RequiredText: Values);
    internal override InstructionHost JoinedHosts => InstructionHost.Spell;
    internal override IReadOnlyList<string> JoinedWords { get; } = [Prefix];
    internal override bool ReservesLegacyRecords => false;

    internal override bool Records(EffectDef effect) => effect is EffectDef.SwitchPowerAndToughness;

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.SwitchPowerAndToughness
        {
            Who: Affected.Target { JoinedSource: null, NoEach: false }
                or Affected.Each { ManaValue: null, SourceReference: null, Distributive: true }
                or Affected.ThisObject { PrintedReference: not null },
            Duration: var duration,
        } && duration == DurationDef.UntilEndOfTurn;

    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is EffectDef.SwitchPowerAndToughness { Who: Affected.ThisObject source } ? Changes(source) : TriggerOffer.None;

    internal override bool MayBeOptional(EffectDef effect) =>
        effect is EffectDef.SwitchPowerAndToughness { Who: Affected.ThisObject { PrintedReference: "this creature" } };

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        condition is null && (trigger, (effect as EffectDef.SwitchPowerAndToughness)?.Who) switch
        {
            (TriggerDef.EntersSelf { Untapped: false, PrintedReference: "this creature" }, Affected.Target { Distributive: false })
                or (TriggerDef.YourStep { Step: StepStateType.BeginningOfCombat }, Affected.Target { Distributive: true })
                or (TriggerDef.AttacksSelf { While: null, SaysWhen: false, PrintedReference: "this creature" },
                    Affected.ThisObject { PrintedReference: "it" })
                or (TriggerDef.ObjectEnters { IsLandfall: true, SaysWhen: false, Under: false }
                    or TriggerDef.SpellCast { Who: TriggerPlayer.You, IsInstantOrSorcery: true, Nth: null, SaysWhen: false,
                        TargetsAtCast: TriggerDef.SpellCast.AnnouncedTargetTest.None }, Affected.ThisObject { PrintedReference: "this creature" }) => true,
            _ => false,
        };

    internal override bool Joins(EffectDef effect) => Matches(effect);
    internal override int? TargetSlot(EffectDef effect) => effect.JoinedTargetSlot;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.SwitchPowerAndToughness { Who: Affected.Target target }
            ? targets is [var spec] && TakesCreature(spec, target.Distributive)
            : targets.Count == 0;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => ReadSwitch(phrase, session);

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) => ReadSwitch(phrase, grammar);

    private static EffectDef? ReadSwitch(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text.AsSpan().TrimEnd('.');
        if (!text.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            || !text.EndsWith(EndOfTurn, StringComparison.Ordinal)) return null;

        var body = text[Prefix.Length..^EndOfTurn.Length];
        Affected? who;
        if (body.StartsWith(SeveralTargets, StringComparison.Ordinal))
            who = ReadTarget(phrase, grammar, body[SeveralTargets.Length..], several: true);
        else if (body.SequenceEqual(Its))
            who = phrase.Referent == Referent.Source ? new Affected.ThisObject("it") : null;
        else if (body.EndsWith(Possessive, StringComparison.Ordinal))
        {
            var subject = body[..^Possessive.Length];
            who = subject.StartsWith("each ", StringComparison.Ordinal)
                ? AffectedGroupFamily.ReadInstructionGroup(subject.ToString(), phrase.Card)
                : (Affected?)grammar.Read<Affected.ThisObject>(NodeKind.Filter, phrase with { Text = subject.ToString() })
                    ?? ReadTarget(phrase, grammar, subject, several: false);
        }
        else return null;

        return who is null ? null : new EffectDef.SwitchPowerAndToughness(who, DurationDef.UntilEndOfTurn);
    }

    private static Affected.Target? ReadTarget(Phrase phrase, IGrammar grammar, ReadOnlySpan<char> words, bool several) =>
        grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = words.ToString() }) is { } spec
            && TakesCreature(spec, several) ? new Affected.Target(grammar.DeclareTarget(spec), several) : null;

    private static bool TakesCreature(TargetSpec spec, bool several) =>
        spec is { Filter: ZoneSelector { Zone: ZoneType.Battlefield, Filter: ObjectFilter.HasCardType { Type: CardType.Creature } },
            CountIsX: false, MaximumQuantity: null }
        && (several ? spec is { Min: 0, Max: int.MaxValue } : spec is { Min: 1, Max: 1 });

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (effect is not EffectDef.SwitchPowerAndToughness change || !Matches(change)) return null;
        var body = change.Who switch
        {
            Affected.Target { Distributive: true } target => SeveralTargets + TargetPhraseFamily.Print(renderer.Target(target.Slot)),
            Affected.Target target => TargetPhraseFamily.Print(renderer.Target(target.Slot)) + Possessive,
            Affected.ThisObject { PrintedReference: "it" } => Its,
            Affected.ThisObject source => source.PrintedReference + Possessive,
            Affected.Each group when AffectedGroupFamily.PrintInstructionGroup(group) is { } words => words + Possessive,
            _ => null,
        };
        return body is null ? null : Prefix + body + EndOfTurn;
    }
}
