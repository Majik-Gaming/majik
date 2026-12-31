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
    /// <summary>CR 701.20a, 608.2c. Offer to reveal the current top card, then follow the matching
    /// instruction only if this effect revealed it. Looking first is a separate instruction, as on Delver.</summary>
    public sealed record RevealTopIf(ObjectFilter Filter, EffectDef Then, EffectDef? Otherwise = null,
        bool LookFirst = false, LibraryLook? Before = null, int MinimumManaValue = 0) : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Then.EventAmountNeeds | (Otherwise?.EventAmountNeeds ?? TriggerOffer.None)
            | (Before?.EventAmountNeeds ?? TriggerOffer.None);
        internal override IEnumerable<LinkDef> Links => Then.Links.Concat(Otherwise?.Links ?? []);
        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Before?.CausesWatchedAction(trigger) == true || Then.CausesWatchedAction(trigger)
            || Otherwise?.CausesWatchedAction(trigger) == true;

        internal override bool ContainsModalChoice => Then.ContainsModalChoice || Otherwise?.ContainsModalChoice == true;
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
            return $"new EffectDef.RevealTopIf({filter}, {then}{alternative}{look}{preparation}{minimum})";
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
            using var looking = LookFirst ? RevealAndChoose.ShowLibraryCards(player, [top], reason, reveals: false) : null;
            if (LookFirst) LookAt.Publish(ResolvingGame.EventBus(rc, null), player, player, ZoneType.Library, [top], reason);
            var known = SeatCardView.Of(player, top);
            var prompt = LookFirst && known.MayKnowFace ? $"Reveal {known.Name} from the top of your library?"
                : "Reveal the top card of your library?";
            var offer = new OptionalTopRevealPolicy.Offer(prompt, this)
            {
                View = rc.Game?.AsSeenBy(player),
                Source = context.Source,
                SourceName = reason,
            };
            if (!await rc.Decisions.Ask(new YesNo(player, offer), rc.Ct).ConfigureAwait(false)
                || player.HasLost || library.Count == 0 || !ReferenceEquals(library[0], top) || top.Ref != reference)
                return false;

            var matches = Matches(top, context.Scope);
            var revealed = new RevealedTopCard(reference, player.Id, CurrentCharacteristics.HasType(top, CardType.Land),
                CurrentCharacteristics.HasType(top, CardType.Creature), SpellManaValue.With(top, x: 0));
            using var showing = RevealAndChoose.ShowLibraryCards(player, [top], reason, reveals: true,
                eventBus: ResolvingGame.EventBus(rc, null), knownAfterDraw: true);
            if (!matches) return false;
            await Then.Resolve(context.WithRevealedTopCards([revealed])).ConfigureAwait(false);
            return true;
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
