using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>Counters one announced stack object, if still a legal target (CR 608.2b, 701.6a).
/// Mana abilities do not use the stack (CR 605.3b).</summary>
internal sealed class CounterInstructionRow : TriggerInstructionRow
{
    internal const string Partition = "counter";
    internal const string Verb = "counter ";
    internal const string TargetPrefix = Verb + "target ";

    internal override string Id => Partition;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.CounterSpell),
        InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation, [TargetPrefix]);

    internal override bool ReservesLegacyRecords => false;
    internal override bool Records(EffectDef effect) => effect is EffectDef.CounterSpell;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.CounterSpell { Destination: ZoneType.Graveyard };
    internal override int? TargetSlot(EffectDef effect) => ((EffectDef.CounterSpell)effect).Slot;

    // A creature can enter in response to a spell or ability, leaving that object on the stack (CR 117.7, 603.3d).
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is TriggerDef.EntersSelf && condition is null;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && StackTargetPhrase.Print(target) is { } printed && StackTargetPhrase.Read(printed) == target;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.StartsWith(Verb, StringComparison.OrdinalIgnoreCase)
            && StackTargetPhrase.Read(phrase.Text[Verb.Length..]) is { } target
                ? new EffectDef.CounterSpell(session.DeclareTarget(target)) : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.CounterSpell { Destination: ZoneType.Graveyard, Slot: var slot }
            ? PrintTarget(renderer.Target(slot)) : null;

    internal static string? PrintTarget(TargetSpec target) =>
        StackTargetPhrase.Print(target) is { } printed && StackTargetPhrase.Read(printed) == target ? Verb + printed : null;
}
