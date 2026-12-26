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
        public override RecipientChange? DescribeRecipientChange() => new(Who, Helps: false, Temporary: true);

        // CR 701.15d: goading what the caster has already goaded has no effect.
        internal override Func<SpellEmptinessProbe, bool>? WouldChangeSpell => Who is Affected.Each group
            ? probe => probe.Ctx.AllPlayers.Any(player => player.Zones.Battlefield.CardsView.OfType<Permanent>().Any(permanent =>
                group.Includes(permanent, probe.Caster) && probe.Caster.Game?.IsGoadedBy(probe.Caster, permanent) != true))
            : null;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Duration == DurationDef.UntilYourNextTurn && Who.SourceIn(writer) is { } who
                ? writer.Using("Majik.Core.Layers", $"new EffectDef.Goad({who}, DurationDef.UntilYourNextTurn)")
                : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var recipients = Who.Resolve(context);
            new GoadEffect(Duration).Apply(context.Resolution, recipients);
            return ValueTask.CompletedTask;
        }
    }
}
