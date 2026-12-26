using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Exile through the first nonland card, then cast it now up to the printed spell value limit or put it
    /// into hand. Earlier cards stay exiled (CR 406.2, 608.2c, 608.2g, 118.9).</summary>
    public sealed record ExileUntilNonlandCastOrHand(int MaximumManaValue) : EffectDef
    {
        public int MaximumManaValue { get; } = MaximumManaValue is >= 0 and < int.MaxValue
            ? MaximumManaValue : throw new ArgumentOutOfRangeException(nameof(MaximumManaValue));

        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.ExileUntilNonlandCastOrHand({DefinitionLiterals.Number(MaximumManaValue)})";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            var resolution = context.Resolution;
            var zones = ResolvingGame.Zones(resolution, null) ?? you.Game?.Services.Zones;
            if (zones is null) return;

            var library = you.Zones.Library.CardsView;
            Card? found = null;
            // Resolve each move before inspecting the exiled card. A replacement can redirect a nonland,
            // which leaves the instruction looking for the first nonland actually exiled (CR 406.2, 608.2c, 614.6).
            while (!you.HasLost && library.Count > 0 && library[0] is Card top)
            {
                await zones.MoveCardAsync(top, ZoneType.Library, ZoneType.Exile, resolution).ConfigureAwait(false);
                if (top.Zone == ZoneType.Exile && !CurrentCharacteristics.HasType(top, CardType.Land))
                {
                    found = top;
                    break;
                }
                // CR 609.3: a replaced move that leaves the top card in place cannot make the instruction advance.
                if (library.Count > 0 && ReferenceEquals(library[0], top)) return;
            }
            if (found is null || you.HasLost) return;

            var exiled = found.Ref;
            bool StillInExile() => !you.HasLost && found.Zone == ZoneType.Exile && found.Ref == exiled;

            // The limit belongs to the proposed spell, so a card with multiple castable faces is evaluated per way.
            var free = EffectCast.WithoutPaying(MaximumManaValue + 1);
            if (resolution.Game is { CastWhileResolving: { } cast, WhyNotCastWhileResolving: { } whyNot } game
                && whyNot(you, found, free) is null
                && await resolution.Decisions.MayCastAsync(you, game, found, free, $"Cast {found.Name} without paying its mana cost?",
                    BotIntent.CardAdvantage, context.SourceName, resolution.Ct).ConfigureAwait(false)
                && StillInExile() && await cast(you, found, free, resolution.Ct).ConfigureAwait(false)) return;

            if (StillInExile())
                await zones.MoveCardAsync(found, ZoneType.Exile, ZoneType.Hand, resolution).ConfigureAwait(false);
        }
    }
}
