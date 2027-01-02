using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Core.Definitions;

public enum CoinOutcome { Win, Loss, Heads, Tails }

/// <summary>An immediate consequence of a kept result (CR 608.2c, 705.2–3).</summary>
public sealed record CoinFlipClause(CoinOutcome Outcome, EffectDef Effect) : IDefinitionData
{
    internal bool Matches(CoinFlipResult result) => Outcome switch
    {
        CoinOutcome.Win => result.Won == true,
        CoinOutcome.Loss => result.Won == false,
        CoinOutcome.Heads => result.Face == CoinFace.Heads,
        CoinOutcome.Tails => result.Face == CoinFace.Tails,
        _ => false,
    };
}

public abstract partial record EffectDef
{
    /// <summary>The public position change of a coin outcome. Draws and life changes are counted separately.</summary>
    internal virtual int CoinFlipPositionValue(GameContext game, ICard source) => 0;

    /// <summary>Flip with the named player and apply immediate clauses in printed order (CR 109.5, 608.2c, 705.1–3).</summary>
    public sealed record FlipCoins(Drawers Flipper, QuantityDef Count, bool Called, Seq<CoinFlipClause> Clauses) : EffectDef
    {
        // CR 608.2c, 705.2: a "for each" result creates one cohort after all the called flips are kept.
        internal CreateCreatureTokens? TokensPerWin() => this is
        {
            Flipper: Drawers.You, Count: QuantityDef.Fixed { Value: 3 }, Called: true,
            Clauses: [{ Outcome: CoinOutcome.Win, Effect: CreateCreatureTokens tokens }],
        } && CreatureTokenEffectFamily.IsOneAttackingToken(tokens) ? tokens : null;

        internal override int SelfAttackBatchValue(Permanent source, Player controller) => TokensPerWin() is { } tokens
            ? (int)((3 * TokenTriggerValue.CountedPoints(tokens, controller, 1)
                + 3 * TokenTriggerValue.CountedPoints(tokens, controller, 2)
                + TokenTriggerValue.CountedPoints(tokens, controller, 3)) / 8)
            : 0;

        internal override IEnumerable<EffectDef> InnerEffects => Clauses.Select(clause => clause.Effect);
        internal override IEnumerable<LinkDef> Links => InnerEffects.SelectMany(effect => effect.Links);
        internal override string? SelfWords => InnerEffects.Select(effect => effect.SelfWords).FirstOrDefault(word => word is not null);
        internal override bool ReadsAnnouncedX => Count == QuantityDef.AnnouncedX || InnerEffects.Any(effect => effect.ReadsAnnouncedX);
        internal override bool NamesTriggeringCast => InnerEffects.Any(effect => effect.NamesTriggeringCast);
        internal override bool NamesTargetingEntry => InnerEffects.Any(effect => effect.NamesTargetingEntry);
        internal override bool ReadsCastSpellPower => InnerEffects.Any(effect => effect.ReadsCastSpellPower);
        internal override bool IncludesDamage(Func<DealDamage, bool> includes) => InnerEffects.Any(effect => effect.IncludesDamage(includes));
        internal override TriggerOffer EventAmountNeeds => InnerEffects.Aggregate(Count.EventAmountOffer,
            (offers, effect) => offers | effect.EventAmountNeeds);
        internal override BotIntent Intent => InnerEffects.Aggregate(BotIntent.None, (intent, effect) => intent | effect.Intent);

        internal override bool HasInstructionValue => Flipper is Drawers.You
            && !InnerEffects.Any(HasTargets);

        private static bool HasTargets(EffectDef effect) =>
            effect.JoinedTargetSlot is not null || effect.InnerEffects.Any(HasTargets);

        internal override int InstructionValue(GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            CoinFlipWorth.Expected(this, game, source) / 2;

        /// <summary>The worst result: a bot doesn't stake its last life on a coin each upkeep.</summary>
        internal override int ControllerLifeThreat => InnerEffects.Select(effect => effect.ControllerLifeThreat).Prepend(0).Max();

        internal override int OwnUpkeepLoss(Player player) => Flipper is Drawers.You ? ControllerLifeThreat : 0;

        internal override StackTargetOperations StackOperationsAt(int slot) => InnerEffects.Aggregate(
            StackTargetOperations.None, (operations, effect) => operations | effect.StackOperationsAt(slot));

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            InnerEffects.Select(effect => effect.CardsTakenFromLibrary(probe, player)).Prepend(0).Max();

        public override bool TakesLife() => InnerEffects.Any(effect => effect.TakesLife());

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            InnerEffects.Select(effect => effect.LifeChange(probe, player)).Prepend(0).Min();

        internal override string OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) => "flip a coin";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var count = Count.Evaluate(context);
            if (count <= 0) return;
            var resolution = context.Resolution;
            var players = Flipper.Resolve(context);
            var slots = new List<CoinFlipIntent>();
            foreach (var player in players)
                for (var i = 0; i < count; i++)
                    slots.Add(new(player, slots.Count, Called, resolution.TriggeringPlayer, resolution.TriggeringObject?.Object));

            var results = await CoinFlipAction.ResolveAsync(resolution, slots, context.SourceName).ConfigureAwait(false);
            if (TokensPerWin() is { } tokens)
            {
                var wins = results.Count(static result => result.Won == true);
                if (wins > 0) await (tokens with { Count = QuantityDef.Of(wins) }).Resolve(context).ConfigureAwait(false);
                return;
            }
            foreach (var result in results)
                foreach (var clause in Clauses)
                    if (clause.Matches(result))
                        await clause.Effect.Resolve(context).ConfigureAwait(false);
        }

        internal override string? SourceInCastTrigger(DefinitionSourceWriter writer) => Write(writer, capturesCast: true);

        internal override string? SourceIn(DefinitionSourceWriter writer) => Write(writer, capturesCast: false);

        private string? Write(DefinitionSourceWriter writer, bool capturesCast)
        {
            if (Flipper.SourceIn(writer) is not { } flipper || Count.SourceIn(writer) is not { } count) return null;
            var clauses = new List<string>(Clauses.Count);
            foreach (var clause in Clauses)
            {
                var source = capturesCast && clause.Effect.NamesTriggeringCast
                    ? clause.Effect.SourceInCastTrigger(writer) : clause.Effect.SourceIn(writer);
                if (source is null) return null;
                clauses.Add($"new CoinFlipClause(CoinOutcome.{clause.Outcome}, {source})");
            }
            return $"new EffectDef.FlipCoins({flipper}, {count}, {(Called ? "true" : "false")}, "
                + (clauses.Count == 0 ? "default)" : $"Seq.Of({string.Join(", ", clauses)}))");
        }
    }
}
