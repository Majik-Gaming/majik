using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.14 — the creature in one target slot fights the creature in another. Neither deals damage unless
    /// both are still the targets that were chosen and still creatures (CR 608.2b, 701.14b).</summary>
    public sealed record Fight(int First, int Second) : EffectDef
    {
        /// <summary>Both targets are mandatory. Their controller decides whether they fight at resolution (CR 608.2d).</summary>
        public bool MayFight { get; init; }

        /// <summary>CR 603.7b. Register this instruction for the objects that actually fought.</summary>
        public WatchDeathsThisTurn? DeathWatch { get; init; }

        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            DeathWatch?.Instruction.CausesWatchedAction(trigger) == true;

        internal override BotIntent Intent => BotIntent.Removal;
        internal override IEnumerable<LinkDef> Links => DeathWatch?.Instruction.Links ?? [];
        internal override bool ReadsAnnouncedX => DeathWatch?.Instruction.ReadsAnnouncedX == true;
        // The delayed instruction reads its own event.
        internal override TriggerOffer EventAmountNeeds => TriggerOffer.None;

        internal int CardsPerDeath => DeathWatch?.Instruction is Draw { Count: QuantityDef.Fixed cards } ? cards.Value : 0;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var source = $"new EffectDef.Fight({DefinitionLiterals.Number(First)}, {DefinitionLiterals.Number(Second)})";
            if (DeathWatch is null) return source + (MayFight ? " { MayFight = true }" : "");
            return DeathWatch.SourceIn(writer) is { } watch
                ? source + $" {{ {(MayFight ? "MayFight = true, " : "")}DeathWatch = {watch} }}" : null;
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (DeathWatch is not { } watch)
            {
                await FightAsync(context, recordFighters: false).ConfigureAwait(false);
                return;
            }

            var fighters = await FightersAsync(context).ConfigureAwait(false);
            if (fighters.IsEmpty) return;
            // CR 704.3. The next state check has not happened. Keep the refs the fight committed,
            // including those of creatures whose damage was zero or prevented (CR 701.14).
            var first = (Card)context.Targets(First)[0];
            var second = (Card)context.Targets(Second)[0];
            watch.Register(context, About.Watching(fighters.Select(reference =>
                new TriggeringObject(reference.CardId == first.InstanceId ? first : second, reference))), "a creature that fought this way");
        }

        /// <summary>The original object references of the creatures that fought, available to a subsequent instruction
        /// before state-based actions (CR 400.7, 701.14, 704.3).</summary>
        internal ValueTask<ImmutableArray<ObjectRef>> FightersAsync(EffectContext context) =>
            FightAsync(context, recordFighters: true);

        private async ValueTask<ImmutableArray<ObjectRef>> FightAsync(EffectContext context, bool recordFighters)
        {
            if (context.Targets(First) is not [Permanent first] || context.Targets(Second) is not [Permanent second])
                return [];
            var pair = new Fx.FightPair(new(first), new(second));
            var resolution = context.Resolution;
            if (MayFight)
            {
                var you = context.Controller;
                if (!StillPossible()) return [];
                if (!await resolution.Decisions.Ask(Offer(), resolution.Ct).ConfigureAwait(false) || !StillPossible())
                    return [];

                // CR 608.2b: the targets were judged once, as the ability began to resolve. After that only leaving the
                // battlefield or no longer being a creature stops the fight (CR 701.14b), not a change of controller.
                bool StillPossible() => you.IsInGame && pair.First.Current is not null && pair.Second.Current is not null;

                YesNo Offer() => new(you, resolution.ForObject(new DecisionContext(
                    DecisionReason.May, $"Have {CardNames.Current(first).Display} fight {CardNames.Current(second).Display}?")
                {
                    View = resolution.Game,
                    Intent = FightPolicy.Worth(first, second, you, CardsPerDeath) > 0 ? BotIntent.Removal : BotIntent.BenefitsOpponent,
                    SourceName = context.SourceName,
                }))
                {
                    RebuildAfterDeparture = _ => StillPossible() ? Offer() : null,
                };
            }

            return await Fx.FightTogetherAsync([pair], resolution, recordFighters).ConfigureAwait(false);
        }
    }
}
