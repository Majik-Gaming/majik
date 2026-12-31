using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.10a-c, 611.2c, 613.4c. Double each creature's power and toughness by adding its own
    /// effective values as this resolves, including negatives. The affected objects and their adjustments are fixed now.</summary>
    public sealed record DoublePowerAndToughness(Affected Who) : EffectDef, IChangesAGroup
    {
        public bool PowerOnly { get; init; }
        Affected IChangesAGroup.Who => Who;

        internal override Cards.BotIntent Intent => Cards.BotIntent.Buff | Cards.BotIntent.CombatTrick;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who
                ? $"new EffectDef.DoublePowerAndToughness({who})" + (PowerOnly ? " { PowerOnly = true }" : "") : null;

        internal override ValueTask Resolve(EffectContext context) => Change(context, Who.Resolve(context));

        ValueTask IChangesAGroup.Change(EffectContext context, IReadOnlyList<object> group) => Change(context, group);

        private ValueTask Change(EffectContext context, IReadOnlyList<object> group)
        {
            // Snapshot the entire group before any new modifier can change another creature's effective values.
            var adjustments = new List<(Permanent Creature, int Power, int Toughness)>(group.Count);
            foreach (var affected in group)
                if (Affecting.Permanent(affected, Who) is { } creature && creature.IsEffectivelyCreature())
                    adjustments.Add((creature, creature.GetEffectivePower(), PowerOnly ? 0 : creature.GetEffectiveToughness()));

            using var change = Affecting.ChangeTogether(group);
            foreach (var (creature, power, toughness) in adjustments)
                creature.ActiveEffects!.Register(PtEffects.Pump(creature, power, toughness, DurationDef.UntilEndOfTurn,
                    context.CurrentSource, context.Controller), context.Resolution);
            return ValueTask.CompletedTask;
        }
    }
}
