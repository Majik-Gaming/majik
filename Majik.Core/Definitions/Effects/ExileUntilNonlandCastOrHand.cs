using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Exile through the first nonland card, then cast it now up to the printed spell value limit or put it
    /// into hand. Earlier cards stay exiled (CR 406.2, 608.2c, 608.2g, 118.9).</summary>
    [CastsWhileResolving]
    public sealed record ExileUntilNonlandCastOrHand(int MaximumManaValue) : EffectDef
    {
        public int MaximumManaValue { get; } = MaximumManaValue is >= 0 and < int.MaxValue
            ? MaximumManaValue : throw new ArgumentOutOfRangeException(nameof(MaximumManaValue));

        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.ExileUntilNonlandCastOrHand({DefinitionLiterals.Number(MaximumManaValue)})";

        internal override ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            var resolution = context.Resolution;
            return ExileFromLibraryUntil.RunAsync(you, resolution, ExileFromLibraryUntil.Nonland, async (found, zones) =>
            {
                var exiled = found.Ref;
                if (await new ResolvingCastOffer(you, EffectCast.WithoutPayingUpTo(MaximumManaValue))
                        .FromExileAsync(resolution, found, exiled, context.SourceName).ConfigureAwait(false)) return;

                if (!you.HasLost && found.Zone == ZoneType.Exile && found.Ref == exiled)
                    await zones.MoveCardAsync(found, ZoneType.Exile, ZoneType.Hand, resolution).ConfigureAwait(false);
            });
        }
    }
}
