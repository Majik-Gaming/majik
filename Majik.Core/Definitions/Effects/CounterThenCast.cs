using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Spells;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 400.7j, 608.2g, 701.6a. Counter a spell and offer a new cast of the exact card that move exiled.</summary>
    [CastsWhileResolving]
    internal sealed record CounterThenCast(CounterSpell Counter) : EffectDef
    {
        internal override BotIntent Intent => Counter.Intent;

        internal override double ModeWorth(ModeJudge.View view) => Counter.ModeWorth(view);

        // The new spell gets its own stack entry and its cast is judged separately.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Counter.CardsTakenFromLibrary(probe, player);

        internal override TriggerOffer EventAmountNeeds => Counter.EventAmountNeeds;

        public override bool TakesLife() => Counter.TakesLife();

        public override int LifeChange(LibraryTakeProbe probe, Player player) => Counter.LifeChange(probe, player);

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.CounterThenCast({Counter.SourceIn(writer)})";

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Target(Counter.Slot) is not ISpell spell) return;
            var card = ZoneService.StandsFor(spell.Card) ?? spell.Card as Card;
            var result = await Counter.ResolveCounter(context).ConfigureAwait(false);
            if (result is not { WasCountered: true, ExiledObject: { } exiled } || card is null) return;

            await new ResolvingCastOffer(context.Controller, EffectCast.WithoutPaying())
                .FromExileAsync(context.Resolution, card, exiled, context.SourceCard?.Name ?? "").ConfigureAwait(false);
        }
    }
}
