using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public enum PreventedThen { Nothing, ReturnDamage, GainLife }

public abstract partial record EffectDef
{
    /// <summary>Choose a source as this resolves (CR 609.7a). Prevent its next damage to you this turn and apply
    /// the printed consequence to the amount actually prevented (CR 615.5, 615.8, 616.1).</summary>
    public sealed record PreventNextFromChosenSource(PreventedThen Then, ObjectFilter? Quality = null) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Protection;

        internal override bool HasInstructionValue => true;

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            ChosenSourceShieldWorth.Of(game, this, source);

        internal override int ActivationInstructionValue(Game.GameContext game, ICard source, ActivatedAbility activation,
            Func<Permanent, bool>? givesUp) =>
            InstructionValue(game, source, givesUp) - BotLifePolicy.LifePaidBy(new PriorityAction.ActivateAbility(activation, []));

        internal override string? SelfWordsIn(string words) =>
            Then == PreventedThen.ReturnDamage ? ChosenSourceShieldWords.NamedReference(words) : null;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var quality = Quality is null ? "null" : writer.Filter(Quality);
            return quality is null ? null : $"new EffectDef.PreventNextFromChosenSource(PreventedThen.{Then}, {quality})";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var you = context.Controller;
            var source = context.SourceCard;
            if (ResolvingGame.Replacements(resolution) is not { } bus || you.HasLost) return;
            var filter = Quality;
            if (Quality is ObjectFilter.HasChosenColor)
            {
                if (context.Source is not { } permanent) return;
                var color = context.SourceHasLeft
                    ? context.SourceView.Choices.Color : ColorChoice.CurrentOf(permanent);
                if (color is null) return;
                filter = ObjectFilter.Is(color.Value);
            }
            var chosen = await DamageSourceChoice.ChooseAsync(resolution, you, bus, filter).ConfigureAwait(false);
            if (chosen is null || you.HasLost) return;
            var damageSource = (object?)source ?? you;
            bus.Register(new PreventNextDamageFromChosenSourceShield(you, source: source)
            {
                Chosen = chosen,
                Quality = filter,
                Aftermath = Then switch
                {
                    PreventedThen.ReturnDamage => PreventionAftermath.ReturnDamage.Capture(damageSource),
                    PreventedThen.GainLife => new PreventionAftermath.GainLife(),
                    _ => null,
                },
            });
        }
    }
}
