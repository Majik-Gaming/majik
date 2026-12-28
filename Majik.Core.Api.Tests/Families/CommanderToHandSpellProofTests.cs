using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CommanderToHandSpellProofTests
{
    private const string Family = "line.spell-instruction";
    private const string Partition = "put-owned-commander";
    private const string Words = "Put your commander into your hand from the command zone.";

    [Theory]
    [InlineData(Scenario.ControlChange)]
    [InlineData(Scenario.LastKnownInformation)]
    [InlineData(Scenario.ThreeSeats)]
    [InlineData(Scenario.Replacement)]
    [InlineData(Scenario.Copy)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ThePrintedInstructionUsesTheControllerAndTheZoneAtResolution(Scenario scenario)
    {
        using var game = new TestGame(carol: scenario == Scenario.ThreeSeats ? new() : null);
        var caster = scenario == Scenario.ThreeSeats ? game.Carol : game.Alice;
        var other = game.Bob;
        var owner = scenario == Scenario.ControlChange ? other : caster;
        var command = CommanderToHandInAGameTests.Designate(game, caster);
        var otherCommand = CommanderToHandInAGameTests.Designate(game, other);
        var family = new InstructionSpellFamily();
        var host = new CardEntity { Name = "Commander spell fixture", TypeLine = "Instant", ManaCost = "{1}", OracleText = Words };
        var reading = Assert.IsType<LineReading>(family.Read(host, Words));
        var spell = Assert.IsType<SpellDef>(family.DefineSpell(reading));
        var definition = CardDefinition.Instant(host.Name, "{1}").Spell(_ => { }, spell.Effect).Build();
        var fixture = game.Place(owner, Assert.IsAssignableFrom<Card>(DefinitionBuild.Build(definition, owner)), owner == caster ? ZoneType.Hand : ZoneType.Exile);
        game.SetTurn(game.Alice);
        game.AddMana(caster, "C");
        if (owner != caster)
        {
            ExilePlayPermission.Grant(fixture, caster, PermittedCastPrice.ItsManaCost);
            var permission = PlayPermissions.Casts(caster, game.Players, game.Alice, 1).Single(way => way.Card == fixture);
            Assert.True(await game.ActAsync(caster, new PriorityAction.CastSpell(fixture, [], AlternativeCost: permission.Cost)));
        }
        else Assert.True(await game.CastAsync(caster, fixture));

        if (scenario == Scenario.LastKnownInformation) game.Place(caster, command, ZoneType.Graveyard);
        if (scenario == Scenario.Replacement)
        {
            game.Script(caster).QueueYesNo(false);
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == command && move is { FromZone: ZoneType.Command, ToZone: ZoneType.Hand },
                (move, _) => move with { ToZone = ZoneType.Exile }));
        }
        if (scenario == Scenario.Copy)
            await ScenarioKit.Cast(game, other, ScenarioKit.SpellCopier, "RR", game.Services.Stack.Top!);

        await game.ResolveAsync();

        Assert.Equal(scenario switch
        {
            Scenario.LastKnownInformation => ZoneType.Graveyard,
            Scenario.Replacement => ZoneType.Exile,
            _ => ZoneType.Hand,
        }, command.Zone);
        Assert.Equal(scenario == Scenario.Copy ? ZoneType.Hand : ZoneType.Command, otherCommand.Zone);
    }
}
