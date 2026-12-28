using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 400.7, 401.4, 608.2b, 608.2g–h. Count once, exile from the target opponent's library together,
    /// offer one instant or sorcery cast for free, then put the remaining exiled objects on the random bottom.</summary>
    [CastsWhileResolving]
    internal sealed record ExileOpponentLibraryAndCastSpell(int TargetSlot, QuantityDef Count) : EffectDef
    {
        private static readonly EffectCast FreeSpell =
            EffectCast.WithoutPaying().OfKinds(ResolvingSpellKinds.Instant | ResolvingSpellKinds.Sorcery);

        internal override BotIntent Intent => BotIntent.CardAdvantage;
        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Count.SourceIn(writer) is { } count
                ? $"new EffectDef.ExileOpponentLibraryAndCastSpell({DefinitionLiterals.Number(TargetSlot)}, {count})" : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var caster = context.Controller;
            if (caster.HasLost || context.Target(TargetSlot) is not Player { IsInGame: true } opponent
                || !ContextOpponents.AreOpposed(caster, opponent) || resolution.Game is not { } game
                || ResolvingGame.Zones(resolution, null) is not { } zones) return ValueTask.CompletedTask;

            var library = opponent.Zones.Library.CardsView;
            var count = Math.Clamp(Count.Evaluate(context), 0, library.Count);
            if (count == 0) return ValueTask.CompletedTask;
            var moves = new List<ZoneMove>(count);
            for (var i = 0; i < count; i++)
                if (library[i] is Card card)
                    moves.Add(new ZoneMove(card, ZoneType.Exile) { ExpectedObject = card.Ref });

            var offer = resolution.ForObject(new DecisionContext(DecisionReason.CastOffer,
                "Choose an instant or sorcery spell to cast for free")
            {
                View = game,
                Intent = Intent,
                Casting = FreeSpell,
            });
            return ExiledCastBatch.ResolveAsync(resolution, zones, caster, moves, FreeSpell, offer,
                maximumCasts: 1, bottomFor: opponent);
        }
    }
}
