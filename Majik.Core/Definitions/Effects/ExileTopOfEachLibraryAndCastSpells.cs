using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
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

            var choice = resolution.ForObject(new DecisionContext(DecisionReason.CastOffer, "Choose the next spell to cast for free")
            {
                View = game,
                Intent = Intent,
            });
            await ExiledCastBatch.ResolveAsync(resolution, zones, caster, moves, FreeCast.Unrestricted, choice,
                maximumCasts: int.MaxValue).ConfigureAwait(false);
        }
    }
}
