using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Layers;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Goad the legal creatures in a target slot or the group picked at resolution (CR 608.2b–c, 701.15).</summary>
    public sealed record Goad(Affected Who, DurationDef Duration) : EffectDef
    {
        // Both printed orders bind the same non-target source and one mandatory target (CR 115.1, 611.2b).
        internal bool SourceFirst { get; init; }

        internal override bool GoadsTarget(int slot) => Who is Affected.Target target && target.Slot == slot
            || Who is Affected.ControlledByTarget group && group.Slot == slot;

        internal bool IsConditionalPair => this is
        {
            Who: Affected.Target { Slot: 0, JoinedSource.PrintedReference: { Length: > 0 }, Distributive: false, NoEach: false },
            Duration: DurationDef.Conditional { Conditions: [{ Object: DurationObject.Source, State: DurationState.ControlledByYou,
                Counter: null }], SourceWords.Length: > 0 },
        };

        public override RecipientChange? DescribeRecipientChange() => new(Who, Helps: false, Temporary: true);

        // CR 701.15d: goading what the caster has already goaded has no effect.
        internal override Func<SpellEmptinessProbe, bool>? WouldChangeSpell => Who is Affected.Each group
            ? probe => probe.Ctx.AllPlayers.Any(player => player.Zones.Battlefield.CardsView.OfType<Permanent>().Any(permanent =>
                group.Includes(permanent, probe.Caster) && probe.Caster.Game?.IsGoadedBy(probe.Caster, permanent) != true))
            : null;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (IsConditionalPair && Who is Affected.Target { JoinedSource: { } source }
                && writer.Duration(Duration) is { } lasts)
                return $"new EffectDef.Goad(new Affected.Target(0, JoinedSource: {source.SourceIn(writer)}), {lasts})"
                    + (SourceFirst ? " { SourceFirst = true }" : "");
            return !SourceFirst && Duration == DurationDef.UntilYourNextTurn && Who.SourceIn(writer) is { } who
                ? writer.Using("Majik.Core.Layers", $"new EffectDef.Goad({who}, DurationDef.UntilYourNextTurn)")
                : null;
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            // The joined source is not a target and cannot keep an illegal slot resolving (CR 608.2b).
            if (Who is Affected.Target { JoinedSource: not null } target && context.Targets(target.Slot).Count == 0)
                return ValueTask.CompletedTask;
            var recipients = Who.Resolve(context);
            new GoadEffect(Duration, IncludesSource: IsConditionalPair).Apply(context.Resolution, recipients);
            return ValueTask.CompletedTask;
        }
    }
}
