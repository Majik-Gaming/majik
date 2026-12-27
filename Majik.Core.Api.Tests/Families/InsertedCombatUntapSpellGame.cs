using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class InsertedCombatUntapSpellGame : SpellRowGame
{
    internal const string Partition = "inserted-combat-untap";
    internal const string Words = "after the second main phase this turn, there's an additional combat phase followed by an additional main phase. At the beginning of that combat, untap all creatures that attacked this turn";

    internal override string Row => Partition;
    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("that combat", "the next combat", StringComparison.Ordinal),
        Words.Replace("the second main phase this turn", "this main phase", StringComparison.Ordinal),
        Words.Replace(" followed by an additional main phase", "", StringComparison.Ordinal),
    ];

    internal override async Task PlaySpell(SpellDef? spell, Scene scene)
    {
        var game = scene.Game;
        var you = scene.You;
        var builder = CardDefinition.Instant("Instruction Fixture", "{R}");
        if (spell is not null) builder.Spell(static _ => { }, spell.Effect);
        var card = game.Place(you, DefinitionBuild.Build(builder.Build(), you), ZoneType.Hand);
        var attacker = (Permanent)game.Place(you, "Hill Giant");
        var script = game.Script(you);
        script.QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.AddMana(you, "R");
            return new PriorityAction.CastSpell(card, []);
        });
        script.QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        script.QueueAttackers(eligible => new CombatPlan(eligible.Contains(attacker) ? [new(attacker, game.Bob)] : []));
        await game.RunTurnAsync(you);
    }

    internal override void Check(Snapshot before, Snapshot after) => Assert.Equal(before[1].Life - 6, after[1].Life);

    internal override Task PlayCard(string name, Variant variant, int seats = 2) => variant == Variant.Plain
        ? InsertedCombatUntapInAGameTests.PlayWhole(name, seats)
        : InsertedCombatUntapInAGameTests.PlayBoundCombat(name, variant == Variant.ThreeSeats ? 3 : seats, variant);
}
