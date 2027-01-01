using Majik.Core.Abilities;
using Majik.Core.Costs;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Counter that spell" (CR 608.2h, 701.6a): the exact spell named by the event, without a target
    /// (CR 115.10). With <paramref name="TargetingSpell"/> it is what aimed at the permanent, which can be a copy
    /// (CR 707.10c); with <paramref name="OrAbility"/> an ability too, which only leaves the stack (CR 701.6a, 113.7a). The
    /// discard or the mana belongs to its controller, asked as this resolves (CR 118.12a). A spell that can't be countered
    /// stays (CR 101.2).</summary>
    internal sealed record CounterTriggeringCast(bool TargetingSpell = false, bool UnlessControllerDiscards = false,
        bool OrAbility = false, int UnlessControllerPays = 0) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Counter;

        // The ward price policy keeps a bot's harm from being countered (CR 603.2). Its help to its own permanent is lost to
        // the counter too, with no mana to ask for.
        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) =>
            new(Loses: OrAbility && side > 0 && UnlessControllerPays == 0, 0, 0, 0);

        internal override bool NamesTriggeringCast => !TargetingSpell;

        internal override bool NamesTargetingEntry => TargetingSpell;

        internal override string CastInstructionOnStack(IReadOnlyList<Targeting.TargetSpec> targets) =>
            CardText.Families.CounterCastRow.WordsOf(this);

        internal override string SourceIn(DefinitionSourceWriter writer) => this == new CounterTriggeringCast()
            ? "new EffectDef.CounterTriggeringCast()"
            : $"new EffectDef.CounterTriggeringCast(TargetingSpell: {(TargetingSpell ? "true" : "false")}, "
                + $"UnlessControllerDiscards: {(UnlessControllerDiscards ? "true" : "false")}"
                + (OrAbility ? ", OrAbility: true" : "")
                + (UnlessControllerPays > 0 ? $", UnlessControllerPays: {DefinitionLiterals.Number(UnlessControllerPays)}" : "")
                + ")";

        internal override string SourceInCastTrigger(DefinitionSourceWriter writer) => SourceIn(writer);

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var named = !TargetingSpell ? resolution.TriggeringCastSpell
                : OrAbility ? resolution.TargetingEntry : resolution.TargetingEntry as ISpell;
            var stack = ResolvingGame.Stack(resolution, null);
            if (named is null || stack is null || !stack.Contains(named)) return;
            if (UnlessControllerDiscards && await PayUnlessCounterRider.TryPayUnlessAsync(
                named, ManaCost.Zero, resolution, [new DiscardACardCost()], context.SourceCard).ConfigureAwait(false)) return;
            if (UnlessControllerPays > 0 && await PayUnlessCounterRider.TryPayUnlessAsync(
                named, ManaCost.Zero.AddGenericCost(UnlessControllerPays), resolution, null, context.SourceCard)
                    .ConfigureAwait(false)) return;
            OracleSpellBinder.CounterSpell(stack, named);
        }
    }
}
