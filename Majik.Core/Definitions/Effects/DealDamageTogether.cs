using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Two parts of one damage instruction. Both use the legal targets (CR 608.2b), all damage passes through
    /// replacement and application as a single event (CR 120.4, 608.2f), and an object both parts name is dealt the sum
    /// as one hit.</summary>
    internal sealed record DealDamageTogether(DealDamage First, DealDamage Second) : EffectDef
    {
        /// <summary>The words between the two parts of one sentence that names its source once.</summary>
        public DamageJoining Joining { get; init; }

        internal override string? SelfWords => First.SelfWords;
        internal override int? DamageSentenceSlot =>
            (First.Recipient as Affected.Target)?.Slot ?? (Second.Recipient as Affected.ControlledByTarget)?.Slot;
        internal override Players.Agents.SweepForecast.Forecast? ForecastSweep(Game.GameContext game, ICard source,
            Costs.IAlternativeCost? alternative) =>
            First.Recipient is Affected.Each && Second.Recipient is Affected.Each
                ? Players.Agents.SweepForecast.OfTwoAmounts(this, game, source, alternative) : null;
        internal override BotIntent Intent => First.Intent | Second.Intent;
        internal override bool ReadsAnnouncedX => First.ReadsAnnouncedX || Second.ReadsAnnouncedX;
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
                ? $"new EffectDef.DealDamageTogether({first}, {second})"
                    + (Joining == DamageJoining.And ? "" : $" {{ Joining = DamageJoining.{Joining} }}") : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var hits = new List<DamageToDeal>();
            First.Collect(context, First.Amount.Evaluate(context), hits);
            Second.Collect(context, Second.Amount.Evaluate(context), hits);
            Sum(hits);
            if (hits.Count != 0)
                await DamageFunnel.DealTogetherAsync(hits, context.Resolution,
                    validity: DamageValidity.ForResolution(context.Resolution)).ConfigureAwait(false);
        }

        // One source dealing one object damage twice in one event is one hit: prevention, lifelink and "is dealt
        // damage" see it once (CR 120.4, 608.2f).
        private static void Sum(List<DamageToDeal> hits)
        {
            if (hits.Count < 2) return;
            var at = new Dictionary<(object, object?, ObjectRef?, bool), int>(hits.Count);
            var kept = 0;
            for (var i = 0; i < hits.Count; i++)
            {
                var hit = hits[i];
                var key = (hit.Recipient, hit.Source, hit.SourceObject, hit.CantBePrevented);
                if (at.TryGetValue(key, out var first))
                    hits[first] = hits[first] with { Amount = hits[first].Amount + hit.Amount };
                else
                {
                    at.Add(key, kept);
                    hits[kept++] = hit;
                }
            }
            hits.RemoveRange(kept, hits.Count - kept);
        }
    }
}
