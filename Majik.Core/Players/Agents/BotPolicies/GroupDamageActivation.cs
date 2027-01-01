using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class GroupDamageActivation() : ActivationCheck(223, 123)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        !Judges(ability) || InstructionWorth.ActivationGain(ability, game) is null or > 0;

    internal override bool Reconsiders(IActivatedAbility ability) =>
        ability is ActivatedAbility { OnceEachTurn: false, Definition: ActivatedAbilityDef { Costs: [CostDef.Mana] } }
        && Judges(ability);

    internal override bool Urgent(GameContext game, IActivatedAbility ability) =>
        Judges(ability) && InstructionWorth.ActivationGain(ability, game) is >= SacrificeGain.Win;

    internal static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame }
        && (GroupDamageWorth.SweepIn(frame.Effect) is not null
            || GroupDamageWorth.AnnouncedShapeOf(frame.Effect) is not null
            || SweepForecast.NamesAPlayersGroup(frame.Effect));
}
