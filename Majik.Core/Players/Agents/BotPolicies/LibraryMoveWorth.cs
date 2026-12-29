using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Values publicly visible permanents and graveyard cards without inspecting a library.</summary>
internal static class LibraryMoveWorth
{
    internal static bool WorthTargeting(EffectDef.PutIntoLibrary move, TargetSpec spec, ICard spell, GameContext game,
        Func<TargetSpec, TargetChooser, IReadOnlyList<object>>? pool = null)
    {
        var chooser = new TargetChooser(game.Self, spell, SourceIsSpell: true);
        return TargetEvaluator.AnyCandidate(spec, pool?.Invoke(spec, chooser) ?? TargetEvaluator.Pool(spec, game, chooser),
            chooser, candidate => move.InstructionTargetValue(game, candidate) is > 0);
    }

    internal static int For(GameContext game, ICard card, LibraryPosition place)
    {
        if (card is Permanent { IsPresentOnBattlefield: true } permanent)
        {
            if (permanent.Controller == game.Self)
                return permanent.Owner == game.Self && !permanent.IsToken
                    && (SacrificeSituation.IsDoomed(permanent) || SacrificeSituation.IsAboutToBeStolen(permanent, game.Self))
                    ? Math.Max(1, SacrificeTradePolicy.Value(permanent) / 2) : -4;

            // Top denies a draw and bottom/shuffle put the card out of reach. A token is lost at every position.
            var drawDelay = place == LibraryPosition.Top ? 2 : 1;
            if (place == LibraryPosition.Top && game.TurnNumber <= 5 && CurrentCharacteristics.HasType(permanent, CardType.Land))
                drawDelay += 3;
            return SacrificeTradePolicy.Value(permanent) + (permanent.IsToken ? 3 : drawDelay);
        }

        if (card.Zone != ZoneType.Graveyard) return 0;
        var value = Math.Max(1, SacrificeTradePolicy.CardValue(card));
        if (card.Owner == game.Self) return place is LibraryPosition.Top or LibraryPosition.ChooseEnd ? value : 0;
        if (place is not (LibraryPosition.Bottom or LibraryPosition.Shuffled or LibraryPosition.ChooseEnd)) return -value;
        return GraveyardHateActivationPolicy.UsableFromGraveyard(card) ? value + 1 : 1;
    }
}
