using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 110.2, 608.2c. The turn remembers the controller of each land as it entered.</summary>
    internal sealed record LandEnteredUnderYourControl : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("Land entry is a fact about the turn.");

        internal override bool Holds(EffectContext context) =>
            ResolvingGame.TurnState(context.Resolution)?.LandEnteredThisTurn(context.Controller) ?? Happened(context.Controller);

        internal override bool Holds(Permanent source, Player you) => Happened(you);
        internal override bool HoldsFor(Player you, Card spell, IEnumerable<Player>? roster = null) => Happened(you);
        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => static firing => Happened(firing.Controller);

        private static bool Happened(Player player) =>
            player.Game?.Services.TurnState.LandEnteredThisTurn(player) == true;
    }
}
