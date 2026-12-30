using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>One firing per qualifying player in one discard event, with that player's actual discard count
    /// (CR 603.2c, 701.9a, 614.6). A discard still counts if a replacement changes its destination.</summary>
    public sealed record PlayerDiscards(TriggerPlayer Who) : TriggerDef
    {
        internal override Referent Referent => Who == TriggerPlayer.You ? Referent.None : Referent.TriggeringPlayer;

        internal override string Words => PlayerDiscardsTriggerFamily.WordsOf(Who);

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.PlayerDiscardsOneOrMore(Who);
    }
}
