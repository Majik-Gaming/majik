using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Loses all abilities for as long as ...": a layer 6 effect on one object (CR 613.1f) that lasts for as long
    /// as its condition holds, and never begins if the condition has already failed (CR 611.2b).</summary>
    /// <remarks>A group of objects is refused, as by <see cref="RestrictCombat"/>.</remarks>
    public sealed record LoseAllAbilities : EffectDef
    {
        public LoseAllAbilities(Affected who, DurationDef.Conditional duration)
        {
            ArgumentNullException.ThrowIfNull(who);
            ArgumentNullException.ThrowIfNull(duration);
            if (who is Affected.Each) throw new ArgumentException("A group is not built by this node yet.", nameof(who));
            Who = who;
            Duration = duration;
        }

        public Affected Who { get; }

        public DurationDef.Conditional Duration { get; }

        internal override string? SelfWords => Who.SelfWords ?? Duration.SourceWords;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            writer.Duration(Duration) is { } lasts && Who.SourceIn(writer) is { } who
                ? $"new EffectDef.LoseAllAbilities({who}, {lasts})"
                : null;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override Cards.BotIntent Intent => Cards.BotIntent.Removal;

        internal override ValueTask Resolve(EffectContext context)
        {
            var group = Who.Resolve(context);
            using var change = Affecting.ChangeTogether(group);
            foreach (var affected in group)
            {
                if (Affecting.Permanent(affected, Who) is not { } permanent) continue;
                permanent.ActiveEffects!.Register(AbilityEffects.LoseAllWhile(
                    permanent, context.CurrentSource, context.Controller, Duration), context.Resolution);
            }

            return ValueTask.CompletedTask;
        }
    }
}
