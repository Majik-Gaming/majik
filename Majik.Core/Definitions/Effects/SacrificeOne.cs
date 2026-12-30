using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Choose and sacrifice a permanent of a given type under your control (CR 701.21a).
    /// The completed sacrifice can fire a reflexive trigger (CR 603.12).</summary>
    public sealed record SacrificeOne(CardType Type, bool Optional) : ResultAction
    {
        internal override BotIntent Intent => BotIntent.Sacrifice;

        private bool Matches(Permanent permanent) => CurrentCharacteristics.HasType(permanent, Type);

        internal ReflexiveTrade Trade(Player player, ICard source, TriggeredAbilityDef then) => new(
            player,
            SacrificeChoice.Eligible(player, Matches, new(source, IsCost: false)),
            then.Targets.Select(target => TargetRequest.For(target, then.Effect)).ToList());

        internal override async ValueTask Resolve(EffectContext context) =>
            await ResolveAction(context).ConfigureAwait(false);

        internal override async ValueTask<ActionResult> ResolveAction(EffectContext context, WhenYouDo? reflexive = null)
        {
            var player = context.Controller;
            if (player.HasLost) return default;
            var rc = context.Resolution;
            var words = SliceInfo.Lower(Type.ToString());
            var kind = $"{LineText.Article(words)} {words}";
            if (Optional && reflexive is not null && context.SourceCard is { } source)
            {
                var trade = Trade(player, source, reflexive.Then);
                if (trade.GivesUp.Count == 0) return default;
                var renderer = Grammar.Engine.Start();
                renderer.UseTargets([.. reflexive.Then.Targets]);
                var outcome = renderer.Render(NodeKind.Effect, reflexive.Then.Effect);
                var question = $"Sacrifice {kind}? When you do, {outcome} ({source.Name})";
                if (rc.DecisionsOf(player) is { } decisions && !await ReflexiveTrigger.AskAsync(decisions, player, rc, question,
                    reflexive.Then.Effect.Intent, trade).ConfigureAwait(false)) return default;
            }

            var chosen = await SacrificeChoice.ChooseAsync(rc, player, Matches,
                $"Choose {kind} to sacrifice ({context.SourceCard?.Name})",
                optional: Optional && reflexive is null).ConfigureAwait(false);
            return chosen is not null && await Fx.SacrificeIfYouControlAsync(chosen, player, rc).ConfigureAwait(false)
                ? new ActionResult(1, [chosen]) : default;
        }

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            writer.Using("Majik.Core.Cards.Types",
                $"new EffectDef.SacrificeOne(CardType.{Type}, Optional: {(Optional ? "true" : "false")})");
    }
}
