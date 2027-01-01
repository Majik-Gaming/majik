using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"[You may] draw N cards. If you do, discard M cards" (CR 118.12, 121.3, 608.2c). The "you may" is the
    /// ability's own; choosing to draw pays for the discard, so an empty or replaced draw does not stop it (CR 121.3). A
    /// player who can't draw them can't choose to (CR 121.2b).</summary>
    public sealed record DrawIfYouDoDiscard(Draw Drawing, Discard Discarding) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Draw | BotIntent.CardAdvantage;

        internal override int WatchedDamageInstructionValue(in AttackInstructionWorth worth, int damage) =>
            Drawing.Count is QuantityDef.Fixed draw ? CombatHitValue.DrawWorth(worth.Actor, worth.Controller, draw.Value, worth.Optional) / 3 : 0;

        internal override TriggerOffer EventAmountNeeds => Drawing.EventAmountNeeds | Discarding.EventAmountNeeds;

        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets) =>
            Drawing.Count is QuantityDef.Fixed { Value: var drawn }
                ? $"draw {(drawn == 1 ? "a card" : $"{drawn} cards")}, then discard {(Discarding.Count == 1 ? "a card" : $"{Discarding.Count} cards")}"
                : null;

        public override bool TakesLife() => Drawing.TakesLife() || Discarding.TakesLife();

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Drawing.LifeChange(probe, player) + Discarding.LifeChange(probe, player);

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Drawing.CardsTakenFromLibrary(probe, player);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Drawing.SourceIn(writer) is { } drawing && Discarding.SourceIn(writer) is { } discarding
                ? $"new EffectDef.DrawIfYouDoDiscard({drawing}, {discarding})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            var count = Drawing.Count.Evaluate(context);
            if (!Fx.MayChooseToDraw(player, count)) return;
            await Fx.DrawCardsAsync(player, count, context.Resolution).ConfigureAwait(false);
            if (!player.HasLost) await Discarding.Resolve(context).ConfigureAwait(false);
        }
    }
}
