using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever you cast [a kind of] spell" (CR 601.2i, 603.2): once for each spell the ability's controller casts
/// that matches as it is cast; a copy put on the stack is not cast (CR 707.10). It offers no spell and no player: the
/// instructions paired with it read neither.</summary>
internal sealed class YourCastRow : TriggerEventRow
{
    internal override string Id => "your-cast";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.SpellCast { Who: TriggerPlayer.You };
}
