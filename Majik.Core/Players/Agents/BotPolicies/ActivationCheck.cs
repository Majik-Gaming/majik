using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Every check must allow an activation before the bot considers it.</summary>
internal abstract class ActivationCheck(int engine, int client = 0) : DecisionPolicy(engine, client, 0)
{
    internal abstract bool Allows(GameContext game, Player self, IActivatedAbility ability);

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
