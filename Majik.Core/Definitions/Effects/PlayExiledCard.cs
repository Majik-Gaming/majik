using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"You may play the exiled card without paying its mana cost [if &lt;condition&gt;]" (CR 608.2g, 118.9, 305.1, 607.2a): the
    /// card the ability's source exiled (hideaway, CR 702.75a), played as the ability resolves. The condition is part of the effect (CR 608.2c),
    /// asked as it resolves, with "you" the ability's controller (CR 109.5) and the source as it is or as it left (CR 400.7); when it does not
    /// hold, nothing happens and the card stays exiled. The cards are the ones this object exiled, never another object's, even of the same card
    /// (CR 607.2a). If that link contains several cards, the controller chooses which to play. With <see cref="AtMostOne"/>,
    /// the instruction offers a single play from those options (CR 607.3, 608.2g).
    /// A spell is cast through the game's cast path (its targets, additional costs and choices as for any cast; X is 0, CR 107.3b); a
    /// land is played only on its controller's own turn and with a land play left, else that part of the effect is ignored and the card stays
    /// (CR 305.2b, 305.3). The main phase and the empty stack of a land play taken with priority are not asked (CR 608.2g). The player is
    /// asked, and shown the card by name, only if they may look at it (CR 702.75a, 406.3): no other seat learns it from an offer, a refusal or
    /// a condition that fails. This is not a permission that lasts (<see cref="Keywords.ExilePlayPermission"/>): the card is played now or not.</summary>
    [CastsWhileResolving]
    public sealed record PlayExiledCard(ConditionDef? If = null) : EffectDef
    {
        /// <summary>The instruction offers one of the linked cards (CR 607.3). The choice belongs to this resolution.</summary>
        public bool AtMostOne { get; init; }

        internal override string? SourceIn(CardText.DefinitionSourceWriter writer) =>
            AtMostOne && If is null ? "new EffectDef.PlayExiledCard { AtMostOne = true }" : null;

        internal override Func<GameContext, object, bool> WouldChangeSource => CouldPlayNow;

        private bool CouldPlayNow(GameContext game, object source)
        {
            var you = game.Self;
            // This is a bot decision aid. CR 602.2 and 608.2c still allow activation before the condition holds.
            if (source is not Permanent permanent || you.HasLost || If is not null && !If.Holds(permanent, you))
                return false;

            var linked = permanent.ExiledWithActiveAbilities();
            if (linked.Count == 0) return false;

            var free = EffectCast.WithoutPaying();
            foreach (var card in linked.OfType<Card>())
            {
                // CR 406.3 and 702.75a: the bot can't rule out a play by inspecting a card this seat may not look at.
                if (card.IsExiledFaceDown && !card.MayLookAtFaceDownExile(you)) return true;
                var (land, canCast) = WaysToPlay(card, you, game, free);
                if (land != Face.None || canCast) return true;
            }
            return false;
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Source is not { } source || context.Resolution.Game is not { } game) return;
            if (If is not null && !If.Holds(context)) return;
            var you = context.Controller;
            var rc = context.Resolution;
            var linked = rc.ExiledWith(source);
            if (linked.Count == 0) return;

            var free = EffectCast.WithoutPaying();
            var remaining = linked.OfType<Card>().Select(card => (Card: card, card.Ref)).ToList();
            var playable = new List<PlayOption>(remaining.Count);
            while (remaining.Count > 0 && !you.HasLost)
            {
                // Recheck the remaining objects after each play (CR 400.7, 608.2g). An earlier play can alter a later one's legality.
                playable.Clear();
                for (var i = 0; i < remaining.Count; i++)
                {
                    var (candidate, reference) = remaining[i];
                    if (candidate.Ref != reference || candidate.Zone != ZoneType.Exile) continue;
                    var (land, canCast) = WaysToPlay(candidate, you, game, free);
                    if (land != Face.None || canCast) playable.Add(new PlayOption(i, candidate, land, canCast));
                }
                if (playable.Count == 0) return;

                var selected = await ChoosePlayAsync(playable, source.Name, rc, you, game).ConfigureAwait(false);
                if (selected is not { } option || you.HasLost) return;
                // An offered object can be tried once during this resolution, even if its cast is canceled.
                remaining.RemoveAt(option.Index);
                var asLand = await AsALandAsync(option.Land, option.CanCast, rc, you, game).ConfigureAwait(false);
                using var playFace = InspectHiddenFace(option.Card);
                if (asLand is { } face)
                    await game.PlayLandWhileResolving!(you, option.Card, face == Face.Back, rc, rc.Ct).ConfigureAwait(false);
                else
                    await game.CastWhileResolving!(you, option.Card, free, rc.Ct).ConfigureAwait(false);
                if (AtMostOne) return;
            }
        }

        private readonly record struct PlayOption(int Index, Card Card, Face Land, bool CanCast);

        private static (Face Land, bool CanCast) WaysToPlay(Card card, Player you, GameContext game, EffectCast free)
        {
            using var face = InspectHiddenFace(card);
            var land = LandFaces(card, you, game);
            var canCast = game.CastWhileResolving is not null && game.WhyNotCastWhileResolving is { } whyNot
                && whyNot(you, card, free) is null;
            return (land, canCast);
        }

        private static IDisposable? InspectHiddenFace(Card card) => card.IsExiledFaceDown ? card.ReadExiledFaceForPlay() : null;

        private static async ValueTask<PlayOption?> ChoosePlayAsync(
            List<PlayOption> playable, string source, ResolutionContext rc, Player you, GameContext game)
        {
            if (playable.Count == 1)
            {
                var only = playable[0];
                var name = NameVisibleTo(only.Card, you, $"the card exiled with {source}");
                return await rc.Decisions.MayAsync(you, game, $"Play {name} without paying its mana cost?",
                    BotIntent.CardAdvantage, source, rc.Ct).ConfigureAwait(false) ? only : null;
            }

            var labels = playable.Select(option => NameVisibleTo(option.Card, you, $"Face-down card {option.Index + 1}")).ToList();
            labels.Add("Done");
            var chosen = await rc.Decisions.Ask(new ChooseOption(you,
                new DecisionContext(DecisionReason.CastWay, "Choose a linked card to play") { View = game }, labels),
                rc.Ct).ConfigureAwait(false);
            return chosen is [var index] && (uint)index < (uint)playable.Count ? playable[index] : null;
        }

        private enum Face { None, Front, Back, Both }

        // The face of the card, if any, that the effect could play as a land now (CR 305.1, 712.3): the front is one when it is a land,
        // the back when the card is a modal double-faced card whose back is a land. Judged by the game's own land play.
        private static Face LandFaces(ICard card, Player you, GameContext game)
        {
            if (game.WhyNotPlayLandWhileResolving is not { } whyNot || game.PlayLandWhileResolving is null) return Face.None;
            var front = CurrentCharacteristics.HasType(card, CardType.Land) && whyNot(you, card, false) is null;
            var back = card is Card { MdfcState: { CanCastEitherFace: true, CastableBackFace.IsLand: true } } && whyNot(you, card, true) is null;
            return front && back ? Face.Both : front ? Face.Front : back ? Face.Back : Face.None;
        }

        // Which way a card that can be played in more than one is: a land face or the cast. Null is the cast.
        private static async ValueTask<Face?> AsALandAsync(Face land, bool canCast, ResolutionContext rc, Player you, GameContext game)
        {
            if (land == Face.None) return null;
            if (!canCast && land != Face.Both) return land;
            var labels = new List<string>();
            var faces = new List<Face?>();
            if (canCast) { labels.Add("Cast it"); faces.Add(null); }
            if (land is Face.Front or Face.Both) { labels.Add("Play it as a land"); faces.Add(Face.Front); }
            if (land is Face.Back or Face.Both) { labels.Add("Play its back face as a land"); faces.Add(Face.Back); }
            var chosen = await rc.Decisions.Ask(
                new ChooseOption(you, new DecisionContext(DecisionReason.CastWay) { View = game }, labels), rc.Ct).ConfigureAwait(false);
            return faces[chosen is { Count: > 0 } && chosen[0] >= 0 && chosen[0] < faces.Count ? chosen[0] : 0];
        }

        // CR 406.3 and 702.75a: public options carry no hidden names, even when the rules probe the card's face.
        private static string NameVisibleTo(Card card, Player you, string concealed)
        {
            if (card.IsExiledFaceDown && !card.MayLookAtFaceDownExile(you)) return concealed;
            using var face = InspectHiddenFace(card);
            return card.Name;
        }
    }
}
