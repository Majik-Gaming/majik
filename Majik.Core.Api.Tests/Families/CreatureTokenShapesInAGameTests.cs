using System.Globalization;
using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The characteristics of a token a spell makes (CR 111.3). Each game casts a spell whose effect is the one the
/// spell family reads from the printed sentence, so no shape here depends on a card of that shape being printed.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class CreatureTokenShapesInAGameTests(ITestOutputHelper output)
{
    // CR 105.2c: no colour, so protection from a colour does not stop its damage; CR 111.3: an artifact and a creature.
    [Fact]
    public async Task AColorlessArtifactTokenHasNoColorAndIsDestroyedAsAnArtifact()
    {
        using var game = new TestGame();
        var token = Assert.Single(await Make(game, game.Alice, "Create a 1/1 colorless Myr artifact creature token."));

        token.GetEffectiveColors().Should().BeEmpty();
        CurrentCharacteristics.Types(token).Should().BeEquivalentTo([CardType.Artifact, CardType.Creature]);
        token.Name.Should().Be("Myr Token");

        await ScenarioKit.Cast(game, game.Bob, "Shatter", "1R", token);
        await game.ResolveAsync();
        token.Zone.Should().NotBe(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ProtectionFromAColorDoesNotStopAColorlessTokensDamage()
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var token = Assert.Single(await Make(game, game.Alice, "Create a 2/2 colorless Soldier artifact creature token with first strike."));
        var knight = (Permanent)game.Place(game.Bob, "Black Knight");

        token.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(token, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(knight, token)]));
        await game.RunTurnAsync(game.Alice);

        knight.Zone.Should().NotBe(ZoneType.Battlefield, "a colorless source is not white");
    }

    // CR 105.2b: both colours at once.
    [Fact]
    public async Task ATwoColorTokenIsBothColors()
    {
        using var game = new TestGame();
        var token = Assert.Single(await Make(game, game.Alice, "Create a 2/2 white and black Spirit creature token."));
        token.GetEffectiveColors().Should().BeEquivalentTo([ManaColor.White, ManaColor.Black]);

        var blade = game.Place(game.Bob, "Doom Blade", ZoneType.Hand);
        game.AddMana(game.Bob, "1B");
        (await game.CastAsync(game.Bob, blade)).Should().BeFalse("the token is black, so there is no nonblack creature");

        await ScenarioKit.Cast(game, game.Bob, "Dark Betrayal", "B", token);
        await game.ResolveAsync();
        token.Zone.Should().NotBe(ZoneType.Battlefield);
    }

    // CR 111.4, 205.3m: each subtype counts, and the name is both.
    [Fact]
    public async Task ATokenWithTwoSubtypesCountsForALordOfEachAndIsNamedForBoth()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Alice, "Goblin King");
        await ScenarioKit.PutReplacement(game, game.Alice, "Elvish Archdruid");
        var token = Assert.Single(await Make(game, game.Alice, "Create a 1/1 red Goblin Elf creature token."));

        token.Name.Should().Be("Goblin Elf Token");
        token.GetEffectiveSubtypes().Should().Equal(CardSubtype.Goblin, CardSubtype.Elf);
        (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((3, 3));
    }

    // CR 702.10b, 702.3b: haste lifts the wait of CR 302.6, and defender stops an attack after the wait.
    [Fact]
    public async Task HasteAttacksAtOnceAndDefenderDoesNot()
    {
        using var game = new TestGame();
        var hasty = Assert.Single(await Make(game, game.Alice, "Create a 2/3 red Minotaur creature token with haste."));
        var wall = Assert.Single(await Make(game, game.Alice, "Create a 0/4 white Wall creature token with defender."));
        var plain = Assert.Single(await Make(game, game.Alice, "Create a 1/1 white Soldier creature token."));

        Combat.BlockLegality.CanAttack(hasty, out _).Should().BeTrue();
        Combat.BlockLegality.CanAttack(plain, out _).Should().BeFalse();
        wall.ClearSummoningSickness();
        Combat.BlockLegality.CanAttack(wall, out _).Should().BeFalse();
    }

    // CR 702.108a: the token's own prowess, and a doubled one grows by itself.
    [Fact]
    public async Task AProwessTokenGrowsOnANoncreatureSpell()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var tokens = await Make(game, game.Alice, "Create a 1/1 blue Djinn Monk creature token with flying and prowess.");
        tokens.Should().HaveCount(2);

        await ScenarioKit.Cast(game, game.Alice, "Sprout", "G");
        await game.ResolveAsync();

        foreach (var token in tokens)
        {
            token.GetEffectivePower().Should().Be(2);
            token.HasEffectiveKeyword("Flying").Should().BeTrue();
        }
    }

    // CR 603.2c: six tokens enter at once, one trigger for each.
    [Fact]
    public async Task SixTokensEnterInOneEvent()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Soul Warden");
        var batches = game.Record<CardsMovedTogetherEvent>();
        var life = game.Alice.LifeTotal;

        var tokens = await Make(game, game.Alice, "Create six 1/1 green Saproling creature tokens.");

        tokens.Should().HaveCount(6);
        batches.Where(batch => batch.Moves.Moves.Any(move => move.ArrivedCard is Permanent { IsToken: true }))
            .Should().ContainSingle();
        game.Alice.LifeTotal.Should().Be(life + 6);
    }

    // CR 614.1a, 616.1: two doublers, every characteristic kept.
    [Fact]
    public async Task TwoDoublersGiveFourTimesTheTokens()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        await ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives");

        var tokens = await Make(game, game.Alice,
            "Create two 1/1 white and blue Spirit enchantment creature tokens with flying and vigilance.");

        tokens.Should().HaveCount(8);
        foreach (var token in tokens) Matches(token, [ManaColor.White, ManaColor.Blue], CardType.Enchantment);
    }

    // CR 707.2: copiable values.
    [Fact]
    public async Task ACopyOfTheTokenAndACreatureThatBecomesACopyHaveItsColorsTypesAndKeywords()
    {
        using var game = new TestGame();
        var token = Assert.Single(await Make(game, game.Alice,
            "Create a 3/3 white and black Spirit artifact creature token with flying and vigilance."));
        var copy = Assert.Single(TokenFactory.CreateCopies(token, game.Bob, zones: game.Services.Zones));
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, bears, token);

        foreach (var made in new[] { copy, bears })
        {
            Matches(made, [ManaColor.White, ManaColor.Black], CardType.Artifact);
            made.GetEffectivePower().Should().Be(3);
        }
    }

    // CR 701.6a, 608.2n.
    [Fact]
    public async Task ACounteredSpellMakesNoToken()
    {
        using var game = new TestGame();
        var card = Spell(game, game.Alice, "Create two 1/1 colorless Myr artifact creature tokens.");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();

        Tokens(game).Should().BeEmpty();
    }

    // CR 800.4a: the caster leaves with the spell on the stack.
    [Fact]
    public async Task NoTokenComesWhenTheCasterConcedesWithTheSpellOnTheStack()
    {
        using var game = new TestGame(carol: new());
        var card = Spell(game, game.Alice, "Create two 1/1 colorless Myr artifact creature tokens.");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();

        Tokens(game).Should().BeEmpty();
        game.Services.Stack.IsEmpty.Should().BeTrue();
        game.Alice.HasLost.Should().BeTrue();
        game.Bob.HasLost.Should().BeFalse();
    }

    // CR 707.10: a fork resolves its own spell and leaves the live game alone.
    [Fact]
    public async Task AForkResolvesTheSpellWithTheSameTokens()
    {
        using var live = new TestGame();
        live.SetTurn(live.Alice);
        var card = Spell(live, live.Alice, "Create two 3/3 blue and red Elemental creature tokens with flying.");
        (await live.CastAsync(live.Alice, card)).Should().BeTrue();

        var fork = SandboxGame.From(live.Players, new GameRandom(17), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();

        var made = fork.Game.Players[0].Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken).ToArray();
        made.Should().HaveCount(2);
        foreach (var token in made) Matches(token, [ManaColor.Blue, ManaColor.Red], null);
        Tokens(live).Should().BeEmpty();
    }

    // CR 613.1f: an ability goes; colours and types stay.
    [Fact]
    public async Task LosingAllAbilitiesRemovesEveryKeywordButKeepsColorsAndTypes()
    {
        using var game = new TestGame();
        var token = Assert.Single(await Make(game, game.Alice,
            "Create a 2/2 white and black Spirit artifact creature token with flying, vigilance, and lifelink."));
        game.Services.Effects.Register(AbilityEffects.LoseAll(token));

        foreach (var keyword in new[] { "Flying", "Vigilance", "Lifelink" }) token.HasEffectiveKeyword(keyword).Should().BeFalse();
        token.GetEffectiveColors().Should().BeEquivalentTo([ManaColor.White, ManaColor.Black]);
        CurrentCharacteristics.Types(token).Should().Contain(CardType.Artifact);
    }

    // CR 702.4b, 702.2b, 702.15b, 702.19b, 702.20b: each keyword does its work in a combat of the token.
    [Theory]
    [InlineData("Create a 3/3 white Knight creature token with double strike.", null, 6, 0)]
    [InlineData("Create a 1/1 black Rat creature token with deathtouch.", "Hill Giant", 0, 0)]
    [InlineData("Create a 2/2 white Vampire creature token with lifelink.", null, 2, 2)]
    [InlineData("Create a 5/5 green Wurm creature token with trample.", "Hill Giant", 2, 0)]
    [InlineData("Create a 2/2 white Knight creature token with vigilance.", null, 2, 0)]
    public async Task ACombatKeywordWorksOnTheToken(string sentence, string? blocker, int damage, int gained)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var token = Assert.Single(await Make(game, game.Alice, sentence));
        var giant = blocker is null ? null : (Permanent)game.Place(game.Bob, blocker);
        var (mine, theirs) = (game.Alice.LifeTotal, game.Bob.LifeTotal);

        token.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(token, game.Bob)]));
        if (giant is not null) game.Script(game.Bob).QueueBlockers(new BlockPlan([new(giant, token)]));
        await game.RunTurnAsync(game.Alice);

        game.Bob.LifeTotal.Should().Be(theirs - damage);
        game.Alice.LifeTotal.Should().Be(mine + gained);
        if (giant is not null) giant.Zone.Should().NotBe(ZoneType.Battlefield);
        if (token.Zone == ZoneType.Battlefield)
            token.IsTapped.Should().Be(!sentence.Contains("vigilance", StringComparison.Ordinal));
    }

    // CR 702.111b, 702.17b.
    [Fact]
    public async Task MenaceAndReachDecideTheBlocks()
    {
        using var game = new TestGame();
        var menace = Assert.Single(await Make(game, game.Alice, "Create a 2/2 red Goblin creature token with menace."));
        var reach = Assert.Single(await Make(game, game.Alice, "Create a 2/4 green Spider creature token with reach."));
        var plain = Assert.Single(await Make(game, game.Alice, "Create a 2/2 green Bear creature token."));
        var flyer = (Permanent)game.Place(game.Bob, "Wind Drake");

        Combat.BlockLegality.MenaceSatisfied(menace, 1).Should().BeFalse();
        Combat.BlockLegality.MenaceSatisfied(menace, 2).Should().BeTrue();
        Combat.BlockLegality.CanBlock(reach, flyer, out _).Should().BeTrue();
        Combat.BlockLegality.CanBlock(plain, flyer, out _).Should().BeFalse();
    }

    // CR 702.11b, 702.12b.
    [Fact]
    public async Task HexproofIsNoTargetForAnOpponentAndIndestructibleIsNotDestroyed()
    {
        using var game = new TestGame();
        await Make(game, game.Alice, "Create a 3/3 green Beast creature token with hexproof.");
        var murder = game.Place(game.Bob, "Murder", ZoneType.Hand);
        game.AddMana(game.Bob, "1BB");
        (await game.CastAsync(game.Bob, murder)).Should().BeFalse("the only creature has hexproof");

        var golem = Assert.Single(await Make(game, game.Alice, "Create a 3/3 colorless Golem artifact creature token with indestructible."));
        await ScenarioKit.Cast(game, game.Bob, "Murder", "1BB", golem);
        await game.ResolveAsync();
        golem.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 702.73a: every creature type, so a lord of a type the sentence does not name counts it.
    [Fact]
    public async Task AChangelingTokenIsEveryCreatureTypeAndIsNamedForItsPrintedOne()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Alice, "Goblin King");
        var token = Assert.Single(await Make(game, game.Alice, "Create a 1/1 blue Shapeshifter creature token with changeling."));

        token.Name.Should().Be("Shapeshifter Token");
        token.GetEffectiveSubtypes().Should().Contain([CardSubtype.Goblin, CardSubtype.Elf, CardSubtype.Shapeshifter]);
        (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((2, 2));
    }

    // The saved commands make the same tokens again.
    [Fact]
    public async Task ASavedGameComesBackWithTheTokens()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(6917));
        var table = SavedPosition();
        using var facade = table.Facade;
        var call = table.In(table.Alice, ZoneType.Hand, "Master's Call");
        GameSnapshot? snapshot = null;
        table.Observe = prompt =>
        {
            if (snapshot is null && call.Zone == ZoneType.Graveyard && table.StackCount == 0) snapshot = facade.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(call)), maxTurns: 1);
        table.Problems.Should().BeEmpty();
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Assert.IsType<GameSnapshot>(snapshot)))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(6917));
        using var restored = await GameFacade.FromSnapshot(saved, () => SavedPosition().Facade).WaitAsync(HangGuard.Bound);
        var tokens = restored.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken).ToArray();
        tokens.Should().HaveCount(2);
        tokens.Select(token => token.InstanceId).Should().Equal(table.Alice.Zones.Battlefield.GetCards()
            .OfType<Permanent>().Where(card => card.IsToken).Select(card => card.InstanceId));
        foreach (var token in tokens)
        {
            token.Name.Should().Be("Myr Token");
            token.GetEffectiveColors().Should().BeEmpty();
            CurrentCharacteristics.Types(token).Should().BeEquivalentTo([CardType.Artifact, CardType.Creature]);
        }
    }

    private static LiveTable SavedPosition() => LiveTable.Create(
        new Seat(Hand: ["Master's Call"], Battlefield: ["Plains", "Plains", "Plains"]), new Seat());

    // One event of many tokens, doubled twice: the work each token costs does not grow with their number.
    [Fact]
    public void ManyDoubledTokensCostTheSameEach()
    {
        var few = MeasureTokens(50).ForGrowthBaseline("Creating 200 doubled tokens.") / 200;
        var many = MeasureTokens(100).AtMost(few * 3 / 2 * 400 - 1,
            $"Creating 400 doubled tokens against {few:N0} bytes per token for 200.") / 400;

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"bytes per token: {few} at 200, {many} at 400"));
    }

    private static AllocationMeasurement.Samples MeasureTokens(int count)
    {
        var made = new EffectDef.CreateCreatureTokens(QuantityDef.Of(count), 1, 1, Seq.Of(ManaColor.White, ManaColor.Blue),
            Seq.Of(CardSubtype.Bird, CardSubtype.Soldier), Seq.Of("Flying", "Vigilance"));
        var definition = CardDefinition.Sorcery("Token Witness", "{0}").Spell(static _ => { }, made).Build();
        TestGame? game = null;
        try
        {
            var bytes = AllocationMeasurement.MeasureBytes(() =>
            {
                var resolution = game!.ResolveAsync();
                if (!resolution.IsCompleted)
                    throw new InvalidOperationException("The measured resolution must complete on the calling thread.");
                resolution.Sync();
            }, beforeEachPass: () =>
            {
                game?.Dispose();
                game = new TestGame();
                ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season").Sync();
                ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives").Sync();
                var card = game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
                new ValueTask<bool>(game.CastAsync(game.Alice, card)).Sync().Should().BeTrue();
            });
            Tokens(game!).Should().HaveCount(4 * count);
            return bytes;
        }
        finally
        {
            game?.Dispose();
        }
    }

    private static void Matches(Permanent token, ManaColor[] colors, CardType? extra)
    {
        token.GetEffectiveColors().Should().BeEquivalentTo(colors);
        if (extra is { } type) CurrentCharacteristics.Types(token).Should().BeEquivalentTo([type, CardType.Creature]);
        else CurrentCharacteristics.Types(token).Should().Equal(CardType.Creature);
        token.HasEffectiveKeyword("Flying").Should().BeTrue();
    }

    /// <summary>A sorcery of <paramref name="you"/>'s whose spell is the family's reading of the sentence.</summary>
    private static Card Spell(TestGame game, Player you, string sentence)
    {
        var family = new FixedCreatureTokenSpellFamily();
        var row = new CardEntity { Name = "Token Witness", TypeLine = "Sorcery", OracleText = sentence };
        var reading = family.Read(row, sentence) ?? throw new InvalidOperationException($"Not read: {sentence}");
        var definition = CardDefinition.Sorcery("Token Witness", "{0}")
            .Spell(static _ => { }, family.DefineSpell(reading)!.Effect).Build();
        return game.Place(you, (Card)DefinitionBuild.Build(definition, you), ZoneType.Hand);
    }

    private static async Task<Permanent[]> Make(TestGame game, Player you, string sentence)
    {
        var before = Tokens(game);
        var card = Spell(game, you, sentence);
        (await game.CastAsync(you, card)).Should().BeTrue();
        await game.ResolveAsync();
        return Tokens(game).Except(before).ToArray();
    }

    private static Permanent[] Tokens(TestGame game) => game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards())
        .OfType<Permanent>().Where(permanent => permanent.IsToken).ToArray();
}
