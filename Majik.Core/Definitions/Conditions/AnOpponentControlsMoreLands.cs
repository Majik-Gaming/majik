using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>"An opponent controls more lands than you" (CR 102.2, 109.5): one opponent who is still in the game is
    /// enough, and it may be another one each time it is asked (CR 603.4). It looks at the battlefield as it is asked,
    /// through the layers for what is a land.</summary>
    public sealed record AnOpponentControlsMoreLands : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("Lands are compared between players, not asked of an object.");

        internal override bool Holds(EffectContext context) => Of(context.Controller);

        internal override bool Holds(Permanent source, Player you) => Of(you);

        internal override bool HoldsFor(Player you, Card spell, IEnumerable<Player>? roster = null) => Of(you);

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => static firing => Of(firing.Controller);

        /// <summary>Whether one still would with <paramref name="more"/> lands added to yours.</summary>
        internal static bool Of(Player you, int more = 0)
        {
            if (you.Game is not { } game) return false;
            var own = Lands(you);
            foreach (var other in game.Players)
                if (other.IsInGame && game.AreOpponents(you.Id, other.Id) && Lands(other) > own + more)
                    return true;
            return false;
        }

        private static int Lands(Player player)
        {
            var battlefield = player.Zones.Battlefield.CardsView;
            var count = 0;
            for (var i = 0; i < battlefield.Count; i++)
                if (battlefield[i] is Permanent { IsPresentOnBattlefield: true } land
                    && ReferenceEquals(land.Controller, player) && CurrentCharacteristics.HasType(land, CardType.Land))
                    count++;
            return count;
        }
    }
}
