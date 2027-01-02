using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class OptionalTargetPriceInAGameTests
{
    [Theory]
    [InlineData(2, "Embolden", false, 2, 4, 'W')]
    [InlineData(4, "Embolden", false, 2, 4, 'W')]
    [InlineData(2, "Embolden", true, 1, 4, 'W')]
    [InlineData(4, "Embolden", true, 1, 4, 'W')]
    [InlineData(2, "Sea God's Scorn", false, 4, 3, 'U')]
    [InlineData(4, "Sea God's Scorn", false, 4, 3, 'U')]
    [InlineData(2, "Sea God's Scorn", true, 4, 3, 'U')]
    [InlineData(4, "Sea God's Scorn", true, 4, 3, 'U')]
    public async Task TheOfferAndTargetPromptUseTheSameCost(
        int seats, string name, bool flashback, int generic, int maximum, char color)
    {
        foreach (var count in new[] { 0, 1, maximum })
        {
            using var game = NewGame(seats);
            var caster = game.Alice;
            var spell = PlaceSpell(game, caster, name, flashback);
            var discount = game.Place(caster, "Spellwild Ouphe");
            game.Place(game.Bob, "Hinata, Dawn-Crowned");
            var others = Enumerable.Range(1, maximum - 1)
                .Select(_ => game.Place(game.Bob, "Grizzly Bears")).ToArray();

            // The Ouphe reduces the cost by {2}; Hinata adds {1} per target.
            // One target with the discount needs one less mana than zero targets.
            var colored = color == 'U' ? "UU" : "W";
            var discounted = generic - 1;
            if (discounted > 1)
                game.AddMana(caster, $"{discounted - 1}{colored}");
            else if (discounted == 1)
                game.AddMana(caster, colored);
            Assert.Empty(GroupFlashbackInAGameTests.Offers(game, caster, spell));

            game.AddMana(caster, discounted > 0 ? "1" : color.ToString());
            Assert.Single(GroupFlashbackInAGameTests.Offers(game, caster, spell));
            var extra = count switch { 0 => 1, 1 => 0, _ => maximum - 1 };
            if (extra > 0) game.AddMana(caster, extra.ToString());

            object[] targets = count switch { 0 => [], 1 => [discount], _ => [discount, .. others] };
            var asked = false;
            game.Script(caster).QueueTargetChoice(request =>
            {
                asked = true;
                Assert.Equal(count == 1 ? 1 : 0, request.MinTargets);
                Assert.Equal(count == 0 ? 2 : count, Math.Min(request.MaxTargets, request.LegalCandidates.Count));
                return targets;
            });
            if (color == 'W' && count > 0)
                game.Script(caster).QueueDamageDivision(count == 1 ? [4] : [1, 1, 1, 1]);

            var cast = Assert.Single(GroupFlashbackInAGameTests.Offers(game, caster, spell));
            Assert.Equal(flashback, cast.AlternativeCost is FlashbackAlternativeCost);
            Assert.True(await game.ActAsync(caster, cast));
            Assert.True(asked);
            var onStack = Assert.IsType<Spell>(game.Services.Stack.Top);
            Assert.Equal(targets, onStack.ChosenTargets);
            await game.ResolveAsync();
            Assert.Equal(flashback ? ZoneType.Exile : ZoneType.Graveyard, spell.Zone);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsFinishAnOfferedCastWhenOnlyTheDiscountedTargetCanBePaid(int seats, bool client)
    {
        foreach (var (name, flashback, mana) in new[]
        {
            ("Embolden", false, "W"), ("Embolden", true, "W"),
            ("Sea God's Scorn", false, "2UU"), ("Sea God's Scorn", true, "2UU"),
        })
        {
            using var game = NewGame(seats);
            var caster = game.Alice;
            var spell = PlaceSpell(game, caster, name, flashback);
            var discount = game.Place(caster, "Spellwild Ouphe");
            game.AddMana(caster, mana);
            game.SetAgent(caster, Bot(caster, client));

            var cast = Assert.Single(GroupFlashbackInAGameTests.Offers(game, caster, spell));
            Assert.True(await game.ActAsync(caster, cast), name);
            var onStack = Assert.IsType<Spell>(game.Services.Stack.Top);
            Assert.Same(discount, Assert.Single(onStack.ChosenTargets));
            await game.ResolveAsync();
            Assert.Equal(flashback ? ZoneType.Exile : ZoneType.Graveyard, spell.Zone);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsCanTakeMoreThanOneTargetToEarnTheDiscount(int seats, bool client)
    {
        using var game = NewGame(seats);
        var caster = game.Alice;
        var spell = game.Place(caster, "Embolden", ZoneType.Hand);
        game.Place(caster, "Hinata, Dawn-Crowned");
        game.AddMana(caster, "W");
        game.SetAgent(caster, Bot(caster, client));

        var cast = Assert.Single(GroupFlashbackInAGameTests.Offers(game, caster, spell));
        Assert.True(await game.ActAsync(caster, cast));
        var onStack = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal(2, onStack.ChosenTargets.Count);
        Assert.NotSame(onStack.ChosenTargets[0], onStack.ChosenTargets[1]);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    private static Card PlaceSpell(TestGame game, Player caster, string name, bool flashback)
    {
        if (flashback && name == "Sea God's Scorn")
            game.Place(caster, "Lier, Disciple of the Drowned");
        return game.Place(caster, name, flashback ? ZoneType.Graveyard : ZoneType.Hand);
    }

    private static IPlayerAgent Bot(Player caster, bool client) => client
        ? BotSeat.Create(caster, "Default", 23, "heuristic")
        : new HeuristicBotAgent();

    private static TestGame NewGame(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        game.SetTurn(game.Alice);
        return game;
    }
}
