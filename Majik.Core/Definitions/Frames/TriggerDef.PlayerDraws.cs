using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>"Whenever you, an opponent or a player draws a card" (CR 121.1, 603.2), once for each card drawn
    /// (CR 121.2), "draw your second card each turn", once for the draw that is that number in the drawer's turn, and
    /// "draws a card except the first one they draw in each of their draw steps" (CR 504.1).</summary>
    public sealed record PlayerDraws : TriggerDef
    {
        public PlayerDraws(TriggerPlayer who, int? nth = null, bool exceptFirstInDrawStep = false)
        {
            if (who is not (TriggerPlayer.You or TriggerPlayer.AnOpponent or TriggerPlayer.APlayer))
                throw new ArgumentOutOfRangeException(nameof(who));
            if (nth is < 2 or > 5) throw new ArgumentOutOfRangeException(nameof(nth));
            if (nth is not null && exceptFirstInDrawStep) throw new ArgumentException("A numbered draw has no exception.", nameof(exceptFirstInDrawStep));
            Who = who;
            Nth = nth;
            ExceptFirstInDrawStep = exceptFirstInDrawStep;
        }

        public TriggerPlayer Who { get; }

        /// <summary>The number of the draw in the drawer's turn (2 to 5), or null for every draw.</summary>
        public int? Nth { get; }

        /// <summary>The first card the drawer draws in each of their draw steps is left out (CR 504.1).</summary>
        public bool ExceptFirstInDrawStep { get; }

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
            if (occurrence is not CardDrawnEvent drawn || words.Nth is { } nth && drawn.Ordinal != nth
                || words.ExceptFirstInDrawStep && drawn.FirstOfDrawStep) return false;
            if (words.Who != TriggerPlayer.APlayer)
            {
                // CR 109.5, 102.3: "you" is the ability's controller as it triggers, and an opponent is on the other side.
                var you = Triggers.You(ability, builtFor);
                if (words.Who == TriggerPlayer.You ? !ReferenceEquals(drawn.Player, you)
                    : !ContextOpponents.AreOpposed(you, drawn.Player))
                    return false;
            }

            if (ability is TriggeredAbility firing) firing.SetTriggeringPlayer(drawn.Player);
            return true;
        }
    }
}
