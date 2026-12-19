using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Return one still-legal target from a graveyard to its owner's hand (CR 400.3, 608.2b, 701.20).</summary>
    public sealed record ReturnCardFromGraveyard(int TargetSlot) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Draw;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.ReturnCardFromGraveyard({DefinitionLiterals.Number(TargetSlot)})";

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Target(TargetSlot) is not ICard { Zone: ZoneType.Graveyard, Owner: { } owner } card)
                return ValueTask.CompletedTask;
            var zones = ResolvingGame.Zones(context.Resolution, null) ?? owner.Game?.Services.Zones;
            return zones?.MoveCardAsync(card, ZoneType.Graveyard, ZoneType.Hand, context.Resolution) ?? ValueTask.CompletedTask;
        }
    }
}
