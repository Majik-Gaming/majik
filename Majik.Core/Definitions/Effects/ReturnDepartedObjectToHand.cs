using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Return that card to its owner's hand": the card the permanent a trigger saw leave became in a graveyard,
    /// while it is still that object (CR 400.3, 400.7e, 603.6c, 603.10a).</summary>
    public sealed record ReturnDepartedObjectToHand : EffectDef
    {
        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.ReturnDepartedObjectToHand()";

        internal override ValueTask Resolve(EffectContext context)
        {
            var rc = context.Resolution;
            if (rc.TriggeringObject is TriggeringObject.Departure departed)
                return Return(context, departed.CardAtDestination() is { } arrived ? [arrived] : [], new ReturnTo.Hand());
            if (rc.TriggeringObject is not { Card: var card } || card is Permanent { IsToken: true } || card.HasLeftTheGame
                || !rc.TriggeringCardIsStillThatCard(card, ZoneType.Graveyard) || card.Owner is not { } owner)
                return ValueTask.CompletedTask;

            var zones = ResolvingGame.Zones(rc, null) ?? owner.Game?.Services.Zones;
            return zones?.MoveCardAsync(card, ZoneType.Graveyard, ZoneType.Hand, rc) ?? ValueTask.CompletedTask;
        }
    }
}
