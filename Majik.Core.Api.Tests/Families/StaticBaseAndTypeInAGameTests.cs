using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class StaticBaseAndTypeInAGameTests
{
    private const string Both = "Other creatures you control have base power and toughness 5/3 and are Juggernauts in addition to their other creature types.";

    private static (int, int) Stats(Permanent creature) => (creature.GetEffectivePower(), creature.GetEffectiveToughness());

    private static AbilityDef.Static Read(string text)
    {
        var card = new CardEntity { Name = "Fixture", Layout = "normal", TypeLine = "Creature", OracleText = text };
        var family = new StaticBaseAndTypeFamily();
        var reading = family.Read(card, text)!;
        reading.Should().NotBeNull();
        family.TryRender(reading).Should().Be(text);
        return (AbilityDef.Static)family.Define(reading)!.Value.Single();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Rule613_6_TheSameOtherCreaturesGetTheTypeAndBaseBeforeCounters(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var elf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        CountersService.Add(elf, CounterType.PlusOnePlusOne);
        var ability = new AbilityDef.Static(ContinuousEffectDef.Of(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & ObjectFilter.Other),
            new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Juggernaut])),
            new LayerPart.PtSet(PtFormula.Of(5, 3))));
        using var scope = game.Game.EnterScope();
        var definition = CardDefinition.Creature("Fixture", "{2}", 4, 7).WithAbility(ability);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        Stats(elf).Should().Be((6, 4));
        CurrentCharacteristics.HasSubtype(elf, CardSubtype.Elf).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(elf, CardSubtype.Juggernaut).Should().BeTrue();
        Stats(source).Should().Be((4, 7));
        CurrentCharacteristics.HasSubtype(source, CardSubtype.Juggernaut).Should().BeFalse();
        Read(Both).Should().Be(ability);
    }

    private static Permanent Source(TestGame game, string text)
    {
        var definition = CardDefinition.Creature("Fixture source", "{1}", 4, 7).WithAbility(Read(text));
        return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Rule613_4_BaseOverwritesTheCdaAndKeepsEveryModifier(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        var goyf = (Permanent)game.Place(game.Alice, "Tarmogoyf");
        Stats(goyf).Should().Be((1, 2));
        var anthem = game.Place(game.Alice, "Glorious Anthem");
        CountersService.Add(goyf, CounterType.PlusOnePlusOne);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(goyf, 3, 3));
        var source = Source(game, Both);
        Stats(goyf).Should().Be((10, 8));
        game.Services.Effects.Register(AbilityEffects.LoseAll(source));
        source.Abilities.Should().BeEmpty();
        CurrentCharacteristics.HasSubtype(goyf, CardSubtype.Juggernaut).Should().BeTrue();
        Stats(goyf).Should().Be((10, 8), "the effect already started in layer 4 (CR 613.6)");
        game.Services.Effects.ExpireEndOfTurn();
        Stats(goyf).Should().Be((7, 5));
        game.Leave(anthem, ZoneType.Exile);
        game.Leave(source, ZoneType.Exile);
        Stats(goyf).Should().Be((2, 3));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rule613_7_TheLaterSetWinsEvenWhenOneStartsInLayerFour(bool temporaryFirst)
    {
        using var game = new TestGame();
        var elf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        void Set() => game.Services.Effects.Register(PtEffects.BecomesPtUntilEndOfTurn(elf, 0, 1));
        if (temporaryFirst) Set();
        var first = Source(game, Both);
        if (!temporaryFirst) Set();
        Stats(elf).Should().Be(temporaryFirst ? (5, 3) : (0, 1));
        var second = game.Place(game.Bob, "Harmonious Archon");
        Stats(elf).Should().Be((3, 3));
        game.Leave(first, ZoneType.Exile);
        Stats(elf).Should().Be((3, 3));
        CurrentCharacteristics.HasSubtype(elf, CardSubtype.Juggernaut).Should().BeFalse();
        game.Leave(second, ZoneType.Exile);
        Stats(elf).Should().Be((0, 1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rule613_8_OnlyDuringAnimationDoesTheLandJoinTheGroup(bool typeFirst)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Forest");
        if (typeFirst) game.Place(game.Alice, "Hivestone");
        TypeEffects.RegisterLandAnimation(game.Services.Effects, land, CardSubtype.Elemental, 4, 4, false, true);
        if (!typeFirst) game.Place(game.Alice, "Hivestone");
        CurrentCharacteristics.HasSubtype(land, CardSubtype.Sliver).Should().BeTrue();
        game.Place(game.Bob, "Kudo, King Among Bears");
        Stats(land).Should().Be((2, 2));
        CurrentCharacteristics.HasSubtype(land, CardSubtype.Bear).Should().BeTrue();
        game.Services.Effects.ExpireEndOfTurn();
        CurrentCharacteristics.IsCreature(land).Should().BeFalse();
        CurrentCharacteristics.HasSubtype(land, CardSubtype.Bear).Should().BeFalse();
        CurrentCharacteristics.HasSubtype(land, CardSubtype.Sliver).Should().BeFalse();
        CurrentCharacteristics.HasSubtype(land, CardSubtype.Forest).Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rule613_8_TheGroupReadingASubtypeWaitsForTheGroupAddingIt(bool readsFirst)
    {
        using var game = new TestGame();
        var elf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        const string grant = "Other Slivers you control are Bears in addition to their other types.";
        if (readsFirst) Source(game, grant);
        var stone = game.Place(game.Alice, "Hivestone");
        if (!readsFirst) Source(game, grant);
        CurrentCharacteristics.HasSubtype(elf, CardSubtype.Bear).Should().BeTrue();
        game.Leave(stone, ZoneType.Exile);
        CurrentCharacteristics.HasSubtype(elf, CardSubtype.Bear).Should().BeFalse();
    }

    [Fact]
    public void Rule707_2_AnAffectedCopyKeepsOnlyCopiableValuesWhenItLeavesTheGroup()
    {
        using var game = new TestGame();
        var elf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var changeling = (Permanent)game.Place(game.Alice, "Woodland Changeling");
        var faceDown = (Permanent)game.Place(game.Alice, "Siege Mastodon");
        faceDown.MarkFaceDown();
        Stats(faceDown).Should().Be((2, 2));
        var source = Source(game, Both);
        foreach (var creature in new[] { changeling, faceDown, elf })
        {
            Stats(creature).Should().Be((5, 3));
            CurrentCharacteristics.HasSubtype(creature, CardSubtype.Juggernaut).Should().BeTrue();
        }
        CurrentCharacteristics.HasSubtype(changeling, CardSubtype.Dragon).Should().BeTrue();
        var copy = Assert.Single(TokenFactory.CreateCopies(elf, game.Bob, zones: game.Services.Zones));
        Stats(copy).Should().Be((1, 1));
        CurrentCharacteristics.HasSubtype(copy, CardSubtype.Elf).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(copy, CardSubtype.Juggernaut).Should().BeFalse();
        game.Leave(source, ZoneType.Exile);
        Stats(faceDown).Should().Be((2, 2));
        CurrentCharacteristics.HasSubtype(faceDown, CardSubtype.Juggernaut).Should().BeFalse();
    }

    [Fact]
    public void Rule704_5g_MarkedDamageIsLethalAfterTheBaseChanges()
    {
        using var game = new TestGame();
        var target = (Creature)game.Place(game.Alice, "Siege Mastodon");
        DamageFunnel.Deal(target, 1, (Permanent)game.Place(game.Bob, "Grizzly Bears"), events: game.Services.EventBus);
        game.CheckStateBasedActions();
        target.Zone.Should().Be(ZoneType.Battlefield);
        game.Enter(game.Bob, "Godhead of Awe");
        game.CheckStateBasedActions();
        target.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public void Rule109_5_TheCurrentControllersGroupGetsTheTypeAndItsLordBonus()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var a = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var b = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        var lord = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Sliver, allPlayers: true));
        var stone = (Permanent)game.Place(game.Alice, "Hivestone");
        Stats(a).Should().Be((2, 2));
        Stats(b).Should().Be((1, 1));
        stone.ChangeController(game.Bob);
        Stats(a).Should().Be((1, 1));
        Stats(b).Should().Be((2, 2));
        var copy = Assert.Single(TokenFactory.CreateCopies(stone, game.Alice, zones: game.Services.Zones));
        Stats(a).Should().Be((2, 2));
        game.Leave(copy, ZoneType.Exile);
        Stats(a).Should().Be((1, 1));
        game.Game.Leave(game.Alice, LeaveReason.Conceded);
        Stats(b).Should().Be((1, 1), "the owner of the stolen source left (CR 800.4a)");
    }

    // Humility's two parts, using the existing ability removal until the combined wording has a reader.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rule613_6_RemovalPreventsAGroupEffectThatStartsOnlyAtSevenB(bool removalFirst)
    {
        using var game = new TestGame();
        var creature = (Permanent)game.Place(game.Bob, "Siege Mastodon");
        Permanent? humility = null;
        void Remove()
        {
            var definition = CardDefinition.Enchantment("Fixture", "{4}")
                .WithAbility(Read("Creatures have base power and toughness 1/1."));
            humility = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
            game.Services.Effects.Register(AbilityEffects.PermanentsLoseAll(humility, ObjectFilter.Is(CardType.Creature)));
        }

        if (removalFirst) Remove();
        var godhead = (Permanent)game.Place(game.Bob, "Godhead of Awe");
        if (!removalFirst) Remove();
        godhead.HasEffectiveKeyword("Flying").Should().BeFalse();
        Stats(godhead).Should().Be((1, 1));
        Stats(creature).Should().Be((1, 1));
        game.Leave(humility!, ZoneType.Exile);
        godhead.HasEffectiveKeyword("Flying").Should().BeTrue();
        Stats(godhead).Should().Be((4, 4));
        Stats(creature).Should().Be((1, 1));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AGroupEffectKeepsItsRecipientsInAFork(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var elf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var source = game.Place(game.Bob, "Kudo, King Among Bears");
        var fork = SandboxGame.From(game.Players, new GameRandom(127), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.StackCopyIssues.Should().BeEmpty();
        game.Leave(source, ZoneType.Exile);
        Stats(elf).Should().Be((1, 1));
        using var scope = fork.Driver.Open();
        var copy = (Permanent)fork.State.CardMap[elf.InstanceId];
        Stats(copy).Should().Be((2, 2));
        CurrentCharacteristics.HasSubtype(copy, CardSubtype.Bear).Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReplayRestoresBothPartsAfterTheCast(int seats)
    {
        const int seed = 127;
        const string card = "Kudo, King Among Bears";
        GameFacade Position()
        {
            var first = new Seat(Hand: [card], Battlefield: ["Forest", "Plains", "Llanowar Elves"]);
            var other = new Seat();
            return seats == 2 ? LiveTable.Create(first, other).Facade : LiveTable.Create(first, other, other, other).Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var spell = live.Alice.Zones.Hand.CardsView.Single(c => c.Name == card);
        CardImplementation.RefusalOf(spell).Should().BeNull();
        for (int i = 0; i < 50; i++)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (spell.Zone == ZoneType.Battlefield) break;
            var command = prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true ? LiveTable.Cast(spell)
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, prompt);
            await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        spell.Zone.Should().Be(ZoneType.Battlefield);
        Check(live);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, Position).WaitAsync(HangGuard.Bound);
        Check(replay);
        StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
            .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));

        static void Check(GameFacade game)
        {
            var elf = (Permanent)game.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == "Llanowar Elves");
            Stats(elf).Should().Be((2, 2));
            CurrentCharacteristics.HasSubtype(elf, CardSubtype.Bear).Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Rule613_6_TheAddedTypeCannotDisqualifyARecipientFromTheLaterPart(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var elf = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        var archon = (Permanent)game.Place(game.Alice, "Harmonious Archon");
        var source = Source(game, "Non-Archon creatures have base power and toughness 5/3 and are Archons in addition to their other types.");
        CurrentCharacteristics.HasSubtype(elf, CardSubtype.Archon).Should().BeTrue();
        Stats(elf).Should().Be((5, 3), "the new Archon was in the group at layer 4");
        Stats(archon).Should().Be((4, 5), "the original Archon never joined the group");
        game.Leave(source, ZoneType.Exile);
        Stats(elf).Should().Be((3, 3), "the remaining source sees the Elf in layer 7b");
    }
}
