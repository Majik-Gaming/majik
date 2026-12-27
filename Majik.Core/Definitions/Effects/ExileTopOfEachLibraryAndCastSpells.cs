using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Exile one card from each library as a single event. The ability's controller may cast spells
    /// from those exiled objects now, in any order, without paying their mana costs (CR 118.9, 400.7, 406.2, 608.2g).</summary>
    [CastsWhileResolving]
    public sealed record ExileTopOfEachLibraryAndCastSpells : EffectDef
    {
        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.ExileTopOfEachLibraryAndCastSpells()";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var caster = context.Controller;
            if (resolution.Game is not { } game || caster.HasLost
                || ResolvingGame.Zones(resolution, null) is not { } zones) return;

            var moves = new List<ZoneMove>(game.AllPlayers.Count);
            foreach (var player in game.AllPlayers)
            {
                var library = player.Zones.Library.CardsView;
                if (!player.HasLost && library.Count > 0 && library[0] is Card top)
                    moves.Add(new ZoneMove(top, ZoneType.Exile) { ExpectedObject = top.Ref });
            }

            if (moves.Count == 0) return;
            var committed = await zones.MoveCardsReportingAsync(moves, resolution).ConfigureAwait(false);
            if (game is not { CastWhileResolving: { } cast, WhyNotCastWhileResolving: { } whyNot }) return;

            // CR 400.7, 614.6. Only a committed library-to-exile move of the named object gives us its successor.
            var exiled = committed.Where(move => move is { From: ZoneType.Library, To: ZoneType.Exile })
                .ToDictionary(move => move.Original.CardId,
                    move => move.Original with { Incarnation = move.Original.Incarnation + 1 });
            var free = FreeCast.Unrestricted;
            var choice = resolution.ForObject(new DecisionContext(DecisionReason.CastOffer, "Choose the next spell to cast for free")
            {
                View = game,
                Intent = Intent,
            });
            bool StillExiled(Card card, ObjectRef reference) =>
                !card.HasLeftTheGame && card.Zone == ZoneType.Exile && !card.IsExiledFaceDown && card.Ref == reference;
            IReadOnlyList<ICard> Available() => moves.Select(move => (Card)move.Card)
                .Where(card => exiled.TryGetValue(card.InstanceId, out var reference) && StillExiled(card, reference)
                    && whyNot(caster, card, free) is null)
                .ToArray();

            // Each announcement can change the legality of the remaining spells, including which targets are on the stack.
            while (!caster.HasLost && Available() is { Count: > 0 } options)
            {
                var question = new ChooseOne<ICard>(caster, choice, options, Optional: true)
                {
                    RebuildAfterDeparture = original => !caster.HasLost && Available() is { Count: > 0 } live
                        ? (ChooseOne<ICard>)original with { Options = live } : null,
                };
                var selected = await resolution.Decisions.Ask(question, resolution.Ct).ConfigureAwait(false);
                if (selected is not Card chosen || caster.HasLost) break;
                if (exiled.Remove(chosen.InstanceId, out var reference) && StillExiled(chosen, reference))
                    await cast(caster, chosen, free, resolution.Ct).ConfigureAwait(false);
            }
        }
    }
}
