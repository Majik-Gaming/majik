using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 611.2c, 613.4d and 514.2: fix the affected objects on resolution and swap their live stats in layer 7d.</summary>
    public sealed record SwitchPowerAndToughness(Affected Who, DurationDef Duration) : EffectDef, IChangesAGroup
    {
        Affected IChangesAGroup.Who => Who;

        internal override BotIntent Intent => BotIntent.CombatTrick;

        internal override double ModeWorth(Players.Agents.ModeJudge.View view) => view.SwitchPowerAndToughness(this);

        internal override int? ChangedTargetSlot => (Who as Affected.Target)?.Slot;

        internal override EffectDef? AtJoinedTarget(int slot) =>
            Who is Affected.Target target ? this with { Who = target with { Slot = slot } } : null;

        internal override string? SelfWords => (Who as Affected.ThisObject)?.PrintedReference is "it" ? null : Who.SelfWords;

        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets) =>
            Who.AskedAbout(targets) is { } subject ? "switch the power and toughness of " + subject : null;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who && writer.Duration(Duration) is { } duration
                ? $"new EffectDef.SwitchPowerAndToughness({who}, {duration})" : null;

        internal override ValueTask Resolve(EffectContext context) => Change(context, Who.Resolve(context));

        ValueTask IChangesAGroup.Change(EffectContext context, IReadOnlyList<object> group) => Change(context, group);

        private ValueTask Change(EffectContext context, IReadOnlyList<object> group)
        {
            using var change = Affecting.ChangeTogether(group);
            for (var i = 0; i < group.Count; i++)
            {
                if (Affecting.Permanent(group[i], Who) is not { } permanent) continue;
                // CR 208.3a: a switch on the named source can take effect if it becomes a creature again.
                if (Who is not Affected.ThisObject && !permanent.IsEffectivelyCreature()) continue;
                permanent.ActiveEffects!.Register(PtEffects.SwitchPt(permanent, Duration,
                    context.CurrentSource, context.Controller), context.Resolution);
            }
            return ValueTask.CompletedTask;
        }
    }
}
