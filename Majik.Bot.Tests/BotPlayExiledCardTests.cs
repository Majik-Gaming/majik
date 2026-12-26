using FluentAssertions;
using Majik.Bot.Heuristic;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// CR 608.2g, 702.75a — the bot at "you may play the exiled card without paying its mana cost" (#5662 step 2): the offer comes
/// through the normal yes/no path, every bot answers it the same way every time, no prompt is left open, and a card the bot may not
/// look at is nothing it computes from.
/// </summary>
public sealed class BotPlayExiledCardTests
{
    private static IPlayerAgent TableBot(Player player) =>
        BotSeat.Create(player, BotSeat.ConfigFor("Default", seed: 1, "heuristic"));

    private static async Task<(string Zone, bool Land)> Plays(int seed, Func<Player, IPlayerAgent> bot, string hidden)
    {
        using var game = new TestGame(alice: new(Deck: [hidden, "Forest", "Island", "Swamp", "Mountain", "Plains"]), seed: seed);
        game.SetAgent(game.Alice, bot(game.Alice));
        var bridge = (Permanent)game.Enter(game.Alice, "Mosswort Bridge");
        await game.ResolveAsync();
        var card = (Card)game.Alice.Zones.Exile.GetCards().Single();
        card.IsExiledFaceDown.Should().BeTrue();
        bridge.Untap();
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "G");
        var access = bridge.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility);

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        await game.ResolveAsync();

        game.Services.Stack.GetAll().Should().BeEmpty("no prompt is left open");
        return (card.Zone.ToString(), Majik.Core.Cards.CurrentCharacteristics.HasType(card, Majik.Core.Cards.Types.CardType.Land));
    }

    public static TheoryData<string> Hidden() => new() { "Grizzly Bears", "Mountain" };

    [Theory]
    [MemberData(nameof(Hidden))]
    public async Task EveryBotAnswersTheOfferTheSameWayEachTime(string hidden)
    {
        var table = await Plays(seed: 1, TableBot, hidden);
        table.Zone.Should().Be("Battlefield", "a free card is taken: the bot accepts a card-advantage offer");
        (await Plays(seed: 1, TableBot, hidden)).Should().Be(table);
        (await Plays(seed: 5, TableBot, hidden)).Should().Be(table, "the answer does not depend on the seed");
        (await Plays(seed: 1, _ => new HeuristicBotAgent(), hidden)).Should().Be(table);
        (await Plays(seed: 1, _ => new DeterministicBotAgent(), hidden)).Should().Be(table);
    }

    [Theory]
    [InlineData("Grizzly Bears", false, false)]
    [InlineData("Mountain", true, false)]
    [InlineData("Grizzly Bears", true, true)]
    public async Task TheBotChoosesKnollOnlyWhenTheConditionAndPlayAreAvailable(
        string hidden, bool dealtEnoughDamage, bool playsCard)
    {
        using var game = new TestGame(alice: new(Deck: [hidden, "Forest", "Island", "Swamp", "Plains"]));
        game.SetTurn(game.Bob);
        var knoll = (Permanent)game.Enter(game.Alice, "Spinerock Knoll");
        await game.ResolveAsync();
        var exiled = game.Alice.Zones.Exile.GetCards().Single();
        knoll.Untap();
        var access = knoll.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility);
        if (dealtEnoughDamage)
        {
            foreach (var name in new[] { "Lightning Bolt", "Shock", "Shock" })
            {
                var burn = game.Place(game.Alice, name, ZoneType.Hand);
                game.AddMana(game.Alice, "R");
                (await game.CastAsync(game.Alice, burn, game.Bob)).Should().BeTrue();
                await game.ResolveAsync();
            }
        }

        game.AddMana(game.Alice, "R");
        var context = game.Context(game.Alice);
        Majik.Core.Api.OfferedPriorityActions.For(context, game.Services.Effects)
            .OfType<PriorityAction.ActivateAbility>().Should().Contain(action => action.Ability == access,
                "the condition is checked on resolution, so the player can still activate the ability (CR 602.2, 608.2c)");
        LegalActionEnumerator.ForPriority(context, game.Alice).OfType<PriorityAction.ActivateAbility>()
            .Any(action => action.Ability == access).Should().Be(playsCard);

        var agent = TableBot(game.Alice);
        game.SetAgent(game.Alice, agent);
        var picked = await agent.ChoosePriorityActionAsync(context);
        (picked is PriorityAction.ActivateAbility action && action.Ability == access).Should().Be(playsCard);
        if (playsCard)
        {
            (await game.ActAsync(game.Alice, picked)).Should().BeTrue();
            await game.ResolveAsync();
        }
        exiled.Zone.Should().Be(playsCard ? ZoneType.Battlefield : ZoneType.Exile);
    }
}
