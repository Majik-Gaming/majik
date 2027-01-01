using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Return the resolving ability's source from the battlefield to its owner's hand (CR 400.3, 400.7).</summary>
    public sealed record ReturnSelfToOwnersHand(string PrintedReference) : EffectDef
    {
        internal override string SelfWords => PrintedReference;

        internal override BotIntent Intent => BotIntent.Bounce;

        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) =>
            new(Loses: itself && !optional, 0, 0, 0);

        // Only a creature that is leaving anyway gains by going back to hand.
        internal override int CoinFlipPositionValue(Game.GameContext game, ICard source) =>
            source is Permanent own && Players.Agents.SacrificeSituation.IsDoomed(own)
                ? Players.Agents.SacrificeTradePolicy.GiveUpValue(own) : 0;

        internal override string OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            $"return {PrintedReference} to its owner's hand";

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.ReturnSelfToOwnersHand({writer.Self(PrintedReference)})";

        internal override ValueTask Resolve(EffectContext context) =>
            context.CurrentSource is { IsPresentOnBattlefield: true, Owner: not null } source
                ? Fx.BounceToHandAsync(source, context.Resolution, ResolvingGame.Zones(context.Resolution, null))
                : ValueTask.CompletedTask;
    }
}
