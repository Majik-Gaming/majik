using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Two parts of one damage instruction. Both use the legal targets (CR 608.2b), and all damage
    /// passes through replacement and application as a single event (CR 120.4, 608.2c).</summary>
    internal sealed record DealDamageTogether(DealDamage First, DealDamage Second) : EffectDef
    {
        internal override string? SelfWords => First.SelfWords;
        internal override BotIntent Intent => BotIntent.Burn;
        internal override TriggerOffer EventAmountNeeds => First.EventAmountNeeds | Second.EventAmountNeeds;
        internal override bool IncludesDamage(Func<DealDamage, bool> includes) =>
            First.IncludesDamage(includes) || Second.IncludesDamage(includes);

        public override bool TakesLife() => First.TakesLife() || Second.TakesLife();

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) => 0;

        // A player can be hit once: the other slot either excludes the first pick (CR 115.3)
        // or only takes creatures. The probe knows the player, so forecast the larger possible hit.
        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Math.Min(First.LifeChange(probe, player), Second.LifeChange(probe, player));

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            First.SourceIn(writer, allowSeveralTargets: true) is { } first
                && Second.SourceIn(writer, allowSeveralTargets: true) is { } second
                ? $"new EffectDef.DealDamageTogether({first}, {second})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var hits = new List<DamageToDeal>();
            First.Collect(context, First.Amount.Evaluate(context), hits);
            Second.Collect(context, Second.Amount.Evaluate(context), hits);
            if (hits.Count != 0)
                await DamageFunnel.DealTogetherAsync(hits, context.Resolution,
                    validity: DamageValidity.ForResolution(context.Resolution)).ConfigureAwait(false);
        }
    }
}
