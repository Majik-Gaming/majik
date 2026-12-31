using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Rules;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    internal virtual bool WantsTopReveal(Game.GameContext game, ICard? source) =>
        !EmptiesLibrary(new(game.Self, source!, 0, game, []), game.Self);

    /// <summary>CR 701.20a, 608.2c. Offer to reveal the current top card, then follow the matching
    /// instruction only if this effect revealed it. Looking first is a separate instruction, as on Delver.</summary>
    public sealed record RevealTopIf(ObjectFilter Filter, EffectDef Then, EffectDef? Otherwise = null,
        bool LookFirst = false, LibraryLook? Before = null, int MinimumManaValue = 0) : EffectDef
    {
        public bool MayLook { get; init; }
        public bool SharesCreatureType { get; init; }

        internal override TriggerOffer EventAmountNeeds => Then.EventAmountNeeds | (Otherwise?.EventAmountNeeds ?? TriggerOffer.None)
            | (Before?.EventAmountNeeds ?? TriggerOffer.None);
        internal override IEnumerable<LinkDef> Links => Then.Links.Concat(Otherwise?.Links ?? []);
        internal override IEnumerable<EffectDef> InnerEffects => Present(Before, Then, Otherwise);

        internal override bool ReadsAnnouncedX => Then.ReadsAnnouncedX || Otherwise?.ReadsAnnouncedX == true || Before?.ReadsAnnouncedX == true;
        internal override bool ReadsCastSpellPower => Then.ReadsCastSpellPower || Otherwise?.ReadsCastSpellPower == true;
        internal override string? SelfWords => Then.SelfWords ?? Otherwise?.SelfWords;
        internal override BotIntent Intent => Then.Intent | (Otherwise?.Intent ?? BotIntent.None);
        public override bool DrawsAnnouncedX() => Then.DrawsAnnouncedX() || Otherwise?.DrawsAnnouncedX() == true;
        public override bool TakesLife() => Then.TakesLife() || Otherwise?.TakesLife() == true;

        // CR 401.2. Predict the greatest draw without inspecting a hidden card.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Math.Max(Then.CardsTakenFromLibrary(probe, player), Otherwise?.CardsTakenFromLibrary(probe, player) ?? 0);

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Math.Min(Then.LifeChange(probe, player), Otherwise?.LifeChange(probe, player) ?? 0);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (writer.Filter(Filter) is not { } filter || Then.SourceIn(writer) is not { } then) return null;
            var otherwise = Otherwise?.SourceIn(writer);
            if (Otherwise is not null && otherwise is null) return null;
            var alternative = otherwise is null ? "" : $", {otherwise}";
            var look = LookFirst ? ", LookFirst: true" : "";
            var before = Before?.SourceIn(writer);
            if (Before is not null && before is null) return null;
            var preparation = before is null ? "" : $", Before: {before}";
            var minimum = MinimumManaValue == 0 ? "" : $", MinimumManaValue: {DefinitionLiterals.Number(MinimumManaValue)}";
            var choices = SharesCreatureType ? " { MayLook = true, SharesCreatureType = true }"
                : MayLook ? " { MayLook = true }" : "";
            return $"new EffectDef.RevealTopIf({filter}, {then}{alternative}{look}{preparation}{minimum}){choices}";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            if (player.HasLost) return;
            if (Before is { } look)
                await LibraryKeywordAction.RunAsync([player], look.Operation, look.Count.Evaluate(context),
                    context.Resolution, revealMatch: Filter).ConfigureAwait(false);
            if (player.HasLost) return;
            if (await RevealAndFollowAsync(context).ConfigureAwait(false) || player.HasLost) return;
            if (Otherwise is not null) await Otherwise.Resolve(context).ConfigureAwait(false);
        }

        internal bool Matches(Card top, in LiveScope scope) =>
            LiveDefinition.Matches(Filter, scope, top) && SpellManaValue.With(top, x: 0) >= MinimumManaValue;

        private async ValueTask<bool> RevealAndFollowAsync(EffectContext context)
        {
            var player = context.Controller;
            var library = player.Zones.Library.CardsView;
            if (library.Count == 0 || library[0] is not Card top) return false;

            var rc = context.Resolution;
            var reference = top.Ref;
            var reason = context.SourceName is { Length: > 0 } source ? source : "Reveal";
            if (MayLook && (!await rc.Decisions.Ask(new YesNo(player,
                    new OptionalTopRevealPolicy.LookAtTopOffer("Look at the top card of your library?")
                        { View = rc.Game?.AsSeenBy(player), SourceName = reason }), rc.Ct).ConfigureAwait(false)
                || !StillOnTop())) return false;

            using var looking = LookFirst ? RevealAndChoose.ShowLibraryCards(player, [top], reason, reveals: false) : null;
            if (LookFirst)
            {
                if (MayLook) HiddenZoneReveals.RememberLibraryOrder([top], player);
                LookAt.Publish(ResolvingGame.EventBus(rc, null), player, player, ZoneType.Library, [top], reason);
            }
            if (MayLook && (!StillOnTop() || !Matches(top, context.Scope) || SharesCreatureType && !SharesWith(top, context)))
                return false;

            var known = SeatCardView.Of(player, top);
            var prompt = LookFirst && known.MayKnowFace ? $"Reveal {known.Name} from the top of your library?"
                : "Reveal the top card of your library?";
            var offer = new OptionalTopRevealPolicy.Offer(prompt, this)
            {
                View = rc.Game?.AsSeenBy(player),
                Source = context.Source,
                SourceName = reason,
            };
            var agreed = MayLook
                ? await rc.Decisions.Ask(RevealChoice(), rc.Ct).ConfigureAwait(false) is not null
                : await rc.Decisions.Ask(new YesNo(player, offer), rc.Ct).ConfigureAwait(false);
            if (!agreed || !StillOnTop()) return false;

            var matches = Matches(top, context.Scope);
            var revealed = RevealedTopCard.Of(top, player);
            using var showing = RevealAndChoose.ShowLibraryCards(player, [top], reason, reveals: true,
                eventBus: ResolvingGame.EventBus(rc, null), knownAfterDraw: true);
            if (!matches) return false;
            await Then.Resolve(context.WithRevealedTopCards([revealed])).ConfigureAwait(false);
            return true;

            bool StillOnTop() => player.IsInGame && library.Count != 0
                && ReferenceEquals(library[0], top) && top.Ref == reference;

            ChooseOne<ICard> RevealChoice() => new(player, offer with { MatchAlreadyChecked = true, Reason = DecisionReason.LookedAt }, [top], Optional: true)
            {
                Shown = [top],
                RebuildAfterDeparture = _ => StillOnTop() ? RevealChoice() : null,
            };
        }

        private static bool SharesWith(Card top, EffectContext context)
        {
            if (context.Source is not { } source) return false;
            // CR 113.7a, 205.3m, 608.2h, 702.73a. This also applies to kindred cards and changelings.
            var sourceTypes = context.SourceView is ObjectSnapshot snapshot
                ? snapshot.DamageCharacteristics?.Subtypes
                : CurrentCharacteristics.Subtypes(source);
            return sourceTypes is not null && sourceTypes.Any(type =>
                CreatureTypes.IsCreatureType(type) && CurrentCharacteristics.HasSubtype(top, type));
        }
    }

    /// <summary>Rule 701.27. Transform this permanent if it is still the source object.</summary>
    public sealed record TransformSelf : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Source is { } source && !context.SourceHasLeft)
                Primitives.Transforming.Transform(context.Resolution, source);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>CR 710.4. Flip this battlefield object once.</summary>
    public sealed record FlipSelf : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context)
        {
            if (!context.SourceHasLeft && context.Source is { IsPresentOnBattlefield: true, IsFlipped: false } source)
                source.Flip();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Rule 701.28. Convert this permanent if it is still the source object.</summary>
    public sealed record ConvertSelf : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Source is { } source && !context.SourceHasLeft)
                Primitives.Transforming.Convert(context.Resolution, source);
            return ValueTask.CompletedTask;
        }
    }
}
