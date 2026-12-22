using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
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
        CurrentTypes.Types(token).Should().BeEquivalentTo([CardType.Artifact, CardType.Creature]);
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
        CurrentTypes.Types(token).Should().Contain(CardType.Artifact);
    }

    // One event of many tokens, doubled twice: the work each token costs does not grow with their number.
    [Fact]
    public async Task ManyDoubledTokensCostTheSameEach()
    {
        await BytesPerToken(5);
        var few = await BytesPerToken(25);
        var many = await BytesPerToken(100);

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"bytes per token: {few} at 100, {many} at 400"));
        many.Should().BeLessThan(few * 3 / 2);
    }

    private static async Task<long> BytesPerToken(int count)
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        await ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives");
        var made = new EffectDef.CreateCreatureTokens(QuantityDef.Of(count), 1, 1, Seq.Of(ManaColor.White, ManaColor.Blue),
            Seq.Of(CardSubtype.Bird, CardSubtype.Soldier), Seq.Of("Flying", "Vigilance"));
        var definition = CardDefinition.Sorcery("Token Witness", "{0}").Spell(static _ => { }, made).Build();
        var card = game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();

        var before = GC.GetAllocatedBytesForCurrentThread();
        await game.ResolveAsync();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        Tokens(game).Should().HaveCount(4 * count);
        return bytes / (4 * count);
    }

    private static void Matches(Permanent token, ManaColor[] colors, CardType? extra)
    {
        token.GetEffectiveColors().Should().BeEquivalentTo(colors);
        if (extra is { } type) CurrentTypes.Types(token).Should().BeEquivalentTo([type, CardType.Creature]);
        else CurrentTypes.Types(token).Should().Equal(CardType.Creature);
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
