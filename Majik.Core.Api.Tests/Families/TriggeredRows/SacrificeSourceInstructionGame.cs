using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SacrificeSourceInstructionGame : TriggerInstructionGame
{
    internal override string Id => "sacrifice-source";
    internal override IReadOnlyList<string> Words =>
        ["sacrifice this creature", "you may sacrifice this creature", "sacrifice it",
            "sacrifice it at end of combat", "sacrifice this Aura"];

    internal override bool Hosted(string words) => words == "sacrifice this Aura";
    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        Hosted(words) ? at is SelfBecomesTargetEventGame ? at.HostedHeads : []
            : at is ControlStateEventGame && words.StartsWith(TriggerProductGame.May, StringComparison.Ordinal)
                ? [] : base.HeadsFor(at, words);

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at.CannotChangeSource ?? (words.StartsWith("sacrifice it", StringComparison.Ordinal) && !at.ItNamesSourceFor(head)
            ? "CR 201.5: the event does not name the source as it."
            : words.EndsWith(" at end of combat", StringComparison.Ordinal)
                && (at is not (SelfAttackEventGame or SelfCombatDeclarationEventGame or AttacksOrBlocksSelfEventGame) || at is FirstAttackEventGame)
                ? "CR 511.2, 603.7: the delayed instruction is proved on attack and block declarations." : null);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var stays = source.Zone;
        var controls = source.Controller == you;
        return times =>
        {
            var sacrifice = times > 0 && stays == ZoneType.Battlefield && controls;
            if (sacrifice && words.EndsWith(" at end of combat", StringComparison.Ordinal))
            {
                Assert.Equal(ZoneType.Battlefield, source.Zone);
                var active = game.Services.Effects.ActivePlayer!;
                game.Script(active).QueuePriorityAt(Majik.Core.StateMachine.StepStateType.EndOfCombat,
                    _ => Majik.Core.Players.Agents.PriorityAction.Pass);
                game.Script(active).QueuePriorityAt(Majik.Core.StateMachine.StepStateType.EndOfCombat, _ =>
                {
                    Assert.Equal(ZoneType.Graveyard, source.Zone);
                    return Majik.Core.Players.Agents.PriorityAction.Pass;
                });
                return;
            }
            Assert.Equal(sacrifice ? ZoneType.Graveyard : stays, source.Zone);
            if (sacrifice && !source.IsToken) Assert.Contains(source, source.Owner!.Zones.Graveyard.GetCards());
        };
    }
}
