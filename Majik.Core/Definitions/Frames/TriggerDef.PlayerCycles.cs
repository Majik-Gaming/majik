using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>"Whenever you, an opponent or a player cycles [a|another] card" (CR 702.29c, 603.2): the cost was paid,
    /// with cycling or typecycling (CR 702.29f), whether or not the ability resolves. "Cycle or discard" is another event
    /// (CR 702.29d).</summary>
    public sealed record PlayerCycles : TriggerDef
    {
        public PlayerCycles(TriggerPlayer who, bool another = false)
        {
            if (who is not (TriggerPlayer.You or TriggerPlayer.AnOpponent or TriggerPlayer.APlayer))
                throw new ArgumentOutOfRangeException(nameof(who));
            Who = who;
            Another = another;
        }

        public TriggerPlayer Who { get; }

        /// <summary>"Another card": not this one.</summary>
        public bool Another { get; }

        // CR 603.2: "that player" is the one who cycled. "You" is already the controller.
        internal override Referent Referent => Who == TriggerPlayer.You ? Referent.None : Referent.TriggeringPlayer;

        internal override string Words => CardText.Families.PlayerCyclesTriggerFamily.WordsOf(this);

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => new PlayerCycleWatch(this, builtFor);
    }

    /// <summary>The watch for <see cref="PlayerCycles"/>. It holds no game object, so a copy of the game carries it.</summary>
    private sealed class PlayerCycleWatch(PlayerCycles words, Player builtFor) : ICopiableRulesTrigger
    {
        public Type EventType => typeof(CardCycledEvent);

        public bool Matches(GameEvent occurrence, ITriggeredAbility ability)
        {
            if (occurrence is not CardCycledEvent cycled
                || words.Another && ReferenceEquals(cycled.Card, ability.Source)) return false;
            if (words.Who != TriggerPlayer.APlayer)
            {
                // CR 109.5, 102.3.
                var you = Triggers.You(ability, builtFor);
                if (words.Who == TriggerPlayer.You ? !ReferenceEquals(cycled.Player, you)
                    : !ContextOpponents.AreOpposed(you, cycled.Player))
                    return false;
            }

            if (ability is TriggeredAbility firing) firing.SetTriggeringPlayer(cycled.Player);
            return true;
        }
    }
}
