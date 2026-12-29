using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Decisions;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Return a creature you control to its owner's hand" (CR 400.3, 608.2d): no target. The controller chooses
    /// <see cref="Count"/> of the permanents <see cref="From"/> picks as the effect resolves, or as many as there are, or up to
    /// that many where <see cref="UpTo"/>; those chosen are returned at the same time (CR 608.2c, 603.10a).</summary>
    public sealed record ReturnChosenToOwnersHand(Affected.Each From, int Count = 1, bool UpTo = false) : EffectDef
    {
        /// <summary>Show the choice even when the controller must return every offered permanent.</summary>
        public bool AskWhenForced { get; init; }

        internal override string? SelfWords => From.SelfWords;

        internal override IEnumerable<LinkDef> Links => From.Links;

        internal override BotIntent Intent => BotIntent.Bounce;

        internal override (ObjectFilter Filter, int Count)? MustReturn(IReadOnlyList<TargetSpec> targets) =>
            !UpTo && From.Filter is ZoneSelector chosen ? (chosen.Filter, Count) : null;

        /// <summary>Whether there is a permanent to choose now (CR 608.2d).</summary>
        internal bool HasACandidate(EffectContext context) => OnTheBattlefield(From, context).Count > 0;

        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets) =>
            ReturnYouControlWords.Write(this);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (From.SourceIn(writer) is not { } from) return null;
            var count = Count == 1 ? "" : $", {Count}";
            var upTo = !UpTo ? "" : Count == 1 ? ", UpTo: true" : ", true";
            var choice = AskWhenForced ? " { AskWhenForced = true }" : "";
            return $"new EffectDef.ReturnChosenToOwnersHand({from}{count}{upTo}){choice}";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var you = context.Controller;
            if (you.HasLost) return;
            var chosen = new List<ICard>();
            var mine = Candidates(context, chosen);
            if (mine.Count <= Count && !UpTo && !AskWhenForced) chosen.AddRange(mine);
            else
            {
                while (chosen.Count < Count && !you.HasLost && (mine = Candidates(context, chosen)).Count > 0)
                {
                    // "Up to" may be none, and only your own can come back: a bot takes none.
                    var question = new DecisionContext(DecisionReason.FromBattlefield)
                        { Intent = UpTo ? BotIntent.BenefitsOpponent : Intent, Chooser = you };
                    var offered = chosen.ToArray();
                    var answer = await resolution.Decisions.Ask(new ChooseOne<ICard>(you, question, mine, UpTo)
                    {
                        // CR 800.4a: a player who concedes takes their permanents with them.
                        RebuildAfterDeparture = original =>
                        {
                            if (you.HasLost) return null;
                            var left = Candidates(context, offered);
                            return left.Count == 0 ? null : (ChooseOne<ICard>)original with { Options = left };
                        },
                    }, resolution.Ct).ConfigureAwait(false);
                    if (answer is null || !mine.Contains(answer)) break;
                    chosen.Add(answer);
                }
            }

            var leaving = chosen.Where(card => card is Permanent { IsPresentOnBattlefield: true, Owner: not null }).ToList();
            if (leaving.Count > 0 && !you.HasLost)
                await Fx.BounceToHandAsync(leaving, resolution, ResolvingGame.Zones(resolution, null)).ConfigureAwait(false);
        }

        private List<ICard> Candidates(EffectContext context, IReadOnlyCollection<ICard> taken) =>
            [.. OnTheBattlefield(From, context).Where(card => !taken.Contains(card))];
    }
}
