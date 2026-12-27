using FluentAssertions;
using Majik.Bot;
using Majik.Bot.Search;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class OpponentNontokenSacrificeInAGameTests
{
    internal const string Words = "Each opponent sacrifices a nontoken creature of their choice.";
    internal const string Chapter = "I — " + Words;
    private const string Family = "line.spell-instruction";
    private const string Partition = OpponentsSacrificeNontokenSpellRow.Partition;
    internal const string Lorehold = "Lorehold Charm";

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task OpponentsChooseInTurnOrderAndBothBloodArtistsSeeBothDeaths()
    {
        using var game = PerOpponentRemovalInAGameTests.Seats();
        game.SetTurn(game.Alice);
        var bobArtist = (Permanent)game.Place(game.Bob, "Blood Artist");
        var carolArtist = (Permanent)game.Place(game.Carol, "Blood Artist");
        var original = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Permanent token;
        using (game.Game.EnterScope())
        {
            carolArtist.ChangeController(game.Players[3]);
            token = TokenFactory.CreateCopies(original, game.Carol, 1, game.Services.Zones).Single();
        }
        var spare = game.Place(game.Players[3], "Darksteel Myr");
        bobArtist.AddRegenerationShield();
        var order = new List<string>();
        game.Script(game.Bob).QueueChoice(options =>
        {
            order.Add("first");
            options.Should().Equal(bobArtist);
            return [bobArtist];
        });
        game.Script(game.Carol).QueueChoice(_ => throw new InvalidOperationException("There is no eligible permanent."));
        game.Script(game.Players[3]).QueueChoice(options =>
        {
            order.Add("second");
            bobArtist.Zone.Should().Be(ZoneType.Battlefield);
            options.Should().BeEquivalentTo(new object[] { carolArtist, spare });
            return [carolArtist];
        });
        foreach (var player in new[] { game.Bob, game.Players[3] })
            for (var i = 0; i < 2; i++) game.Script(player).QueueTargets([game.Alice]);

        (await game.CastAsync(game.Alice, Fixture(game, game.Alice))).Should().BeTrue();
        await game.ResolveAsync();

        order.Should().Equal("first", "second");
        bobArtist.Zone.Should().Be(ZoneType.Graveyard);
        carolArtist.Zone.Should().Be(ZoneType.Graveyard);
        game.Carol.Zones.Graveyard.GetCards().Should().Contain(carolArtist);
        token.Zone.Should().Be(ZoneType.Battlefield);
        original.Zone.Should().Be(ZoneType.Battlefield);
        spare.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.LifeTotal.Should().Be(16);
    }

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    [ExpectsRefusedAnswer(typeof(ChooseOne<ICard>))]
    public async Task AProtectedCreatureIsExcludedAndAnAnimatedLandIsSacrificedToExile()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var protectedCreature = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var animated = (Permanent)game.Place(game.Bob, "Forest");
        game.Services.Effects.Register(RuleEffects.CantBeSacrificed(protectedCreature, Selector.Source));
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Source, new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])),
                new LayerPart.PtSet(PtFormula.Of(2, 2))), Layer.Type, animated));
        var exile = game.Place(game.Alice, "Rest in Peace", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        (await game.CastAsync(game.Alice, exile)).Should().BeTrue();
        await game.ResolveAsync();
        game.Script(game.Bob).QueueChoice(options =>
        {
            options.Should().Equal(animated);
            return [];
        });
        var sacrificed = game.Record<PermanentSacrificedEvent>();

        (await game.CastAsync(game.Alice, Fixture(game, game.Alice))).Should().BeTrue();
        await game.ResolveAsync();

        protectedCreature.Zone.Should().Be(ZoneType.Battlefield);
        animated.Zone.Should().Be(ZoneType.Exile);
        sacrificed.Should().ContainSingle();
    }

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ACopyMakesNewChoicesBeforeTheOriginalDoes()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var hexproof = game.Place(game.Bob, "Slippery Bogle");
        var indestructible = game.Place(game.Bob, "Darksteel Myr");
        game.Script(game.Bob).QueueChoice(options =>
        {
            options.Should().BeEquivalentTo(new object[] { hexproof, indestructible });
            return [indestructible];
        });
        game.Script(game.Bob).QueueChoice(options =>
        {
            options.Should().Equal(hexproof);
            return [hexproof];
        });
        (await game.CastAsync(game.Alice, Fixture(game, game.Alice))).Should().BeTrue();
        var original = game.Services.Stack.Top!;
        var copy = game.Place(game.Alice, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Alice, "RR");
        game.Script(game.Alice).QueueTargets([original]);
        (await game.CastAsync(game.Alice, copy)).Should().BeTrue();
        await game.ResolveAsync();
        await game.ResolveAsync();

        indestructible.Zone.Should().Be(ZoneType.Graveyard);
        hexproof.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ACardCopyOfATokenIsEligibleAlongsideOneHundredIneligibleTokens()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var card = (Permanent)game.Place(game.Bob, "Mind Stone");
        IReadOnlyList<Permanent> tokens;
        using (game.Game.EnterScope())
        {
            tokens = TokenFactory.CreateCopies(bears, game.Bob, 100, game.Services.Zones);
            CopyEffects.RegisterCopy(game.Services.Effects, card, tokens[0]);
        }
        card.IsToken.Should().BeFalse();
        game.Script(game.Bob).QueueChoice(options =>
        {
            options.Should().Equal(card);
            return [card];
        });

        (await game.CastAsync(game.Alice, Fixture(game, game.Alice))).Should().BeTrue();
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Graveyard);
        tokens.Should().OnlyContain(token => token.Zone == ZoneType.Battlefield);
    }

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task AChapterStillAppliesAfterItsSourceLeaves()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var victim = game.Place(game.Bob, "Grizzly Bears");
        var saga = await ChapterSagaGame.Enter(game, game.Alice, Chapter);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCardTo(saga, ZoneType.Exile);
        await game.ResolveAsync();
        victim.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task LoreholdCharmAndItsCopySacrificeDistinctArtifactsThroughRestInPeace(int seats)
    {
        using var game = seats == 2 ? new TestGame() : PerOpponentRemovalInAGameTests.Seats();
        game.SetTurn(game.Alice);
        var artifacts = new List<Card>();
        foreach (var opponent in game.Players.Skip(1))
        {
            var first = game.Place(opponent, "Darksteel Ingot");
            var second = game.Place(opponent, "Mind Stone");
            artifacts.AddRange([first, second]);
            game.Script(opponent).QueueChoice(options =>
            {
                options.Should().BeEquivalentTo(new object[] { first, second });
                return [first];
            });
            game.Script(opponent).QueueChoice(options =>
            {
                options.Should().Equal(second);
                return [second];
            });
        }

        var rest = game.Place(game.Alice, "Rest in Peace", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        (await game.CastAsync(game.Alice, rest)).Should().BeTrue();
        await game.ResolveAsync();
        var charm = game.Place(game.Alice, Lorehold, ZoneType.Hand);
        NamedCardFactory.DeclaredDefinitionOf(Lorehold).Should().NotBeNull();
        game.AddMana(game.Alice, "RW");
        game.Script(game.Alice).QueueMode(0);
        (await game.CastAsync(game.Alice, charm)).Should().BeTrue(string.Join("; ", game.Script(game.Alice).ActionsReversed));
        var original = game.Services.Stack.Top!;

        var copy = game.Place(game.Alice, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Alice, "RR");
        game.Script(game.Alice).QueueTargets([original]);
        (await game.CastAsync(game.Alice, copy)).Should().BeTrue();
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        await game.ResolveAsync();

        artifacts.Should().OnlyContain(artifact => artifact.Zone == ZoneType.Exile);
        sacrifices.Select(sacrifice => sacrifice.SacrificedCard).Should().BeEquivalentTo(artifacts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsGiveUpTheLeastValuableCreatureAndHoldAnEmptyCast(bool search)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        ICastJudgingAgent Bot(Player player) => search ? new SearchAgent(player) : new BotPlayerAgent(player, new BotConfig("Default"));
        game.SetAgent(game.Bob, new SacrificeChooser(Bot(game.Bob)));
        var spell = Fixture(game, game.Alice);
        var caster = Bot(game.Alice);
        caster.WouldCast(game.Context(game.Alice), spell).Should().BeFalse();
        var giant = game.Place(game.Bob, "Hill Giant");
        var bear = game.Place(game.Bob, "Grizzly Bears");
        caster.WouldCast(game.Context(game.Alice), spell).Should().BeTrue();
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();
        giant.Zone.Should().Be(ZoneType.Battlefield);
        bear.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsCastLoreholdCharmForAnArtifactCardAndNotForTokens(bool search)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        ICastJudgingAgent caster = search ? new SearchAgent(game.Alice) : new BotPlayerAgent(game.Alice, new BotConfig("Default"));
        var stone = (Permanent)game.Place(game.Alice, "Mind Stone");
        using (game.Game.EnterScope()) TokenFactory.CreateCopies(stone, game.Bob, 1, game.Services.Zones);
        var charm = game.Place(game.Alice, Lorehold, ZoneType.Hand);
        caster.WouldCast(game.Context(game.Alice), charm).Should().BeFalse();

        var victim = game.Place(game.Bob, "Mind Stone");
        caster.WouldCast(game.Context(game.Alice), charm).Should().BeTrue();
        game.AddMana(game.Alice, "RW");
        var definition = game.Context(game.Alice).SpellDefinitions!(charm, game.Alice)!;
        var modes = ModeJudge.Choose(game.Context(game.Alice), game.Alice, charm, definition, [0, 1, 2], 1)!;
        modes.Should().Equal(0);
        game.Script(game.Alice).QueueMode(modes[0]);
        game.Script(game.Bob).QueueChoice(options => [options.Single()]);
        (await game.CastAsync(game.Alice, charm)).Should().BeTrue();
        await game.ResolveAsync();
        victim.Zone.Should().Be(ZoneType.Graveyard);
        stone.Zone.Should().Be(ZoneType.Battlefield);
    }

    private sealed class SacrificeChooser(ICastJudgingAgent bot) : StubAgent, IPlayerAgent
    {
        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext context, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<IReadOnlyList<object>> ChooseAsync(GameContext context, ChoiceRequest request, CancellationToken ct) =>
            bot.ChooseAsync(context, request, ct);
    }

    internal static Card Fixture(TestGame game, Player owner) =>
        game.Place(owner, (Card)DefinitionBuild.Build(Definition("Sacrifice Fixture", "{0}"), owner), ZoneType.Hand);

    internal static CardDefinition Definition(string name, string manaCost)
    {
        var effect = OpponentsSacrificeNontokenEffectFamily.ReadWords(Words[..^1].ToLowerInvariant())!;
        return CardDefinition.Instant(name, manaCost).Spell(_ => { }, effect).Build();
    }
}
