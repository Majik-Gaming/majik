using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>Springleaf Drum: its controller chooses which untapped creature is tapped (CR 602.2b, 601.2h).</summary>
public sealed class SpringleafDrumChoiceInAGameTests
{
    [Fact]
    public async Task TheDrumsControllerChoosesTheCreatureItTaps()
    {
        using var game = new TestGame();
        var drum = (Permanent)game.Place(game.Alice, "Springleaf Drum", ZoneType.Battlefield);
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        var second = (Permanent)game.Place(game.Alice, "Memnite", ZoneType.Battlefield);
        game.Script(game.Alice).QueueChoice(options => options.Where(o => ReferenceEquals(o, second)).ToArray());

        var red = drum.EffectiveAbilities.OfType<IManaAbility>().Single(a => a.ManaGenerated == ManaCost.Parse("R"));
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(drum, red))).Should().BeTrue();

        second.IsTapped.Should().BeTrue("its controller chose it");
        first.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task APlayersGame_AsksWhichCreatureTheDrumTaps()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Springleaf Drum", "Grizzly Bears", "Memnite"]), new Seat());
        var drum = t.In(t.Alice, ZoneType.Battlefield, "Springleaf Drum");
        var bears = t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var memnite = t.In(t.Alice, ZoneType.Battlefield, "Memnite");
        t.PreferTargets.Add(memnite.InstanceId);

        await t.RunAsync(t.InMain(() => new ActivateManaAbilityCommand(drum.InstanceId, "R")), maxTurns: 1);

        t.Problems.Should().BeEmpty();
        t.Prompts.Should().Contain(
            prompt => prompt.Candidates != null && prompt.Candidates.Count(c => c.Name == "Grizzly Bears" || c.Name == "Memnite") == 2,
            "the player is shown both creatures");
        ((Permanent)memnite).IsTapped.Should().BeTrue("the creature the player chose");
        ((Permanent)bears).IsTapped.Should().BeFalse();
    }
}
