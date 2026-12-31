using Majik.Core.CardText;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Keywords;
using Majik.Core.Services;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    public enum TopCardPlacement
    {
        Leave, MayToGraveyard, MayToOwnersGraveyard, ToGraveyard, Exile, KeepOneThenGraveyard,
        ToGraveyardThenOrder, ToHandThenOrder, MayToBottom, KeepOneThenRandomBottom,
    }

    /// <summary>Look privately at a bounded library prefix (CR 701.20e), optionally ordering it or
    /// shuffling its library afterwards (CR 401.4, 701.24a). The controller makes the decisions even
    /// when another player owns the library (CR 109.5, 608.2c).</summary>
    public sealed record ReorderLibraryTop(int Count, bool MayShuffle = false) : EffectDef
    {
        public Drawers? Owner { get; init; }
        public bool LeaveOrder { get; init; }
        public bool ThenShuffle { get; init; }
        public TopCardPlacement Placement { get; init; }
        public QuantityDef? Amount { get; init; }

        internal override TriggerOffer EventAmountNeeds => Amount?.EventAmountOffer ?? TriggerOffer.None;

        internal override bool ReadsAnnouncedX => Amount == QuantityDef.AnnouncedX;

        internal override bool HasInstructionValue => true;

        internal override int? InstructionTargetValue(Game.GameContext game, object candidate) =>
            candidate is Player owner ? TopSelection.Gain(game.Self, owner, this) : null;

        internal override int ActivationInstructionValue(Game.GameContext game, ICard source, ActivatedAbility activation,
            Func<Permanent, bool>? givesUp) => TopSelection.Gain(game.Self, game.Self, this);

        internal override BotIntent Intent => BotIntent.LibraryReorder;

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) => "look at the top of the library";

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var owner = Owner?.SourceIn(writer);
            if (Owner is not null && owner is null) return null;
            var source = $"new EffectDef.ReorderLibraryTop({DefinitionLiterals.Number(Count)}, MayShuffle: {(MayShuffle ? "true" : "false")})";
            var fields = new List<string>();
            if (owner is not null) fields.Add($"Owner = {owner}");
            if (LeaveOrder) fields.Add("LeaveOrder = true");
            if (ThenShuffle) fields.Add("ThenShuffle = true");
            if (Placement != TopCardPlacement.Leave) fields.Add($"Placement = EffectDef.TopCardPlacement.{Placement}");
            if (Amount is not null)
            {
                if (Amount.SourceIn(writer) is not { } amount) return null;
                fields.Add($"Amount = {amount}");
            }
            return fields.Count == 0 ? source : source + $" {{ {string.Join(", ", fields)} }}";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var viewer = context.Controller;
            var count = Amount?.Evaluate(context) ?? Count;
            foreach (var owner in Owner?.Resolve(context) ?? [viewer])
            {
                if (!viewer.IsInGame) return;
                if (owner.IsInGame) await ResolveLibrary(context, viewer, owner, count).ConfigureAwait(false);
            }
        }

        private async ValueTask ResolveLibrary(EffectContext context, Player viewer, Player owner, int count)
        {
            if (Placement != TopCardPlacement.Leave)
            {
                await PlaceCards(context, viewer, owner, count).ConfigureAwait(false);
                return;
            }
            var resolution = context.Resolution;
            var decisions = resolution.Decisions;
            var own = ReferenceEquals(viewer, owner);
            IReadOnlyList<ICard> ordered;
            if (LeaveOrder)
            {
                ordered = LookAt.TopOfLibrary(ResolvingGame.EventBus(resolution, null), viewer, owner, context.SourceName, count);
                HiddenZoneReveals.RememberLibraryOrder(ordered, viewer);
            }
            else
                ordered = await decisions.ReorderTopAsync(viewer, owner, resolution.Game, count,
                    own ? "Put the cards back on top of your library in any order"
                        : $"Put the cards back on top of {owner.Name}'s library in any order",
                    resolution.Ct, resolution, rememberOrder: true).ConfigureAwait(false);
            if (!MayShuffle || !StillPlaying()) return;

            var question = new ChoiceRequest(ChoiceKind.YesNo,
                own ? "Shuffle your library?" : $"Have {owner.Name} shuffle their library?",
                Min: 0, Max: 1, Candidates: ordered.Count == 0 ? [] : [ordered[0]],
                Intent: BotIntent.LibraryReorder, Optional: true);
            var choice = new DeclarativeChoice(viewer, resolution.ForObject(new DecisionContext(DecisionReason.May, question.Description)
            {
                View = resolution.Game,
                Intent = question.Intent,
            }), question)
            {
                RebuildAfterDeparture = original => StillPlaying() ? original : null,
            };
            var answer = await decisions.Ask(choice, resolution.Ct).ConfigureAwait(false);
            resolution.Ct.ThrowIfCancellationRequested();
            if (StillPlaying() && answer is { Count: > 0 })
                LibraryShuffle.ShuffleLibrary(owner, "look-reorder");

            bool StillPlaying() => viewer.IsInGame && owner.IsInGame && decisions.IsSeated(viewer);
        }

        // The chosen object and the printed complement are distinct even if a replacement changes its move (CR 614.6).
        private async ValueTask PlaceCards(EffectContext context, Player viewer, Player owner, int count)
        {
            var rc = context.Resolution;
            var decisions = rc.DecisionsOf(viewer);
            using var showing = LookAtLibraryTop(context, count, out var seen, owner);
            if (showing is null) return;
            var held = HeldChoiceCards.Capture(seen);
            LookAt.Publish(ResolvingGame.EventBus(rc, null), viewer, owner, ZoneType.Library, seen, context.SourceName);
            bool Present() => viewer.IsInGame && owner.IsInGame && (decisions is null || decisions.IsSeated(viewer));
            bool Current() => Present() && held.MatchesPrefix(owner.Zones.Library.CardsView);

            var may = Placement is TopCardPlacement.MayToBottom or TopCardPlacement.MayToGraveyard
                or TopCardPlacement.MayToOwnersGraveyard or TopCardPlacement.KeepOneThenGraveyard or TopCardPlacement.KeepOneThenRandomBottom;
            var keep = Placement is TopCardPlacement.KeepOneThenGraveyard or TopCardPlacement.KeepOneThenRandomBottom;
            var destination = Placement switch
            {
                TopCardPlacement.Exile => ZoneType.Exile,
                TopCardPlacement.ToHandThenOrder => ZoneType.Hand,
                _ => ZoneType.Graveyard,
            };
            var prompt = keep ? "Choose a card to keep on top" : Placement == TopCardPlacement.MayToBottom
                ? "Put the card on the bottom of the library" : $"Choose a card to put into {destination.ToString().ToLowerInvariant()}";
            if (!Current()) return;
            var pick = decisions is null || !may && seen.Length == 1 ? seen[0]
                : await decisions.Ask(new ChooseOne<ICard>(viewer, rc.ForObject(new DecisionContext(DecisionReason.LookedAt, prompt)
                {
                    View = rc.Game,
                    Intent = keep || destination == ZoneType.Hand ? BotIntent.Tutor : BotIntent.None,
                }), seen, Optional: may)
                {
                    Shown = seen,
                    RebuildAfterDeparture = original => Current() ? original : null,
                }, rc.Ct).ConfigureAwait(false);
            rc.Ct.ThrowIfCancellationRequested();
            if (!Current()) return;
            var rest = seen.Where(card => !ReferenceEquals(card, pick)).ToArray();
            if (Placement == TopCardPlacement.MayToBottom)
            {
                if (pick is not null) LibraryBottom.PutInRandomOrder(owner, [pick], showing);
                return;
            }
            var moves = keep
                ? Placement == TopCardPlacement.KeepOneThenGraveyard ? rest.Select(card => new ZoneMove(card, ZoneType.Graveyard) { ExpectedObject = (card as Card)?.Ref }).ToArray() : []
                : pick is null ? [] : [new ZoneMove(pick, destination) { ExpectedObject = (pick as Card)?.Ref }];
            var ordersRest = Placement is TopCardPlacement.ToGraveyardThenOrder or TopCardPlacement.ToHandThenOrder;
            var order = ordersRest
                ? await rc.Decisions.ChooseLookedOrderAsync(viewer, rc.Game, rest, "Put the rest on top of the library in any order",
                    Current, rc.Ct, rc).ConfigureAwait(false)
                : [];
            if (!Current()) return;
            if (ZoneServiceRegistry.Get(owner) is { } zones)
                await zones.MoveCardsToAsync(moves, rc, Arrange).ConfigureAwait(false);
            else
            {
                Arrange();
                ZoneService.MoveNonbattlefieldCards(moves);
            }

            void Arrange()
            {
                if (!Present()) return;
                if (ordersRest)
                {
                    var ordered = order.Where(showing.Shows).ToArray();
                    ScryAction.Arrange(owner, ordered, []);
                    HiddenZoneReveals.RememberLibraryOrder(ordered, viewer);
                }
                else if (keep && pick is not null && showing.Shows(pick)) ScryAction.Arrange(owner, [pick], []);
                if (Placement == TopCardPlacement.KeepOneThenRandomBottom)
                    LibraryBottom.PutInRandomOrder(owner, rest, showing);
            }
        }
    }
}
