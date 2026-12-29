using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Game.Casting;

namespace Majik.Core.Players.Agents;

/// <summary>Help a teammate, or counter a public opposing spell that threatens this seat.</summary>
internal static class AssistPolicy
{
    internal static IReadOnlyList<object> Pick(IReadOnlyList<Player> others, CastProposal cast) =>
        others.FirstOrDefault(seat => Suggested(seat, cast) > 0) is { } helper ? [helper] : [];

    internal static int Suggested(Player helper, CastProposal cast)
    {
        if (!ContextOpponents.AreOpposed(helper, cast.Caster)) return cast.Total!.Mana.PlainGeneric;
        if (cast.Definition.Effect is EffectDef.CounterSpell
            && cast.Targets.SelectMany(slot => slot).OfType<Spells.Spell>().Any(target =>
                ContextOpponents.AreOpposed(helper, target.Controller)
                && target.ChosenTargets.Any(victim =>
                    ReferenceEquals(victim, helper) || victim is Cards.ICard card && card.Controller == helper)))
            return cast.Total!.Mana.PlainGeneric;
        return 0;
    }
}
