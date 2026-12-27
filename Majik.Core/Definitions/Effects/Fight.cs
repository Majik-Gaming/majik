using System.Collections.Immutable;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.14 — the creature in one target slot fights the creature in another. Neither deals damage unless
    /// both are still the targets that were chosen and still creatures (CR 608.2b, 701.14b).</summary>
    public sealed record Fight(int First, int Second) : EffectDef
    {
        /// <summary>Both targets are mandatory. Their controller decides whether they fight at resolution (CR 608.2d).</summary>
        public bool MayFight { get; init; }

        internal override BotIntent Intent => BotIntent.Removal;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.Fight({DefinitionLiterals.Number(First)}, {DefinitionLiterals.Number(Second)})"
            + (MayFight ? " { MayFight = true }" : "");

        internal override async ValueTask Resolve(EffectContext context) =>
            await FightAsync(context, recordFighters: false).ConfigureAwait(false);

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

                bool StillPossible()
                {
                    if (!you.IsInGame || pair.First.Current is null || pair.Second.Current is null) return false;
                    var chooser = new TargetChooser(you, context.SourceCard) { SourceObject = resolution.SourceObject };
                    return TargetEvaluator.StillLegal(TargetedFightEffectFamily.OtherOwnCreature, first, resolution.Game, chooser)
                        && TargetEvaluator.StillLegal(TargetedFightEffectFamily.OpponentCreature, second, resolution.Game, chooser);
                }

                YesNo Offer() => new(you, resolution.ForObject(new DecisionContext(
                    DecisionReason.May, $"Have {CardNames.Current(first).Display} fight {CardNames.Current(second).Display}?")
                {
                    View = resolution.Game,
                    Intent = FightPolicy.Worth(first, second, you) > 0 ? BotIntent.Removal : BotIntent.BenefitsOpponent,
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
