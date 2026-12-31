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
    /// <summary>One card picked from the looked-at ones: where it goes, where the others go, and whether the player may
    /// leave it out (CR 608.2c, 608.2d). A new printed sentence is a row of <see cref="TopOrderPhrase"/>, not a new kind of move.</summary>
    public sealed record TopPick(LookDestination To, LookRemainder Rest = LookRemainder.Stay, bool May = false) : IDefinitionData
    {
        /// <summary>The card says "that player's graveyard" where others say "their graveyard". Wording only.</summary>
        public bool SaysThatPlayers { get; init; }

        /// <summary>The picked card is gone from the top of the library.</summary>
        internal bool TakesAway => To is LookDestination.Graveyard or LookDestination.Exile or LookDestination.Bottom;

        internal string Source() => $"new EffectDef.TopPick(EffectDef.LookDestination.{To}"
            + (Rest == LookRemainder.Stay ? "" : $", EffectDef.LookRemainder.{Rest}") + (May ? ", May: true)" : ")")
            + (SaysThatPlayers ? " { SaysThatPlayers = true }" : "");
    }

    /// <summary>Look privately at a bounded library prefix (CR 701.20e), optionally ordering it or
    /// shuffling its library afterwards (CR 401.4, 701.24a). The controller makes the decisions even
    /// when another player owns the library (CR 109.5, 608.2c).</summary>
    public sealed record ReorderLibraryTop(int Count, bool MayShuffle = false) : EffectDef
    {
        public Drawers? Owner { get; init; }

        /// <summary>A bare look: the cards stay as they are.</summary>
        public bool LeaveOrder { get; init; }

        /// <summary>One card is picked instead of ordering them all.</summary>
        public TopPick? Pick { get; init; }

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
            if (Pick is not null) fields.Add($"Pick = {Pick.Source()}");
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
            if (Pick is { } pick)
            {
                _ = await new LibrarySelection(count, null, false, pick.Rest, pick.May ? 0 : 1)
                    { Destination = pick.To, RememberOrder = true }
                    .Resolve(context, owner, reportMoves: false).ConfigureAwait(false);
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
    }
}
