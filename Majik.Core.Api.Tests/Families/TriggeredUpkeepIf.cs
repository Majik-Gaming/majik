using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal static partial class TriggeredUpkeepIf
{
    [GeneratedRegex(@"^if you control a creature with power (?<power>\d+) or greater, draw (?<n>a|two|three|four|five) cards?$")]
    private static partial Regex Printed();

    [GeneratedRegex(@"^if you control (?<count>[a-z]+) or more lands, (?<create>create .+)$")]
    private static partial Regex PrintedLandToken();

    internal static (int MinimumLands, TriggeredCreatureToken Token)? ReadLandToken(string effect)
    {
        var reading = PrintedLandToken().Match(effect);
        if (!reading.Success || TriggeredCreatureToken.Read(reading.Groups["create"].Value) is not { } token) return null;
        var count = Array.IndexOf(KeywordActionLineFamily.Words, reading.Groups["count"].Value);
        return count >= 2 ? (count, token) : null;
    }

    // The proof reads the expectation from the printed words independently of the engine's frame.
    internal static (int MinimumPower, int Draws)? Read(string effect)
    {
        var reading = Printed().Match(effect);
        if (!reading.Success) return null;
        var draws = reading.Groups["n"].Value switch
        {
            "two" => 2,
            "three" => 3,
            "four" => 4,
            "five" => 5,
            _ => 1,
        };
        return (int.Parse(reading.Groups["power"].Value, CultureInfo.InvariantCulture), draws);
    }

    internal static Permanent CreatureWithPower(TestGame game, Player controller, int power) =>
        game.Place(controller, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Threshold witness", "", power, 2).Build(), controller));

    // CR 603.4: play both sides of the printed boundary on the same board. The opponent's creature is
    // equally large in both cases, and raising our creature's effective power is the only change between them.
    internal static async Task Verify(TestGame game, Player you, Permanent source, int minimumPower, int draws,
        bool sourceLeaves)
    {
        foreach (var foe in game.Players.Where(player => player != you))
            CreatureWithPower(game, foe, minimumPower);
        var witness = CreatureWithPower(game, you, minimumPower - 1);
        var before = game.Players.Select(player => (Hand: player.Zones.Hand.Count, Library: player.Zones.Library.Count)).ToArray();
        await Upkeep(game, you, source, expectFiring: false);
        game.Players.Select(player => (player.Zones.Hand.Count, player.Zones.Library.Count)).Should().Equal(before);

        using (game.Game.EnterScope()) witness.Counters.Add(CounterType.PlusOnePlusOne, 1);
        await Upkeep(game, you, source, expectFiring: true, sourceLeaves);
        game.Players.Select(player => (player.Zones.Hand.Count, player.Zones.Library.Count))
            .Should().Equal(game.Players.Select((player, i) => player == you
                ? (before[i].Hand + draws, before[i].Library - draws) : before[i]));
    }

    internal static async Task VerifyLandToken(TestGame game, Player you, Player foe, Permanent source, int minimumLands,
        TriggeredCreatureToken token, bool sourceLeaves, int created = 1)
    {
        for (var i = 0; i < minimumLands; i++) game.Place(foe, "Forest");
        for (var i = 1; i < minimumLands; i++) game.Place(you, "Mountain");

        await Check(foe, expectFiring: false, 0);
        await Check(you, expectFiring: false, 0);
        var last = game.Place(you, "Mountain");
        await Check(you, expectFiring: true, 0, () => game.Leave(last, ZoneType.Graveyard));
        game.Place(you, "Mountain");
        await Check(you, expectFiring: true, created, sourceLeaves: sourceLeaves);

        async Task Check(Player active, bool expectFiring, int amount, Action? beforeResolution = null, bool sourceLeaves = false)
        {
            var before = Permanents().ToHashSet();
            await Upkeep(game, active, source, expectFiring, sourceLeaves, beforeResolution);
            token.Compare(you, Permanents().Where(permanent => !before.Contains(permanent)), amount);
        }

        IEnumerable<Permanent> Permanents() => game.Players.SelectMany(player => player.Zones.Battlefield.GetCards())
            .OfType<Permanent>();
    }

    internal static async Task Upkeep(TestGame game, Player you, Permanent source, bool expectFiring,
        bool sourceLeaves = false, Action? beforeResolution = null)
    {
        game.SetTurn(you);
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, context =>
        {
            if (expectFiring)
            {
                var firing = context.Stack.Top.Should().BeOfType<TriggeredAbility>().Subject;
                firing.Source.Should().BeSameAs(source);
                firing.ControllerWhenTriggered.Should().BeSameAs(you);
                context.Stack.Count.Should().Be(1);
            }
            else context.Stack.Count.Should().Be(0, "a false intervening condition prevents the trigger (CR 603.4)");
            beforeResolution?.Invoke();
            if (sourceLeaves) game.Leave(source, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.Upkeep);
        game.Services.Stack.Count.Should().Be(0);
    }
}
