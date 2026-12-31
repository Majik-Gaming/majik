using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static partial class AttackingSubtypeBolsterGame
{
    [GeneratedRegex(@"^Whenever a (?<type>[A-Za-z-]+) you control attacks, bolster (?<count>[0-9]+)\.$")]
    private static partial Regex Words();

    internal sealed record Reading(string Type, int Count);

    internal static Reading? Read(string line) => Words().Match(line) is { Success: true } match
        ? new(match.Groups["type"].Value, int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture)) : null;

    internal static Task PlayReading(TestGame game, Reading printed, TriggeredAbilityDef? frame,
        bool doubled, bool sourceLeaves)
    {
        var amount = doubled ? printed.Count * 2 : printed.Count;
        var definition = CardDefinition.Creature("Fixture Source", "", 5, amount + 2)
            .WithSubtypes(Enum.Parse<CardSubtype>(printed.Type, ignoreCase: true));
        if (frame is not null) definition.WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        return Play(game, game.Alice, game.Bob, source, printed, doubled, sourceLeaves);
    }

    internal static async Task Play(TestGame game, Player you, Player foe, Permanent source, Reading printed,
        bool doubled = false, bool sourceLeaves = false)
    {
        var amount = doubled ? printed.Count * 2 : printed.Count;
        var subtype = Enum.Parse<CardSubtype>(printed.Type, ignoreCase: true);
        var smallest = (Permanent)game.Place(you, "Llanowar Elves");
        var outside = (Permanent)game.Place(foe, "Ornithopter");
        var foeAttacker = Witness(foe, subtype);
        game.SetTurn(foe);
        foeAttacker.ClearSummoningSickness();
        await DefendingPlayerDamageInAGameTests.Attack(game, foe, (foeAttacker, you));
        Assert.Equal(0, smallest.Counters.Count(CounterType.PlusOnePlusOne));

        game.SetTurn(you);
        var fellow = Witness(you, subtype);
        var other = Witness(you, subtype == CardSubtype.Beast ? CardSubtype.Dragon : CardSubtype.Beast);
        foreach (var attacker in new[] { source, fellow, other }) attacker.ClearSummoningSickness();
        await DefendingPlayerDamageInAGameTests.Declare(game, you, (source, foe), (fellow, foe), (other, foe));
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(amount * 2, smallest.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, outside.Counters.Count(CounterType.PlusOnePlusOne));

        Permanent Witness(Player controller, CardSubtype type)
        {
            var definition = CardDefinition.Creature("Attacking witness", "", 5, amount + 2).WithSubtypes(type);
            return (Permanent)game.Place(controller, DefinitionBuild.Build(definition.Build(), controller));
        }
    }
}
