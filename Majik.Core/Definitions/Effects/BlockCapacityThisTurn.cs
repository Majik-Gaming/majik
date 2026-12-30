using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 400.7, 509.1a, 611.2. A permission for this battlefield object until cleanup.</summary>
    public sealed record BlockCapacityThisTurn(Affected Who, int? Additional) : EffectDef
    {
        internal override IEnumerable<LinkDef> Links => Who.Links;
        internal override Cards.BotIntent Intent => Cards.BotIntent.CombatTrick;

        internal override string? SelfWords => Who.SelfWords;

        internal override string? SourceIn(CardText.DefinitionSourceWriter writer) => Who.SourceIn(writer) is { } who
            ? $"new EffectDef.BlockCapacityThisTurn({who}, {(Additional is { } count ? DefinitionLiterals.Number(count) : "null")})"
            : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var group = Who.Resolve(context);
            using var change = Affecting.ChangeTogether(group);
            foreach (var pick in group)
                if (pick is Permanent { IsPresentOnBattlefield: true } creature)
                {
                    var effects = creature.Controller?.Game?.Services.Effects ?? creature.ActiveEffects;
                    effects?.Register(Additional is { } count ? RuleEffects.AdditionalBlocksThisTurn(creature, count)
                        : RuleEffects.UnlimitedBlocksThisTurn(creature));
                }
            return ValueTask.CompletedTask;
        }
    }
}
