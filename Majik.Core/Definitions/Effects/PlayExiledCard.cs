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
    /// (CR 607.2a). If that link contains several cards, the effect offers each (CR 607.3).
    /// A spell is cast through the game's cast path (its targets, additional costs and choices as for any cast; X is 0, CR 107.3b); a
    /// land is played only on its controller's own turn and with a land play left, else that part of the effect is ignored and the card stays
    /// (CR 305.2b, 305.3). The main phase and the empty stack of a land play taken with priority are not asked (CR 608.2g). The player is
    /// asked, and shown the card by name, only if they may look at it (CR 702.75a, 406.3): no other seat learns it from an offer, a refusal or
    /// a condition that fails. This is not a permission that lasts (<see cref="Keywords.ExilePlayPermission"/>): the card is played now or not.</summary>
    public sealed record PlayExiledCard(ConditionDef? If = null) : EffectDef
    {
        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Source is not { } source || context.Resolution.Game is not { } game) return;
            if (If is not null && !If.Holds(context)) return;
            var you = context.Controller;
            var rc = context.Resolution;
            var free = EffectCast.WithoutPaying();
            var cast = game.CastWhileResolving;
            var whyNotCast = game.WhyNotCastWhileResolving;
            foreach (var card in rc.ExiledWith(source))
            {
                if (you.HasLost) return;
                if (card.Zone != ZoneType.Exile) continue;
                var hidden = card is Card { IsExiledFaceDown: true } faceDown ? faceDown : null;
                Face land;
                bool canCast;
                string question;
                using (hidden?.ReadExiledFaceForPlay())
                {
                    land = LandFaces(card, you, game);
                    canCast = cast is not null && whyNotCast is not null && whyNotCast(you, card, free) is null;
                    if (land == Face.None && !canCast) continue;
                    question = Question(card, you, source.Name);
                }

                if (!await rc.Decisions.MayAsync(you, game, question, BotIntent.CardAdvantage, source.Name, rc.Ct).ConfigureAwait(false))
                    continue;
                if (you.HasLost) return;
                var asLand = await AsALandAsync(land, canCast, rc, you, game).ConfigureAwait(false);
                using var playFace = hidden?.ReadExiledFaceForPlay();
                if (asLand is { } face)
                    await game.PlayLandWhileResolving!(you, card, face == Face.Back, rc, rc.Ct).ConfigureAwait(false);
                else
                    await cast!(you, card, free, rc.Ct).ConfigureAwait(false);
            }
        }

        private enum Face { None, Front, Back, Both }

        // The face of the card, if any, that the effect could play as a land now (CR 305.1, 712.3): the front is one when it is a land,
        // the back when the card is a modal double-faced card whose back is a land. Judged by the game's own land play.
        private static Face LandFaces(ICard card, Player you, GameContext game)
        {
            if (game.WhyNotPlayLandWhileResolving is not { } whyNot || game.PlayLandWhileResolving is null) return Face.None;
            var front = CurrentTypes.HasType(card, CardType.Land) && whyNot(you, card, false) is null;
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

        // The question names the card only to a player who may look at it (CR 702.75a): nobody else is told what it is.
        private static string Question(ICard card, Player you, string source) =>
            card is Card { IsExiledFaceDown: true } hidden && !hidden.MayLookAtFaceDownExile(you)
                ? $"Play the card exiled with {source} without paying its mana cost?"
                : $"Play {card.Name} without paying its mana cost?";
    }
}
