using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Tests.Multiplayer;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class KickedAmountCardTests
{
    [Theory]
    [InlineData("Burst Lightning", CardType.Instant, "{R}", "{4}")]
    [InlineData("Roil Eruption", CardType.Sorcery, "{1}{R}", "{5}")]
    [InlineData("Rite of Replication", CardType.Sorcery, "{2}{U}{U}", "{5}")]
    public void PrintedCostsAndIdentity(string name, CardType type, string mana, string kicker)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        Assert.Equal(name, card.Name);
        Assert.True(card.HasType(type));
        Assert.Equal(mana, card.ManaCost);
        Assert.Same(game.Alice, card.Owner);
        Assert.Same(game.Alice, card.Controller);
        Assert.Equal(kicker, PrintedCastCosts.Kicker(card)!.KickerCost.ToBraceString());
    }

    [Theory]
    [InlineData("Burst Lightning", false, 2)]
    [InlineData("Burst Lightning", true, 4)]
    [InlineData("Roil Eruption", false, 3)]
    [InlineData("Roil Eruption", true, 5)]
    public async Task AnyTargetIncludesAPlayer(string name, bool kicked, int damage)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var life = game.Bob.LifeTotal;
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, card.ManaCost!);
        var kicker = PrintedCastCosts.Kicker(card)!;
        if (kicked) game.AddMana(game.Alice, kicker.KickerCost.ToBraceString());
        game.Script(game.Alice).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AdditionalCosts: kicked ? [kicker] : [])));
        Assert.Equal(ZoneType.Stack, card.Zone);
        await game.ResolveAsync();
        Assert.Equal(life - damage, game.Bob.LifeTotal);
    }

    // CR 120.3a, 608.2c: the caster and both opponents take the chosen amount once each.
    [Theory]
    [ThreeSeatCase("Breath of Darigaaz", 2, OpponentWordings.EachPlayer, "1R")]
    [ThreeSeatCase("Canopy Surge", 2, OpponentWordings.EachPlayer, "1G")]
    public async Task TheSweepDamagesAllThreePlayers(string name, string mana)
    {
        foreach (var kicked in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            game.SetTurn(game.Alice);
            var lives = game.Players.ToDictionary(p => p, p => p.LifeTotal);
            var card = game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, mana);
            if (kicked) game.AddMana(game.Alice, "2");
            Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
                AdditionalCosts: kicked ? [PrintedCastCosts.Kicker(card)!] : [])));
            await game.ResolveAsync();
            Assert.Equal(3, game.Players.Count);
            Assert.All(game.Players, p => Assert.Equal(lives[p] - (kicked ? 4 : 1), p.LifeTotal));
        }
    }

    // CR 115.1a, 608.2b: no noncreature target, and no tokens if the one legal target leaves.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopySpellNamesOneCreature(bool remove)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Bob, "Sol Ring");
        var card = game.Place(game.Alice, "Rite of Replication", ZoneType.Hand);
        game.AddMana(game.Alice, "2UU");
        Assert.False(await game.CastAsync(game.Alice, card));
        var flyer = game.Place(game.Bob, "Wind Drake");
        game.Script(game.Alice).QueueTargets([flyer]);
        Assert.True(await game.CastAsync(game.Alice, card));
        var request = game.Script(game.Alice).TargetRequestsSeen[^1];
        Assert.Equal((1, 1), (request.MinTargets, request.MaxTargets));
        Assert.Same(flyer, Assert.Single(request.LegalCandidates));
        if (remove)
        {
            var bounce = game.Place(game.Bob, "Unsummon", ZoneType.Hand);
            game.AddMana(game.Bob, "U");
            game.Script(game.Bob).QueueTargets([flyer]);
            Assert.True(await game.CastAsync(game.Bob, bounce));
        }
        await game.ResolveAsync();
        var creatures = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>();
        if (remove) Assert.Empty(creatures);
        else
        {
            var copy = Assert.Single(creatures);
            Assert.True(copy.IsToken);
            Assert.Same(game.Alice, copy.Controller);
            Assert.Equal(flyer.Name, copy.Name);
            Assert.True(copy.HasEffectiveKeyword("Flying"));
        }
    }
}
