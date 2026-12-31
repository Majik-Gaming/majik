using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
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

    internal static async Task Play(TestGame game, Table table, string name, Reading printed)
    {
        var (you, foe) = (table.You, table.Foe);
        var source = table.Put(name);
        var smallest = (Permanent)game.Place(you, "Llanowar Elves");
        var other = (Permanent)game.Place(you, "Rumbling Baloth");
        var outside = (Permanent)game.Place(foe, "Ornithopter");
        Permanent Fellow(Core.Players.Player player)
        {
            var type = Enum.Parse<CardSubtype>(printed.Type, ignoreCase: true);
            var definition = Core.Definitions.CardDefinition.Creature("Attacking witness", "", 5, 5)
                .WithSubtypes(type).Build();
            return (Permanent)game.Place(player, Core.Definitions.DefinitionBuild.Build(definition, player));
        }

        var foeAttacker = Fellow(foe);
        game.SetTurn(foe);
        foeAttacker.ClearSummoningSickness();
        await DefendingPlayerDamageInAGameTests.Attack(game, foe, (foeAttacker, you));
        Assert.Equal(0, smallest.Counters.Count(CounterType.PlusOnePlusOne));

        game.SetTurn(you);
        var fellow = Fellow(you);
        foreach (var attacker in new[] { source, fellow, other }) attacker.ClearSummoningSickness();
        await DefendingPlayerDamageInAGameTests.Attack(game, you, (source, foe), (fellow, foe), (other, foe));
        Assert.Equal(printed.Count * 2, smallest.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, outside.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
