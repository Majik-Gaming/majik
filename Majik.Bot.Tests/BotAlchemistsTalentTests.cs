using FluentAssertions;
using Majik.Bot;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// CR 716.2a: the bot levels Alchemist's Talent up when it has nothing better to do, paying with its lands and
/// keeping its Treasures.
/// </summary>
public class BotAlchemistsTalentTests
{
    [Fact]
    public async Task ItLevelsUpToTwoThenThree_PayingWithLandsAndKeepingItsTreasures()
    {
        var s = new BotTestScenario();
        var game = s.Game;
        for (var i = 0; i < 5; i++) game.Place(s.Self, "Mountain");
        var talent = (Permanent)await game.EnterAsync(s.Self, "Alchemist's Talent");
        await game.ResolveAsync();
        game.SetTurn(s.Self);
        var bot = new BotPlayerAgent(s.Self, new BotConfig("Burn"));
        game.SetAgent(s.Self, bot);

        foreach (var level in new[] { 2, 3 })
        {
            foreach (var land in s.Self.Zones.Battlefield.GetCards().OfType<Land>().Where(l => l.IsTapped).ToArray()) land.Untap();
            var action = await bot.ChoosePriorityActionAsync(game.Context(s.Self));

            var activation = action.Should().BeOfType<PriorityAction.ActivateAbility>().Subject;
            activation.Ability.Should().BeOfType<ActivatedAbility>().Which.Label.Should().EndWith($"Level {level}");
            (await game.ActAsync(s.Self, action)).Should().BeTrue();
            await game.ResolveAsync();
            talent.ClassState!.CurrentLevel.Should().Be(level);
        }

        s.Self.Zones.Battlefield.GetCards().Count(c => c.Name == "Treasure Token").Should().Be(2, "the lands paid");
        var pass = await bot.ChoosePriorityActionAsync(game.Context(s.Self));
        pass.Should().BeOfType<PriorityAction.PassAction>("there is no level left to gain");
    }
}
