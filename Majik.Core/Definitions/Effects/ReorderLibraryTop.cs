using Majik.Core.CardText;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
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

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) => Owner switch
        {
            Drawers.Each => "look at the top of each player's library",
            Drawers.Target => "look at the top of that player's library",
            _ => "look at the top of your library",
        };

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
                _ = await Selection(count).Resolve(context, owner, reportMoves: false).ConfigureAwait(false);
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

        // The stored placement names retain their printed wording. The same destination
        // and remainder values drive every pick, regardless of how the line names them.
        private LibrarySelection Selection(int count)
        {
            var (destination, rest, min) = Placement switch
            {
                TopCardPlacement.MayToGraveyard or TopCardPlacement.MayToOwnersGraveyard =>
                    (LookDestination.Graveyard, LookRemainder.Stay, 0),
                TopCardPlacement.ToGraveyard => (LookDestination.Graveyard, LookRemainder.Stay, 1),
                TopCardPlacement.Exile => (LookDestination.Exile, LookRemainder.Stay, 1),
                TopCardPlacement.KeepOneThenGraveyard => (LookDestination.Top, LookRemainder.ToGraveyard, 0),
                TopCardPlacement.ToGraveyardThenOrder => (LookDestination.Graveyard, LookRemainder.ChosenTop, 1),
                TopCardPlacement.ToHandThenOrder => (LookDestination.Hand, LookRemainder.ChosenTop, 1),
                TopCardPlacement.MayToBottom => (LookDestination.Bottom, LookRemainder.Stay, 0),
                TopCardPlacement.KeepOneThenRandomBottom => (LookDestination.Top, LookRemainder.RandomBottom, 0),
                _ => throw new ArgumentOutOfRangeException(nameof(Placement)),
            };
            return new LibrarySelection(count, null, false, rest, min) { Destination = destination, RememberOrder = true };
        }
    }
}
