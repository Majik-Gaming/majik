using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class StaticBaseSizeInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StagUsesItsCurrentControllersTurn(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var row = EmbeddedCardRepository.Shared.GetByName("Snowmelt Stag")!;
        var family = new ConditionalSelfStaticFamily();
        var definition = CardDefinition.Creature(row.Name, "{3}{U}", 2, 5)
            .WithAbility(new AbilityDef.Keyword("Vigilance"));
        foreach (var line in PrintedLines.Of(row))
            if (family.Read(row, line) is { } reading && family.DefineOn(row, reading) is { } abilities)
                foreach (var ability in abilities) definition.WithAbility(ability);
        var stag = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));

        await game.RunTurnAsync(game.Alice);
        Expect(5, 2);
        await game.RunTurnAsync(game.Bob);
        Expect(2, 5);

        game.Services.Effects.Register(ControlEffects.Gain(stag, game.Bob));
        Expect(5, 2);
        game.Services.Effects.Register(AbilityEffects.LoseAll(stag));
        StaticBonusProof.Stats(stag).Should().Be((2, 5));
        stag.HasEffectiveKeyword("Vigilance").Should().BeFalse();

        void Expect(int power, int toughness)
        {
            StaticBonusProof.Stats(stag).Should().Be((power, toughness));
            stag.HasEffectiveKeyword("Vigilance").Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StagsActivatedRestrictionEndsAtCleanup(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var stag = (Permanent)game.Place(game.Alice, "Snowmelt Stag");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        stag.ClearSummoningSickness();
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice, (stag, game.Bob));
        Assert.False(stag.IsTapped);

        var block = new BlockPlan([new(blocker, stag)]);
        var request = new BlockRequest(game.Bob, [stag], [blocker], game.Services.Effects);
        Assert.Null(request.Check(block));
        game.AddMana(game.Alice, "5UU");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(stag.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.NotNull(request.Check(block));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Null(request.Check(block));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheDruidChangesOnlyItsCreatureTypesAndSize(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var druid = (Permanent)game.Place(game.Alice, "Circle of the Moon Druid");
        game.SetTurn(game.Bob);
        Assert.True(CurrentCharacteristics.HasSubtype(druid, CardSubtype.Elf));
        Assert.Equal((2, 4), StaticBonusProof.Stats(druid));
        game.SetTurn(game.Alice);
        Assert.True(CurrentCharacteristics.HasSubtype(druid, CardSubtype.Bear));
        Assert.False(CurrentCharacteristics.HasSubtype(druid, CardSubtype.Druid));
        Assert.False(CurrentCharacteristics.HasSubtype(druid, CardSubtype.Elf));
        Assert.Equal((4, 2), StaticBonusProof.Stats(druid));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FuturistCanBeUntappedBeforeBlocks(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var operative = (Permanent)game.Place(game.Alice, "Futurist Operative");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        operative.ClearSummoningSickness();
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice, (operative, game.Bob));
        Assert.True(operative.IsTapped);
        Assert.Equal((1, 1), StaticBonusProof.Stats(operative));
        Assert.True(CurrentCharacteristics.HasSubtype(operative, CardSubtype.Human));
        Assert.True(CurrentCharacteristics.HasSubtype(operative, CardSubtype.Citizen));
        Assert.False(CurrentCharacteristics.HasSubtype(operative, CardSubtype.Ninja));

        var block = new BlockPlan([new(blocker, operative)]);
        var request = new BlockRequest(game.Bob, [operative], [blocker], game.Services.Effects);
        Assert.NotNull(request.Check(block));
        game.AddMana(game.Alice, "2U");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(operative.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.False(operative.IsTapped);
        Assert.Equal((3, 4), StaticBonusProof.Stats(operative));
        Assert.True(CurrentCharacteristics.HasSubtype(operative, CardSubtype.Ninja));
        Assert.False(CurrentCharacteristics.HasSubtype(operative, CardSubtype.Citizen));
        Assert.Null(request.Check(block));
        game.Game.Combat!.DeclareBlockers(block.Blockers);
        operative.Tap();
        Assert.True(game.Game.Combat.IsBlocked(operative));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TimberCountsAurasOfAnyControllerWithoutRefreshingItsTimestamp(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var timber = (Permanent)game.Place(game.Alice, "Timber Paladin");
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        using var scope = game.Game.EnterScope();
        var auras = new[] { game.Bob, game.Alice, game.Bob }.Select(owner =>
            (Permanent)game.Place(owner, DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Aura", "{1}")
                .WithSubtype(CardSubtype.Aura).Build(), owner))).ToArray();
        Expect(1, vigilance: false, trample: false);
        auras[0].AttachTo(timber);
        Expect(3, vigilance: false, trample: false);
        auras[1].AttachTo(timber);
        Expect(5, vigilance: true, trample: false);
        auras[2].AttachTo(timber);
        Expect(10, vigilance: true, trample: true);

        var later = PtEffects.BecomesPtUntilEndOfTurn(timber, 2, 2);
        game.Services.Effects.Register(later);
        auras[0].AttachTo(other);
        Expect(2, vigilance: true, trample: false);
        auras[0].AttachTo(timber);
        Expect(2, vigilance: true, trample: true);
        game.Services.Effects.Unregister(later);
        Expect(10, vigilance: true, trample: true);

        void Expect(int size, bool vigilance, bool trample)
        {
            Assert.Equal((size, size), StaticBonusProof.Stats(timber));
            var pure = LegacyBoard.Capture(game.Game).Compute()[timber.Ref];
            var payment = LegacyBoard.DuringManaPayment(game.Game, ManaPaymentState.Start(game.Alice), Sublayer.PtSwitch)
                .View[timber.Ref];
            Assert.Equal((size, size), (pure.Power, pure.Toughness));
            Assert.Equal((size, size), (payment.Power, payment.Toughness));
            Assert.Equal(vigilance, timber.HasEffectiveKeyword("Vigilance"));
            Assert.Equal(trample, timber.HasEffectiveKeyword("Trample"));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void DocOckChangesSizeAndGainsHexproofIndependently(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var doctor = (Permanent)game.Place(game.Alice, "Doc Ock, Sinister Scientist");
        var enemy = (Permanent)game.Place(game.Bob, "Doc Ock, Sinister Scientist");
        var graveyard = Enumerable.Range(0, 7).Select(_ => game.Place(game.Alice, "Forest", ZoneType.Graveyard)).ToArray();
        Assert.Equal((4, 5), StaticBonusProof.Stats(doctor));
        Assert.False(doctor.HasEffectiveKeyword("Hexproof"));
        game.Place(game.Alice, "Island", ZoneType.Graveyard);
        Assert.Equal((8, 8), StaticBonusProof.Stats(doctor));
        Assert.False(doctor.HasEffectiveKeyword("Hexproof"));

        using var scope = game.Game.EnterScope();
        var villain = CardDefinition.Creature("Fixture Villain", "{1}", 2, 2).WithSubtype(CardSubtype.Villain);
        var ally = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(villain, game.Alice));
        Assert.True(doctor.HasEffectiveKeyword("Hexproof"));
        Assert.False(enemy.HasEffectiveKeyword("Hexproof"));
        game.Services.Zones.MoveCard(graveyard[0], ZoneType.Graveyard, ZoneType.Exile, game.Alice);
        Assert.Equal((4, 5), StaticBonusProof.Stats(doctor));
        Assert.True(doctor.HasEffectiveKeyword("Hexproof"));
        ally.ChangeController(game.Bob);
        Assert.False(doctor.HasEffectiveKeyword("Hexproof"));
        Assert.True(enemy.HasEffectiveKeyword("Hexproof"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Utter Insignificance", 1)]
    [Validates("Utter Insignificance", 2)]
    [Validates("Utter Insignificance", 3)]
    [Validates("Utter Insignificance", 4)]
    public async Task UtterInsignificanceCanFlashInAndNeedsColorlessManaToExileItsHost(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(game.Bob, "Serra Angel");
        var row = EmbeddedCardRepository.Shared.GetByName("Utter Insignificance")!;
        game.SetTurn(game.Bob, StepStateType.Upkeep);
        var aura = (Permanent)await ScenarioKit.Cast(game, game.Alice, row.Name, KeywordLines.Mana(row.ManaCost!), host);
        await game.ResolveAsync();

        Assert.Same(host, aura.AttachedTo);
        Assert.Equal((1, 1), StaticBonusProof.Stats(host));
        Assert.False(host.HasEffectiveKeyword("Flying"));
        Assert.False(host.HasEffectiveKeyword("Vigilance"));
        var ability = Assert.Single(aura.Abilities.OfType<ActivatedAbility>());
        game.AddMana(game.Alice, "UUU");
        Assert.False(await game.ActivateAsync(game.Alice, ability));
        game.AddMana(game.Alice, "C");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, host.Zone);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Equal(1, game.Alice.ManaPool.Total);
    }

    [Fact]
    public async Task BothBotsCastConditionalCreaturesInAFourSeatGame()
    {
        const int seed = 37;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Island", 12).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        var cards = new[]
        {
            game.Place(game.Alice, "Snowmelt Stag", ZoneType.Hand),
            game.Place(game.Bob, "Futurist Operative", ZoneType.Hand),
            game.Place(game.Carol, "Circle of the Moon Druid", ZoneType.Hand),
        };
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
            foreach (var land in new[] { "Island", "Island", "Forest", "Forest" }) game.Place(player, land);
            game.Place(player, "Grizzly Bears");
        }

        using var faults = EngineDiagnostics.Collect();
        var casts = game.Record<SpellCastEvent>();
        var end = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 56).WaitAsync(HangGuard.Bound);
        Assert.All(cards, card => Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, card)));
        Assert.Equal(4, end.Standing.Rows.Count);
        Assert.True(end.Standing.Rows.Count(row => row.Left is null) <= 1, $"The game reached the turn limit at {end.TurnsPlayed} turns.");
        Assert.Empty(faults.Faults);
    }
}
