using Majik.Core.Costs;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>"Sacrifice this creature" (CR 701.21a).</summary>
    public sealed record SacrificeSelf(string? PrintedReference = null) : CostDef
    {
        /// <summary>"Sacrifice this artifact" (CR 701.21a, 201.5): the cost as an artifact's line prints its source, so a
        /// generated definition names it and holds no rules text (#5996).</summary>
        internal static SacrificeSelf ThisArtifact { get; } = new("this artifact");
        internal static SacrificeSelf ThisEquipment { get; } = new("this Equipment");

        internal static SacrificeSelf ThisEnchantment { get; } = new("this enchantment");
        internal static SacrificeSelf ThisAura { get; } = new("this Aura");

        /// <summary>"Sacrifice this creature", named for the same reason (#6234).</summary>
        internal static SacrificeSelf ThisCreature { get; } = new("this creature");

        /// <summary>"Sacrifice this land", named for the same reason (#6234).</summary>
        internal static SacrificeSelf ThisLand { get; } = new("this land");

        internal static SacrificeSelf ThisPermanent { get; } = new("this permanent");

        /// <summary>The source named by the ability's event (CR 603.2).</summary>
        internal static SacrificeSelf It { get; } = new("it");

        internal override int PointsGivenUp(Cards.Permanent source) => Players.Agents.SacrificeTradePolicy.GiveUpValue(source);

        // A land sacrificed for tokens is one the bot can spare, and so is an Aura that adds to a land's mana, whatever it buys.
        internal override bool BotKeeps(Players.Agents.BotCostQuestion question) =>
            question.Effect is EffectDef.CreateCreatureTokens or EffectDef.CreatePredefinedTokens
                && Players.Agents.ObjectCostActivationPolicy.NeedsTheLand(question.Source, question.Self)
            || Players.Agents.ObjectCostActivationPolicy.NeedsTheLandAura(question.Source, question.Self);

        internal override (bool Supported, ValueObjects.ManaCost? Mana) ResolutionPrice() => (true, null);

        internal override ICost Bind(CostContext context) => context.Resolving
            // Negating "another" restricts payment to this incarnation (CR 400.7, 701.21a).
            ? new SacrificeFilteredCost(!Targeting.ObjectFilter.Other, 1, $"sacrifice {PrintedReference ?? "this permanent"}", context.Card)
                { Resolving = true, SourceHasLeft = context.SourceHasLeft }
            : Primitives.Costs.SacrificeSelf(context.Permanent);
    }
}
