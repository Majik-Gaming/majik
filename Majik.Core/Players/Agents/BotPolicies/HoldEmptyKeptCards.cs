using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Keeps a spell that looks at the top cards and keeps some of them while it would look at none, for want of
/// mana, life or a library, and while it would take the last card of the library (CR 704.5b).</summary>
internal sealed class HoldEmptyKeptCards() : CastHold(91, 91)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { } spell || KeptCardsX.LookOf(spell.Effect) is not { } look) return false;
        if (look is { Destination: EffectDef.LookDestination.Battlefield }
            && CurrentCharacteristics.HasType(cast.Card, CardType.Instant)
            && !BattlefieldTopSelection.IsTheMoment(cast.Game, look)) return true;

        var x = 0;
        if (look.ReadsAnnouncedX)
        {
            x = KeptCardsX.WorthwhileX(cast.Game, cast.Card, spell, cast.Alternative, cast.Additional);
            if (x == 0) return true;
        }

        return look.CardsTakenFromLibrary(new LibraryTakeProbe(cast.Self, cast.Card, x, cast.Game, []), cast.Self)
            >= cast.Self.Zones.Library.Count;
    }
}
