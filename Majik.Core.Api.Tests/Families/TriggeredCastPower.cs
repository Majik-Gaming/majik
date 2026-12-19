using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The outcomes expected from the printed instructions, independent of their runtime definitions.</summary>
internal sealed partial record TriggeredCastPower(int Counters, int DrawAt, int DamageAt)
{
    [GeneratedRegex(@"^put (?<n>a|two|three|four|five) \+1/\+1 counters? on ~\. "
        + @"If that spell's power is (?<draw>\d+) or greater, draw a card\. "
        + @"If that spell's power is (?<damage>\d+) or greater, ~ deals damage equal to ~'s power to each opponent$")]
    private static partial Regex Printed();

    internal static TriggeredCastPower? Read(string effect)
    {
        if (Printed().Match(effect) is not { Success: true } match) return null;
        var counters = match.Groups["n"].Value switch
        {
            "a" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5,
            _ => throw new InvalidOperationException("The printed count is unknown."),
        };
        return new(counters, int.Parse(match.Groups["draw"].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups["damage"].Value, CultureInfo.InvariantCulture));
    }

    internal async Task Verify(TestGame game, Player you, Permanent source, bool sourceLeaves, bool doubled)
    {
        int[] powers = sourceLeaves ? [DamageAt] : new[] { Math.Max(0, DrawAt - 1), DrawAt, Math.Max(0, DamageAt - 1), DamageAt };
        foreach (var power in powers.Distinct())
        {
            var (name, mana, printedPower) = power switch
            {
                3 => ("Hill Giant", "3R", 3),
                4 => ("Rumbling Baloth", "2GG", 4),
                5 => ("Spined Wurm", "4G", 5),
                6 => ("Craw Wurm", "4GG", 6),
                _ => ("Grizzly Bears", "1G", 2),
            };
            const StepStateType step = StepStateType.PreCombatMain;
            game.SetTurn(you, step);
            var card = (Permanent)game.Place(you, name, ZoneType.Hand);
            if (power != printedPower)
                card.DefinePowerToughness(new CharacteristicPowerToughness(_ => power));
            var libraryTop = you.Zones.Library.GetCards().First();
            var life = game.Players.ToDictionary(seat => seat, seat => seat.LifeTotal);
            var countersBefore = source.Counters.Count(CounterType.PlusOnePlusOne);
            var put = sourceLeaves ? 0 : Counters * (doubled ? 2 : 1);
            var damage = power >= DamageAt ? source.GetEffectivePower() + put : 0;
            var draws = game.Record<CardDrawnEvent>();
            var hits = game.Record<DamageDealtEvent>();

            game.AddMana(you, mana);
            (await game.CastAsync(you, card)).Should().BeTrue();
            if (sourceLeaves) ScenarioKit.Leave(game, source);
            draws.Should().BeEmpty();
            hits.Should().BeEmpty();
            card.Zone.Should().Be(ZoneType.Stack);
            source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(sourceLeaves ? 0 : countersBefore);

            await game.ResolveAsync();

            card.Zone.Should().Be(ZoneType.Battlefield);
            source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(sourceLeaves ? 0 : countersBefore + put);
            draws.Select(draw => draw.Card).Should().Equal(power >= DrawAt ? [libraryTop] : []);
            you.LifeTotal.Should().Be(life[you]);
            var opponents = game.Players.Where(seat => seat != you).ToArray();
            foreach (var opponent in opponents) opponent.LifeTotal.Should().Be(life[opponent] - damage);
            if (damage == 0) hits.Should().BeEmpty();
            else
            {
                hits.Select(hit => hit.TargetPlayer).Should().BeEquivalentTo(opponents);
                hits.Should().OnlyContain(hit => hit.SourceCard == source && hit.Amount == damage);
            }
        }
    }
}
