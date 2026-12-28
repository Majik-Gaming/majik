using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Return the cards the source's linked ability exiled (CR 607.2a, 607.3, 707.7).
    /// The resolving ability keeps its source object even after it leaves (CR 400.7, 608.2h).
    /// Type is read in exile (CR 406.3a), and "you own" uses the ability's controller (CR 109.5, 603.3a).
    /// The cards enter together under their owners' control (CR 110.2a, 603.6a).</summary>
    public sealed record ReturnExiledToBattlefield(
        CardType? RequiredType = null, bool OwnedByController = false) : EffectDef
    {
        internal override bool ReadsExiled => true;

        internal bool Includes(ICard card, Player controller) =>
            card.Owner is not null && (!OwnedByController || card.Owner == controller)
            && (RequiredType is not { } type
                || card is Card { IsExiledFaceDown: false } && CurrentCharacteristics.HasType(card, type));

        internal override string SourceIn(DefinitionSourceWriter writer)
        {
            if (RequiredType is null && !OwnedByController) return "new EffectDef.ReturnExiledToBattlefield()";
            if (RequiredType is not null) writer.Namespaces.Add("Majik.Core.Cards.Types");
            var type = RequiredType is { } required ? $"CardType.{required}" : "null";
            return $"new EffectDef.ReturnExiledToBattlefield({type}, OwnedByController: {(OwnedByController ? "true" : "false")})";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Source is not { } source) return;
            List<ZoneMove>? entries = null;
            foreach (var card in context.Resolution.ExiledWith(source))
                if (card is Card concrete && Includes(card, context.Controller))
                    (entries ??= []).Add(new ZoneMove(card, ZoneType.Battlefield, card.Owner) { ExpectedObject = concrete.Ref });
            if (entries is null) return;
            await ZoneService.PutOntoBattlefieldAsync(entries, context.Resolution, ResolvingGame.Zones(context.Resolution, null))
                .ConfigureAwait(false);
        }
    }
}
