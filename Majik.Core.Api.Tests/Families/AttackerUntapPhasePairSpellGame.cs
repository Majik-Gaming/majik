using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AttackerUntapPhasePairSpellGame : SpellRowGame
{
    internal const string Partition = "attacker-untap-phase-pair";
    internal const string Words = "untap all creatures that attacked this turn. After this main phase, there is an additional combat phase followed by an additional main phase";

    internal override string Row => Partition;
    internal override IEnumerable<string> OtherWords =>
    [
        "untap all creatures that attacked this turn",
        Words.Replace("this main phase", "the second main phase", StringComparison.Ordinal),
        Words.Replace(" followed by an additional main phase", "", StringComparison.Ordinal),
    ];

    internal override async Task PlaySpell(SpellDef? spell, Scene scene)
    {
        var game = scene.Game;
        var you = scene.You;
        var builder = CardDefinition.Instant("Instruction Fixture", "{R}");
        if (spell is not null) builder.Spell(static _ => { }, spell.Effect);
        var card = game.Place(you, DefinitionBuild.Build(builder.Build(), you), ZoneType.Hand);
        game.Place(you, "Mountain");
        var attacker = (Permanent)game.Place(you, "Hill Giant");
        game.Script(you).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(you).QueueAttackers(eligible => new CombatPlan(
            eligible.Contains(attacker) ? [new(attacker, game.Bob)] : []));
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ => new PriorityAction.CastSpell(card, []));
        await game.RunTurnAsync(you);
    }

    internal override void Check(Snapshot before, Snapshot after) => Assert.Equal(before[1].Life - 6, after[1].Life);

    internal override Task PlayCard(string name, Variant variant, int seats = 2) =>
        AttackerUntapPhasePairInAGameTests.Play(name, variant == Variant.ThreeSeats ? 3 : seats, variant);
}
