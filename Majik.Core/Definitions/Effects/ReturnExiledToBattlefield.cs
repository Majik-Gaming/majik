using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Return the exiled card to the battlefield under its owner's control" (CR 607.2a, 400.7, 110.2a): each card
    /// the ability's source exiled that is still in exile, all of them in one entry (CR 603.6a), an Aura choosing its host
    /// as it enters (CR 303.4f). The source is the object the ability is of, so one that has left reads its own cards
    /// (CR 608.2h).</summary>
    public sealed record ReturnExiledToBattlefield : EffectDef
    {
        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Source is not { } source) return;
            var entries = context.Resolution.ExiledWith(source)
                .Where(card => card.Owner is not null && card.Zone == ZoneType.Exile)
                .Select(card => new ZoneMove(card, ZoneType.Battlefield, card.Owner) { ExpectedObject = ((Card)card).Ref })
                .ToList();
            if (entries.Count == 0) return;
            await ZoneService.PutOntoBattlefieldAsync(entries, context.Resolution, ResolvingGame.Zones(context.Resolution, null))
                .ConfigureAwait(false);
        }
    }
}
