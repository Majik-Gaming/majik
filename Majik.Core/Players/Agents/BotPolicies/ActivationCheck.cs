using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Every check must allow an activation before the bot considers it.</summary>
internal abstract class ActivationCheck(int engine, int client = 0) : DecisionPolicy(engine, client, 0)
{
    internal abstract bool Allows(GameContext game, Player self, IActivatedAbility ability);

    // A repeated offer still has to pass the ordinary activation checks on the current position.
    internal virtual bool Reconsiders(IActivatedAbility ability) => false;
    internal virtual bool Urgent(GameContext game, IActivatedAbility ability) => false;

    // CR 509.1h. Open the attacker's combat window only for candidates that a check handles here.
    internal virtual bool OffersCombatBoost(IActivatedAbility ability) => false;

    internal static bool IsCombatBoost(IActivatedAbility ability)
    {
        foreach (var rule in CoreBotPolicies.ActivationCheckList.Engine)
            if (rule.OffersCombatBoost(ability)) return true;
        return false;
    }

    internal static bool HasCombatBoost(Player player)
    {
        var board = player.Zones.Battlefield.CardsView;
        for (var i = 0; i < board.Count; i++)
        {
            var abilities = board[i].Abilities;
            for (var j = 0; j < abilities.Count; j++)
                if (abilities[j] is IActivatedAbility ability && IsCombatBoost(ability)) return true;
        }
        return false;
    }

    internal static bool MayRepeat(ImmutableArray<ActivationCheck> rules, IActivatedAbility ability)
    {
        foreach (var rule in rules)
            if (rule.Reconsiders(ability)) return true;
        return false;
    }

    internal static bool AnyUrgent(ImmutableArray<ActivationCheck> rules, GameContext game, IActivatedAbility ability)
    {
        foreach (var rule in rules)
            if (rule.Urgent(game, ability)) return true;
        return false;
    }

    /// <summary>Adds activations the ordinary battlefield scan would miss.</summary>
    internal virtual void AddCandidates(Player self, ref List<IActivatedAbility>? candidates) { }

    internal static List<IActivatedAbility>? AdditionalCandidates(ImmutableArray<ActivationCheck> rules, Player self)
    {
        List<IActivatedAbility>? candidates = null;
        for (var i = 0; i < rules.Length; i++)
            rules[i].AddCandidates(self, ref candidates);
        return candidates;
    }

    internal static bool AllAllow(ImmutableArray<ActivationCheck> rules, GameContext game, Player self,
        IActivatedAbility ability)
    {
        for (var i = 0; i < rules.Length; i++)
            if (!rules[i].Allows(game, self, ability))
                return false;
        return true;
    }
}
