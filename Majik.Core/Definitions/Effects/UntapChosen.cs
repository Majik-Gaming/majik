using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Untap up to three lands" (CR 608.2d): no target (CR 115.10a). The controller chooses up to
    /// <see cref="Count"/> of the permanents <see cref="From"/> picks as the effect resolves, and they untap together
    /// (CR 701.26b).</summary>
    public sealed record UntapChosen(Affected.Each From, int Count) : EffectDef
    {
        internal override IEnumerable<LinkDef> Links => From.Links;

        internal override BotIntent Intent => BotIntent.Ramp;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            From.SourceIn(writer) is { } from ? $"new EffectDef.UntapChosen({from}, {Count})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var you = context.Controller;
            var chosen = new List<ICard>();
            while (chosen.Count < Count && !you.HasLost && Candidates(context, chosen) is { Count: > 0 } open)
            {
                // Your own tapped ones first; with none left the pick can only help another player or do nothing, and a
                // bot takes none.
                var helps = open[0] is Permanent { IsTapped: true } best && ReferenceEquals(best.Controller, you);
                var question = new DecisionContext(DecisionReason.FromBattlefield)
                    { Intent = helps ? Intent : BotIntent.BenefitsOpponent, Chooser = you };
                var offered = chosen.ToArray();
                var answer = await resolution.Decisions.Ask(new ChooseOne<ICard>(you, question, open, Optional: true)
                {
                    // CR 800.4a: a player who concedes takes their permanents with them.
                    RebuildAfterDeparture = original =>
                    {
                        if (you.HasLost) return null;
                        var left = Candidates(context, offered);
                        return left.Count == 0 ? null : (ChooseOne<ICard>)original with { Options = left };
                    },
                }, resolution.Ct).ConfigureAwait(false);
                if (answer is null || !open.Contains(answer)) break;
                chosen.Add(answer);
            }

            if (!you.HasLost)
                Fx.UntapTogether(chosen.OfType<Permanent>().Where(land => land.Zone == Zones.ZoneType.Battlefield).ToList(),
                    effects: null);
        }

        private List<ICard> Candidates(EffectContext context, IReadOnlyCollection<ICard> taken) =>
            [.. OnTheBattlefield(From, context).Where(card => !taken.Contains(card))
                .OrderBy(card => card is Permanent { IsTapped: true } land
                    ? ReferenceEquals(land.Controller, context.Controller) ? 0 : 2 : 1)];
    }
}
