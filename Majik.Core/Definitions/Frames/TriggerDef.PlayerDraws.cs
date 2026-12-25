using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>"Whenever you, an opponent or a player draws a card" (CR 121.1, 603.2), once for each card drawn
    /// (CR 121.2), and "draw your second card each turn", once for the draw that is that number in the drawer's turn.</summary>
    public sealed record PlayerDraws : TriggerDef
    {
        public PlayerDraws(TriggerPlayer who, int? nth = null)
        {
            if (who is not (TriggerPlayer.You or TriggerPlayer.AnOpponent or TriggerPlayer.APlayer))
                throw new ArgumentOutOfRangeException(nameof(who));
            if (nth is < 2 or > 5) throw new ArgumentOutOfRangeException(nameof(nth));
            Who = who;
            Nth = nth;
        }

        public TriggerPlayer Who { get; }

        /// <summary>The number of the draw in the drawer's turn (2 to 5), or null for every draw.</summary>
        public int? Nth { get; }

        // CR 603.2: "that player" is the drawer. "You" is already the controller.
        internal override Referent Referent => Who == TriggerPlayer.You ? Referent.None : Referent.TriggeringPlayer;

        internal override string Words => CardText.Families.PlayerDrawsTriggerFamily.WordsOf(this);

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => new DrawWatch(this, builtFor);
    }

    /// <summary>The watch for <see cref="PlayerDraws"/>. It holds the words and the player it was built for and nothing
    /// of a game, so a copy of the game carries it. The draw's number is the event's (CR 603.2): a match held back does not
    /// read the count of a later draw.</summary>
    private sealed class DrawWatch(PlayerDraws words, Player builtFor) : ICopiableRulesTrigger
    {
        public Type EventType => typeof(CardDrawnEvent);

        public bool Matches(GameEvent occurrence, ITriggeredAbility ability)
        {
            if (occurrence is not CardDrawnEvent drawn || words.Nth is { } nth && drawn.Ordinal != nth) return false;
            if (words.Who != TriggerPlayer.APlayer)
            {
                // CR 109.5, 102.3: "you" is the ability's controller as it triggers, and an opponent is on the other side.
                var you = Triggers.You(ability, builtFor);
                if (words.Who == TriggerPlayer.You ? !ReferenceEquals(drawn.Player, you)
                    : ReferenceEquals(drawn.Player, you) || you.Game?.AreOpponents(you.Id, drawn.Player.Id) == false)
                    return false;
            }

            if (ability is TriggeredAbility firing) firing.SetTriggeringPlayer(drawn.Player);
            return true;
        }
    }
}
