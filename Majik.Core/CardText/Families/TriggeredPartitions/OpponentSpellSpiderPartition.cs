using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class OpponentSpellSpiderPartition : TriggeredLinePartition
{
    internal const string Name = "opponent-spell-spider";
    internal override string Id => Name;
    internal override IReadOnlyList<string> Wordings => ["an opponent"];

    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.SpellCast { IsInstantOrSorcery: true }
        || frame.Effect is EffectDef.CreateCreatureTokens tokens && CreatureTokenEffectFamily.IsFixedReachSpider(tokens);

    // CR 603.2, 603.3a: either spell type qualifies. The firing's controller creates the token.
    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.SpellCast { Who: TriggerPlayer.AnOpponent, IsInstantOrSorcery: true },
        Effect: EffectDef.CreateCreatureTokens spider, Targets.Count: 0, If: null, Optional: false, Word: null,
    } && CreatureTokenEffectFamily.IsFixedReachSpider(spider);
}
