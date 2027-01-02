using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Costs;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Return a creature you control to its owner's hand" (CR 400.3, 608.2d): no target. The controller chooses
    /// <see cref="Count"/> of the permanents <see cref="From"/> picks as the effect resolves, or as many as there are, or up to
    /// that many where <see cref="UpTo"/>; those chosen are returned at the same time (CR 608.2c, 603.10a).</summary>
    public sealed record ReturnChosenToOwnersHand(Affected.Each From, int Count = 1, bool UpTo = false, Drawers? Who = null)
        : EffectDef, IUnpaidArm
    {
        internal override string? SelfWords => From.SelfWords;

        internal override IEnumerable<LinkDef> Links => From.Links;

        internal override BotIntent Intent => BotIntent.Bounce;

        internal override (ObjectFilter Filter, int Count)? MustReturn(IReadOnlyList<TargetSpec> targets) =>
            Who is null && !UpTo && From.Filter is ZoneSelector chosen ? (chosen.Filter, Count) : null;

        /// <summary>Whether there is a permanent to choose now (CR 608.2d).</summary>
        internal bool HasACandidate(EffectContext context) => OnTheBattlefield(From, context).Count > 0;

        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets) =>
            ReturnYouControlWords.Write(this);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (From.SourceIn(writer) is not { } from) return null;
            var count = Count == 1 ? "" : $", {Count}";
            var upTo = !UpTo ? "" : Count == 1 ? ", UpTo: true" : ", true";
            var who = Who?.SourceIn(writer);
            if (Who is not null && who is null) return null;
            return $"new EffectDef.ReturnChosenToOwnersHand({from}{count}{upTo}{(who is null ? "" : $", Who: {who}")})";
        }

        bool IUnpaidArm.DescribesUnpaidCost => Who is Drawers.TriggeringPlayer && Count == 1 && !UpTo;

        PaymentOffer IUnpaidArm.OfferToAvoid(Player payer, ManaCost mana, IReadOnlyList<ICost>? other, EffectContext context) =>
            PaymentOffer.ReturnUnless(payer, mana, context.SourceCard, other, CandidatesOf(payer, context.Scope));

        // CR 101.4, 608.2d: gather all choices before moving the first permanent.
        private async ValueTask ResolveNamed(EffectContext context)
        {
            var resolution = context.Resolution;
            var held = new Dictionary<Player, HeldChoiceCards>(ReferenceEqualityComparer.Instance);
            var choices = await EachPlayer.ChooseAsync<IReadOnlyList<ICard>>(resolution, Who!.Resolve(context), (player, earlier) =>
            {
                var pool = CandidatesOf(player, context.Scope);
                held[player] = HeldChoiceCards.Capture(pool);
                if (pool.Count == 0) return null;
                var publicAnswers = string.Join(", ", earlier.Where(pick => !pick.Player.HasLost && pick.Answer.Count > 0)
                    .Select(pick => $"{pick.Player.Name} chose {string.Join(" and ", pick.Answer.Select(card => card.Name))}"));
                var question = publicAnswers.Length == 0 ? "Choose what to return" : $"Choose what to return ({publicAnswers})";
                var decision = new DecisionContext(DecisionReason.FromBattlefield, question)
                {
                    View = resolution.Game?.AsSeenBy(player),
                    Chooser = player,
                };
                var maximum = Math.Min(Count, pool.Count);
                return new ChooseSome<ICard>(player, decision, pool, UpTo ? 0 : maximum, maximum);
            }).ConfigureAwait(false);
            var leaving = new List<ICard>();
            foreach (var (player, picked) in choices)
            {
                if (player.HasLost) continue;
                var live = held[player].StillHere().ToHashSet(ReferenceEqualityComparer.Instance);
                leaving.AddRange(picked.Where(card => live.Contains(card)
                    && card.IsPresentOnBattlefield && card.Controller == player && card.Owner is not null));
            }
            await Fx.BounceToHandAsync(leaving, resolution, ResolvingGame.Zones(resolution, null)).ConfigureAwait(false);
        }

        internal IReadOnlyList<ICard> CandidatesOf(Player player, LiveScope scope) =>
            ReturnPricePolicy.Order(SacrificeChoice.Controlled(player)
                .Where(card => LiveDefinition.Picks(From.Filter, scope with { You = player }, card)), player).ToList<ICard>();

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (Who is not null)
            {
                await ResolveNamed(context).ConfigureAwait(false);
                return;
            }
            var resolution = context.Resolution;
            var you = context.Controller;
            if (you.HasLost) return;
            var chosen = new List<ICard>();
            var identities = new Dictionary<ICard, ObjectRef>(ReferenceEqualityComparer.Instance);
            var mine = Candidates(context, chosen);
            if (mine.Count <= Count && !UpTo)
                foreach (var card in mine) Add(card);
            else
            {
                while (chosen.Count < Count && !you.HasLost && (mine = Candidates(context, chosen)).Count > 0)
                {
                    // "Up to" may be none, and only your own can come back: a bot takes none.
                    var question = new DecisionContext(DecisionReason.FromBattlefield)
                        { Intent = UpTo ? BotIntent.BenefitsOpponent : Intent, Chooser = you };
                    var offered = chosen.ToArray();
                    var shown = HeldChoiceCards.Capture(mine);
                    var answer = await resolution.Decisions.Ask(new ChooseOne<ICard>(you, question, mine, UpTo)
                    {
                        // CR 800.4a: a player who concedes takes their permanents with them.
                        RebuildAfterDeparture = original =>
                        {
                            if (you.HasLost) return null;
                            mine = Candidates(context, offered);
                            shown = HeldChoiceCards.Capture(mine);
                            return mine.Count == 0 ? null : (ChooseOne<ICard>)original with { Options = mine };
                        },
                    }, resolution.Ct).ConfigureAwait(false);
                    if (answer is null || !shown.StillHere().Contains(answer, ReferenceEqualityComparer.Instance)) break;
                    Add(answer);
                }
            }

            var leaving = chosen.Where(card => card is Permanent { IsPresentOnBattlefield: true, Owner: not null } permanent
                && identities[card] == permanent.Ref).ToList();
            if (leaving.Count > 0 && !you.HasLost)
                await Fx.BounceToHandAsync(leaving, resolution, ResolvingGame.Zones(resolution, null)).ConfigureAwait(false);

            void Add(ICard card)
            {
                if (card is not Permanent permanent) return;
                identities[card] = permanent.Ref;
                chosen.Add(card);
            }
        }

        private List<ICard> Candidates(EffectContext context, IReadOnlyCollection<ICard> taken) =>
            ReturnPricePolicy.Order(OnTheBattlefield(From, context).OfType<Permanent>()
                .Where(card => !taken.Contains(card)), context.Controller).ToList<ICard>();
    }
}
