using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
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
    public sealed record PreventNextFromChosenSource(
        PreventedThen Then, ObjectFilter? Quality = null, string? PrintedReference = null) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Protection;
        internal override string? SelfWords => PrintedReference;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var quality = Quality is null ? "null" : writer.Filter(Quality);
            var reference = PrintedReference is null ? "" : $", {writer.Self(PrintedReference)}";
            return quality is null ? null : $"new EffectDef.PreventNextFromChosenSource(PreventedThen.{Then}, {quality}{reference})";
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
            var chosen = await DamageSourceChoice.ChooseAsync(resolution, you, source, bus, filter).ConfigureAwait(false);
            if (chosen is null || you.HasLost) return;
            var damageSource = (object?)source ?? you;
            bus.Register(new PreventNextDamageFromChosenSourceShield(you, source: source)
            {
                Chosen = chosen,
                Aftermath = Then switch
                {
                    PreventedThen.ReturnDamage => new PreventionAftermath.ReturnDamage(
                        damageSource, DamageSourceInfo.Of(damageSource)),
                    PreventedThen.GainLife => new PreventionAftermath.GainLife(),
                    _ => null,
                },
            });
        }
    }
}
