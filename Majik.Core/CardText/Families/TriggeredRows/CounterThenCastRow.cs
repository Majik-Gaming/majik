using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>The caster's own entry counters a spell and can cast the card it exiled (CR 603.3d, 603.4, 608.2g).</summary>
internal sealed class CounterThenCastRow : TriggerInstructionRow
{
    private const string Target = "target spell";
    private const string Tail = ". If that spell is countered this way, exile it instead of putting it into its owner's "
        + "graveyard, then you may cast it without paying its mana cost";
    private const string Words = "counter " + Target + Tail;

    internal override string Id => "counter-then-cast";
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.CastSource;
    internal override bool Records(EffectDef effect) => effect is EffectDef.CounterThenCast;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.CounterThenCast { Counter: { Slot: 0, Destination: ZoneType.Exile } };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && StackTargetPhrase.Print(target) == Target;

    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text == Words && StackTargetPhrase.ReadSpell(Target) is { } target
            ? new EffectDef.CounterThenCast(new(session.DeclareTarget(target), ZoneType.Exile))
            : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.CounterThenCast { Counter: var counter } && renderer.Target(counter.Slot) is { } target
            && StackTargetPhrase.Print(target) == Target ? Words : null;
}
