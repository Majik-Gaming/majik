using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>One firing per qualifying player, or one for the whole discard, with the actual count for that firing
    /// (CR 603.2c, 701.9a, 614.6). A discard still counts if a replacement changes its destination.</summary>
    public sealed record PlayerDiscards(TriggerPlayer Who, bool AcrossPlayers = false) : TriggerDef
    {
        internal override Referent Referent => AcrossPlayers || Who == TriggerPlayer.You ? Referent.None : Referent.TriggeringPlayer;

        internal override string Words => PlayerDiscardsTriggerFamily.WordsOf(this);

        internal override bool SupportsOnceEachTurn => AcrossPlayers;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            AcrossPlayers ? Triggers.OneOrMorePlayersDiscard() : Triggers.PlayerDiscardsOneOrMore(Who);
    }
}
