using Majik.Core.CardText.Families;
using Majik.Core.Keywords;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>The named cards leave the graveyard together for a hand, the battlefield or a library (CR 400.7,
    /// 401.4, 603.2c, 603.6a). A target is checked again at resolution (CR 608.2b).</summary>
    public sealed record ReturnFromGraveyard(Affected Who, ReturnTo To) : EffectDef
    {
        internal override void ProjectDepartureWorth(ref DepartureWatchValue worth, in DepartureForecast departure)
        {
            if (Who is Affected.ArrivedAfterDeparture && To is ReturnTo.Battlefield entry
                && departure.Leaving is { IsToken: false, IsFaceDown: false, Owner: { HasLost: false } owner } leaving)
                worth.Benefit(entry.UnderOwnersControl ? owner : departure.Watcher, 2 + leaving.GetEffectiveManaValue());
        }

        internal override int? JoinedTargetSlot => (Who as Affected.Target)?.Slot;
        internal override ReturnFromGraveyard AsGraveyardReturn() => this;

        internal override int? CombatHitTargetValue(object target, Players.Player controller) =>
            GraveyardReturnPolicy.TargetValue(this, target, controller);

        internal override EffectDef? AtJoinedTarget(int slot) =>
            Who is Affected.Target target ? this with { Who = target with { Slot = slot } } : null;

        /// <summary>Whether the controller may decline this step after the ability's targets were checked (CR 608.2d).</summary>
        public bool MayReturn { get; init; }

        /// <summary>The controller chooses an opponent to pick one of the eligible cards (CR 102.3, 113.3, 608.2d).</summary>
        public bool OpponentChoosesOne { get; init; }

        internal bool SuspectReturned { get; init; }

        /// <summary>A resolution choice, including the printed "may" and "up to" bounds.</summary>
        public GraveyardHandChoice? HandChoice { get; init; }

        /// <summary>The instruction to perform when there is no card the mandatory choice can return (CR 608.2c, 609.3).</summary>
        public EffectDef? IfUnable { get; init; }

        internal override IEnumerable<EffectDef> InnerEffects => Present(IfUnable);

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Players.Player player) =>
            IfUnable?.CardsTakenFromLibrary(probe, player) ?? 0;

        public override int LifeChange(LibraryTakeProbe probe, Players.Player player) =>
            Math.Min(0, IfUnable?.LifeChange(probe, player) ?? 0);

        public override bool TakesLife() => IfUnable?.TakesLife() == true;

        internal override IEnumerable<LinkDef> Links => IfUnable is null ? Who.Links : Who.Links.Concat(IfUnable.Links);

        internal override TriggerOffer EventAmountNeeds => IfUnable?.EventAmountNeeds ?? TriggerOffer.None;
        internal override bool ReadsAnnouncedX => IfUnable?.ReadsAnnouncedX == true;

        internal override double ModeWorth(ModeJudge.View view) => view.EachNamed(Who, base.ModeWorth(view));

        internal override Cards.BotIntent Intent =>
            To is ReturnTo.Hand ? Cards.BotIntent.Draw : Cards.BotIntent.Buff;

        /// <summary>With no card to name the spell does nothing: the bot keeps it.</summary>
        public override RecipientChange? DescribeRecipientChange() =>
            OpponentChoosesOne ? null : new(Who, Helps: true, Temporary: false);

        internal override int? ResolutionSacrificeValue(EffectContext context, Permanent fodder)
        {
            if (Who is not Affected.YourGraveyardCards || To is not ReturnTo.Battlefield) return null;
            var player = context.Controller;
            var value = 0;
            // At the offer the prospective payment is still on the battlefield, outside this selection.
            foreach (var pick in Who.Resolve(context))
                if (pick is Card card && !ZoneService.EntryIsProhibited(card, player))
                    value += Players.Agents.GraveyardReturnPolicy.Value(this, card, player);
            return value;
        }

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who) return null;
            var to = To switch
            {
                ReturnTo.Battlefield { Tapped: true } => "new ReturnTo.Battlefield(Tapped: true)",
                ReturnTo.Battlefield => "new ReturnTo.Battlefield()",
                ReturnTo.LibraryBottom => "new ReturnTo.LibraryBottom()",
                ReturnTo.LibraryTop => "new ReturnTo.LibraryTop()",
                _ => "new ReturnTo.Hand()",
            };
            if (To is ReturnTo.Battlefield { UnderOwnersControl: true } entry)
                to += entry.WithCounter is { } counter
                    ? $" {{ UnderOwnersControl = true, WithCounter = {writer.Using("Majik.Core.Counters", PutCountersEffectFamily.SourceOf(counter))} }}"
                    : " { UnderOwnersControl = true }";
            var choice = OpponentChoosesOne ? " { OpponentChoosesOne = true }" : MayReturn ? " { MayReturn = true }" : "";
            if (SuspectReturned)
                choice = choice == "" ? " { SuspectReturned = true }"
                    : throw new NotSupportedException("Only a return without a choice suspects what it returned.");
            if (HandChoice is not null)
            {
                if (HandChoice.SourceIn(writer) is not { } hand) return null;
                var more = "";
                if (IfUnable is not null)
                {
                    if (IfUnable.SourceIn(writer) is not { } fallback) return null;
                    more = $", IfUnable = {fallback}";
                }
                choice = $" {{ HandChoice = {hand}{more} }}";
            }
            return $"new EffectDef.ReturnFromGraveyard({who}, {to}){choice}";
        }

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who is Affected.Target && targets is [var target]
                ? To switch
                {
                    ReturnTo.Hand => $"return {target.Description} to your hand",
                    ReturnTo.LibraryBottom => $"put {target.Description} on the bottom of your library",
                    ReturnTo.LibraryTop => $"put {target.Description} on top of your library",
                    _ => $"return {target.Description} to the battlefield",
                }
                : Who is Affected.YourGraveyardCards && To is ReturnTo.Battlefield
                    ? "return cards from your graveyard to the battlefield"
                    : Who is Affected.YourGraveyardCards && To is ReturnTo.Hand
                        ? "return cards from your graveyard to your hand"
                        : Who is Affected.GraveyardSource && To is ReturnTo.Hand
                            ? "return this card from your graveyard to your hand" : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var picks = Who.Resolve(context);
            return HandChoice is { } hand ? ReturnHandChoice(context, picks, hand)
                : OpponentChoosesOne ? ReturnOpponentChoice(context, picks)
                : MayReturn ? OfferReturn(context, picks) : Return(context, picks, To,
                    from: Who is Affected.ArrivedAfterDeparture
                        && context.Resolution.TriggeringObject is TriggeringObject.Departure departure
                            ? departure.Destination : ZoneType.Graveyard, suspectReturned: SuspectReturned);
        }

        internal ValueTask ThenOnEntrant(EffectContext context, Func<Permanent, ValueTask> then) =>
            Return(context, Who.Resolve(context), To, onEntrant: then);

        private async ValueTask ReturnHandChoice(EffectContext context, IReadOnlyList<object> picks, GraveyardHandChoice hand)
        {
            if (context.Controller.HasLost) return;
            var chosen = await hand.Choose(context, picks.Cast<ICard>().ToArray()).ConfigureAwait(false);
            if (context.Controller.HasLost) return;
            if (chosen.Count != 0)
                await Return(context, chosen, To).ConfigureAwait(false);
            else if (IfUnable is not null)
                await IfUnable.Resolve(context).ConfigureAwait(false);
        }

        private async ValueTask ReturnOpponentChoice(EffectContext context, IReadOnlyList<object> picks)
        {
            var you = context.Controller;
            if (you.HasLost || picks.Count == 0) return;
            var rc = context.Resolution;
            var held = HeldChoiceCards.Capture(picks.Cast<ICard>().ToArray());
            var opponent = await ContextOpponents.ChooseAsync(rc, you,
                $"{context.SourceName}: choose an opponent to pick the card", forOwnCards: true).ConfigureAwait(false);
            if (opponent is null || you.HasLost) return;

            var live = held.StillHere();
            var chosen = await PickForAnotherPlayer.PickAsync(rc, opponent, you, live, 1, pickedHelpThem: true,
                $"{context.SourceName}: choose a nonland card in {you.Name}'s graveyard for them to return to their hand")
                .ConfigureAwait(false);
            if (!you.HasLost && chosen is [var card] && held.StillHere().Contains(card))
                await Return(context, chosen, To).ConfigureAwait(false);
        }

        private async ValueTask OfferReturn(EffectContext context, IReadOnlyList<object> picks)
        {
            var you = context.Controller;
            // CR 608.2d: choosing zero targets leaves no possible action to offer.
            if (you.HasLost || picks is not [ICard { Zone: ZoneType.Graveyard } chosen]) return;
            var resolution = context.Resolution;
            if (await resolution.Decisions.MayAsync(you, resolution.Game,
                    $"Return {chosen.Name} to your hand?", Intent, context.SourceName, resolution.Ct).ConfigureAwait(false)
                && !you.HasLost)
                await Return(context, picks, To).ConfigureAwait(false);
        }
    }

    /// <summary>The one move of a graveyard return: every card in one call, so that what enters sees what enters with it
    /// (CR 603.6a). A card that left its graveyard, or is not a card, is left alone.</summary>
    private static ValueTask Return(EffectContext context, IReadOnlyList<object> picks, ReturnTo to,
        ZoneType from = ZoneType.Graveyard, bool suspectReturned = false,
        Func<Permanent, ValueTask>? onEntrant = null)
    {
        var you = context.Controller;
        var place = to.LibraryDestination();
        List<ZoneMove>? moves = null;
        foreach (var pick in picks)
        {
            if (pick is not ICard { Owner: { } owner } card || card.Zone != from) continue;
            (moves ??= new(picks.Count)).Add(to switch
            {
                ReturnTo.Battlefield battlefield => new ZoneMove(card, ZoneType.Battlefield,
                    battlefield.UnderOwnersControl ? owner : you, battlefield.Tapped)
                {
                    EntersWith = battlefield.WithCounter is { } counter ? (counter, 1) : null,
                },
                _ when place is not null => new ZoneMove(card, ZoneType.Library, owner) { LibraryIndex = place.Index(context) },
                _ => new ZoneMove(card, ZoneType.Hand, owner),
            });
        }

        if (moves is null) return ValueTask.CompletedTask;
        var zones = ResolvingGame.Zones(context.Resolution, null) ?? you.Game?.Services.Zones
            ?? moves[0].Card.Owner?.Game?.Services.Zones
            ?? Game.GameBuilder.BuildDetached().Services.Zones;
        if (suspectReturned || onEntrant is not null)
            return FollowEntrant(zones, context, moves, suspectReturned, onEntrant);
        return moves.Count > 1 && place is not null
            ? zones.MoveInLibraryOrderAsync(moves, context.Resolution)
            : zones.MoveCardsToAsync(moves, context.Resolution);
    }
    // CR 400.7j. The move reports the incarnation this spell returned, if it actually entered.
    private static async ValueTask FollowEntrant(ZoneService zones, EffectContext context, List<ZoneMove> moves,
        bool suspect, Func<Permanent, ValueTask>? onEntrant)
    {
        var finished = await zones.MoveCardsReportingAsync(moves, context.Resolution).ConfigureAwait(false);
        if (finished is [{ To: ZoneType.Battlefield, Result: { } entrant }]
            && moves is [{ Card: Permanent permanent }] && permanent.Ref == entrant && permanent.IsPresentOnBattlefield)
        {
            if (suspect) SuspectAction.Apply(permanent, entrant);
            if (onEntrant is not null) await onEntrant(permanent).ConfigureAwait(false);
        }
    }
}
