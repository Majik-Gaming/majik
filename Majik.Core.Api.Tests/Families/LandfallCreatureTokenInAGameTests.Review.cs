using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

// Project 350769385, architect review: whole cards at three and four seats, and what happens to a token with an ability.
public sealed partial class LandfallCreatureTokenInAGameTests
{
    // Every completed card is cast from hand with its other lines, then two lands enter at once by a spell (CR 603.2c, 603.6a).
    [Theory]
    [InlineData(Sporemound, "Saproling Token", 1, null)]
    [InlineData("Zendikar's Roil", "Elemental Token", 1, null)]
    [InlineData(Ress, "Officer Token", 2, null)]
    [InlineData(Giant, "Elf Warrior Token", 1, "Reach")]
    [InlineData(Nesting, "Dragon Egg Token", 1, "Flying")]
    [InlineData("Rampaging Baloths", "Beast Token", 1, "Trample")]
    public async Task ACastCardSeesTwoLandsOfOneSpellAtFourSeats(string name, string token, int each, string? keyword)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Carol;
        game.SetTurn(you);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        Assert.Null(CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared, 4).FirstOrDefault());
        var card = (Permanent)await ScenarioKit.Cast(game, you, name, row.ManaCost!);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        if (keyword is not null) Assert.True(card.HasEffectiveKeyword(keyword));

        for (var i = 0; i < 4; i++) game.Place(you, "Forest", ZoneType.Library);
        await ScenarioKit.Cast(game, you, "Explosive Vegetation", "{3}{G}");
        await game.ResolveAsync();

        Assert.Equal(2, you.Zones.Battlefield.CardsView.Count(c => c.Name == "Forest"));
        Assert.Equal(each * 2, Named(you, token).Count());
        foreach (var other in game.Players.Where(seat => seat != you)) Assert.Empty(Tokens(other));
    }

    // CR 109.5, 603.2: control of the land as it enters is what counts, not who owns it.
    [Fact]
    public async Task ALandCountsForThePlayerItEntersUnder()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, Nesting);
        game.Place(game.Bob, Sporemound);
        Together(game, (game.Place(game.Alice, "Forest", ZoneType.Hand), game.Bob),
            (game.Place(game.Carol, "Swamp", ZoneType.Hand), game.Bob));
        await game.ResolveAsync();
        Assert.Empty(Tokens(game.Alice));
        Assert.Equal(2, Tokens(game.Bob).Count());

        Together(game, (game.Place(game.Bob, "Mountain", ZoneType.Hand), game.Alice));
        await game.ResolveAsync();
        Assert.Single(Eggs(game.Alice));
        Assert.Equal(2, Tokens(game.Bob).Count());
    }

    // CR 603.10a, 603.3b: Eggs of three players and Nesting Dragon die at once.
    [Fact]
    public async Task EveryEggOfAWrathLeavesItsLastControllerADragon()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Nesting);
        game.Place(game.Bob, Nesting);
        await Lay(game, game.Alice);
        (await Lay(game, game.Alice)).ChangeController(game.Carol);
        await Lay(game, game.Bob);
        await ScenarioKit.Cast(game, game.Alice, "Wrath of God", "{2}{W}{W}");
        await game.ResolveAsync();
        foreach (var seat in game.Players)
        {
            Assert.Empty(Eggs(seat));
            Assert.Single(Dragons(seat));
        }
    }

    // CR 700.4, 701.21a: a sacrifice is a death.
    [Fact]
    public async Task ASacrificedEggLeavesADragon()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Nesting);
        var egg = await Lay(game, game.Alice);
        var seer = (Permanent)game.Place(game.Alice, "Viscera Seer");
        game.Script(game.Alice).QueueFromBattlefield(offered => offered.Single(card => ReferenceEquals(card, egg)));
        Assert.True(await game.ActivateAsync(game.Alice, seer.Abilities.OfType<ActivatedAbility>().Single()));
        await game.ResolveAsync();
        Assert.Empty(Eggs(game.Alice));
        await Pumps(game, game.Alice, Assert.Single(Dragons(game.Alice)));
    }

    // CR 603.10a, 613.1f, 111.3: an Egg with no abilities leaves nothing; the ability is the token's, so a Nesting Dragon
    // that lost its own changes nothing.
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public async Task OnlyTheEggsOwnLossOfAbilitiesStopsTheDragon(bool egg, int dragons)
    {
        using var game = new TestGame();
        var nest = (Permanent)game.Place(game.Alice, Nesting);
        var token = await Lay(game, game.Alice);
        game.Services.Effects.Register(AbilityEffects.LoseAll(egg ? token : nest));
        Assert.Equal(!egg, token.HasEffectiveKeyword("Defender"));
        await Die(game, token);
        Assert.Equal(dragons, Dragons(game.Alice).Count());
    }

    // CR 707.2: a creature that becomes a copy of the Egg has the Egg's ability; Nesting Dragon and other creatures have none.
    [Fact]
    public async Task TheInnerAbilityBelongsToTheEggAndItsCopiesOnly()
    {
        using var game = new TestGame();
        var nest = (Permanent)game.Place(game.Alice, Nesting);
        var egg = await Lay(game, game.Alice);
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Assert.Single(nest.Abilities.OfType<TriggeredAbility>());
        await Die(game, nest, (Permanent)game.Place(game.Alice, "Grizzly Bears"));
        Assert.Empty(Dragons(game.Alice));
        CopyEffects.RegisterCopy(game.Services.Effects, bears, egg);
        await Die(game, bears);
        await Pumps(game, game.Bob, Assert.Single(Dragons(game.Bob)));
        Assert.Empty(Dragons(game.Alice));
        Assert.Single(Eggs(game.Alice));
    }

    // CR 201.5: only a whole quote is a quote. An apostrophe, a missing or extra mark, or the wrong level is not read,
    // nor is the nested ability on a token without defender, which no game here plays.
    [Theory]
    [InlineData("with defender and \"When this token dies, create a 2/2 red Dragon creature token with flying and \"{R}: This token gets +1/+0 until end of turn.\"\"")]
    [InlineData("with defender and \"When this token dies, create a 2/2 red Dragon creature token with flying and '{R}: This token gets +1/+0 until end of turn.\"")]
    [InlineData("with defender and \"When this token dies, create a 2/2 red Dragon creature token with flying and {R}: This token gets +1/+0 until end of turn.'\"")]
    [InlineData("with defender and \"When this token dies, create a 2/2 red Dragon's creature token with flying.\"")]
    [InlineData("with defender and \"When this token dies, create a 2/2 red Dragon creature token with flying and '{R}: This token gets +1/+0 until end of turn'.\"")]
    [InlineData("with defender and \"When this token dies, create a 2/2 red Dragon creature token with flying and '{R}: This token gets +1/+0 until end of turn.' Draw a card.\"")]
    [InlineData("with defender and \"When this token dies, you may create a 2/2 red Dragon creature token with flying and '{R}: This token gets +1/+0 until end of turn.'\"")]
    [InlineData("with defender and \"When this token leaves the battlefield, create a 2/2 red Dragon creature token with flying and '{R}: This token gets +1/+0 until end of turn.'\"")]
    [InlineData("with defender and \"Morbid — When this token dies, create a 2/2 red Dragon creature token with flying and '{R}: This token gets +1/+0 until end of turn.'\"")]
    [InlineData("with defender and \"When Nesting Dragon dies, create a 2/2 red Dragon creature token with flying and '{R}: This token gets +1/+0 until end of turn.'\"")]
    [InlineData("with defender and \"When this token dies, create a 2/2 red Dragon creature token with flying and '{R}: This creature gets +1/+0 until end of turn.'\"")]
    [InlineData("and \"When this token dies, create a 2/2 red Dragon creature token with flying and '{R}: This token gets +1/+0 until end of turn.'\"")]
    [InlineData("with \"When this token dies, create a 2/2 red Dragon creature token with flying and '{R}: This token gets +1/+0 until end of turn.'\"")]
    [InlineData("with flying and \"When this token dies, create a 2/2 red Dragon creature token with flying and '{R}: This token gets +1/+0 until end of turn.'\"")]
    public void AnyOtherQuotingIsNotRead(string rest)
    {
        Assert.NotNull(ReadToken("with defender and \"When this token dies, create a 2/2 red Dragon creature token with flying and '{R}: This token gets +1/+0 until end of turn.'\""));
        Assert.Null(ReadToken(rest));
    }

    // CR 603.2c: 100 Eggs that die at once are 100 triggers, and the cost of each does not grow with their number.
    [Fact]
    public async Task OneHundredEggsDieInLinearTime()
    {
        static async Task<AllocationMeasurement.Samples> Cost(int count)
        {
            TestGame? game = null;
            Permanent[] eggs = [];
            try
            {
                var spent = AllocationMeasurement.MeasureBytes(() => DiesDrawProof.Kill(game!, eggs),
                    beforeEachPass: () =>
                    {
                        game?.Dispose();
                        var fixture = new TestGame();
                        game = fixture;
                        fixture.Place(fixture.Alice, Nesting);
                        var egg = new ValueTask<Permanent>(Lay(fixture, fixture.Alice)).Sync();
                        for (var i = 1; i < count; i++) TokenFactory.CreateCopies(egg, fixture.Alice, zones: fixture.Services.Zones);
                        fixture.ResolveAsync().Sync();
                        eggs = Eggs(fixture.Alice).ToArray();
                        Assert.Equal(count, eggs.Length);
                    });
                Assert.Equal(count, game!.Services.Triggers.PendingCount);
                await game.ResolveAsync();
                Assert.Equal(count, Dragons(game.Alice).Count());
                return spent;
            }
            finally
            {
                game?.Dispose();
            }
        }

        // Four times the Eggs: a cost per Egg that grows with their number at least doubles it.
        var few = (await Cost(25)).ForGrowthBaseline("25 Eggs dying together.") / 25;
        (await Cost(100)).AtMost(few * 2 * 100 + 99, $"100 Eggs dying together against {few:N0} bytes per Egg for 25.");
    }

    // A mutant that is the line it came from, or that no longer reads, would prove nothing.
    [Theory]
    [MemberData(nameof(Readings))]
    public void EveryProofMutantIsAnotherLineTheFamilyStillReads(LineReading reading)
    {
        var mutants = TriggeredPartitionGame.For(Partition)!.MutateReadings(reading).ToArray();
        Assert.Equal(mutants.Length, mutants.Select(mutant => mutant.Parameters).Distinct().Count());
        Assert.DoesNotContain(mutants, mutant => mutant.Parameters == reading.Parameters);
        Assert.All(mutants, mutant => Assert.NotNull(new TriggeredLineFamily().Define(mutant)));
    }
}
