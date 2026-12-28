using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HandEntrySacrificeInAGameTests
{
    [Theory]
    [InlineData(false, "At the beginning of the next end step, sacrifice that creature")]
    [InlineData(true, "Sacrifice that creature at the beginning of the next end step")]
    [InlineData(true, "Sacrifice that artifact at the beginning of the next end step")]
    public async Task TriggerAndSpellRowsScheduleTheSameSacrifice(bool spell, string sentence)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: spell ? 2 : 4);
        var you = game.Alice;
        game.SetTurn(you);
        var artifact = sentence.Contains("artifact", StringComparison.Ordinal);
        var entrant = game.Place(you, artifact ? "Myr Enforcer" : "Grizzly Bears", ZoneType.Hand);
        var instruction = $"you may put {(artifact ? "an artifact" : "a creature")} card from your hand onto the battlefield. {sentence}.";
        game.Script(you).QueueFromHand(entrant);

        if (spell)
        {
            var family = new InstructionSpellFamily();
            var text = SliceInfo.Sentence(instruction);
            var row = new CardEntity { Name = "Sacrifice Spell Fixture", TypeLine = "Instant", ManaCost = "{R}", OracleText = text };
            var reading = Assert.IsType<LineReading>(family.Read(row, text));
            var definition = CardDefinition.Instant(row.Name, "{R}").WithSpell(Assert.IsType<SpellDef>(family.DefineSpell(reading))).Build();
            game.AddMana(you, "R");
            Assert.True(await game.CastAsync(you, game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand)));
        }
        else
        {
            var text = "Landfall — Whenever a land you control enters, " + instruction;
            var row = new CardEntity { Name = "Sacrifice Trigger Fixture", TypeLine = "Enchantment", OracleText = text };
            var reading = Assert.IsType<LineReading>(new TriggeredLineFamily().Read(row, text));
            var definition = CardDefinition.Enchantment(row.Name, "")
                .WithAbility(Assert.IsType<TriggeredAbilityDef>(TriggeredLineFamily.Frame(reading))).Build();
            game.Place(you, DefinitionBuild.Build(definition, you));
            game.Enter(you, "Forest");
        }

        await game.ResolveAsync();
        Assert.True(entrant.IsPresentOnBattlefield);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        await game.BeginStepAsync(StepStateType.End);
        Assert.Same(entrant, Assert.Single(sacrifices).SacrificedCard);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task DepthshakerTitanRegistersOneAbilityForTheWholeGroup(int count)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        game.SetTurn(you);
        var targets = Enumerable.Range(0, count).Select(_ => game.Place(you, "Mind Stone")).ToArray();
        game.Script(you).QueueTargets(targets);
        await game.EnterAsync(you, "Depthshaker Titan");
        await game.ResolveAsync();

        var triggers = game.Services.Triggers.WaitingOrDelayed.ToArray();
        Assert.Equal(count == 0 ? 0 : 1, triggers.Length);
        if (count > 0)
        {
            var delayed = Assert.IsType<Abilities.DelayedTriggeredAbility>(triggers[0]);
            Assert.IsType<TriggerProgram.NextEndStepSacrificeProgram>(delayed.Program);
            Assert.Equal(count, delayed.About.Named.Count);
            Assert.Equal($"Sacrifice {(count == 1 ? "it" : "them")} at the beginning of the next end step",
                EventPayloadBuilder.TriggerText(delayed));
        }
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(count, sacrifices.Count);
        Assert.All(targets, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
    }
}
