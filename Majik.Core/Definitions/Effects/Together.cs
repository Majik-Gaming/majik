using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Several changes one instruction makes at once, "gain control of that permanent, it loses all abilities, and
    /// it can't attack or block": the conditional durations they start all ask on one board whether they can begin, begin
    /// together, and no ability is judged between them (CR 611.2b, 603.10). The targets are judged once, before the first
    /// (CR 608.2b). Instructions followed one after another are a <see cref="Sequence"/> (CR 608.2c).</summary>
    public sealed record Together : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Changes.Aggregate(TriggerOffer.None, (needs, change) => needs | change.EventAmountNeeds);

        public Together(Seq<EffectDef> changes)
        {
            if (changes.Count < 2) throw new ArgumentException("At least two changes are made together.", nameof(changes));
            Changes = changes;
        }

        public Seq<EffectDef> Changes { get; }

        internal override string? SelfWords => Changes.Select(change => change.SelfWords).FirstOrDefault(words => words is not null);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var changes = Changes.Select(change => change.SourceIn(writer)).ToArray();
            return changes.Contains(null) ? null
                : $"new EffectDef.Together(Seq.Of<EffectDef>({string.Join(",\n                ", changes)}))";
        }

        internal override bool ReadsCastSpellPower => Changes.Any(change => change.ReadsCastSpellPower);

        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Changes.Any(change => change.CausesWatchedAction(trigger));

        internal override bool ContainsModalChoice => Changes.Any(change => change.ContainsModalChoice);

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Changes.Sum(change => change.CardsTakenFromLibrary(probe, player));

        public override bool TakesLife() => Changes.Any(change => change.TakesLife());

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Changes.Sum(change => change.LifeChange(probe, player));

        internal override IEnumerable<LinkDef> Links => Changes.SelectMany(change => change.Links);

        internal override Cards.BotIntent Intent => Changes.Aggregate(Cards.BotIntent.None, (all, change) => all | change.Intent);

        internal override async ValueTask Resolve(EffectContext context)
        {
            using var together = context.Controller.Game?.Services.Effects.ChangeTogether();
            foreach (var change in Changes) await change.Resolve(context).ConfigureAwait(false);
        }
    }
}
