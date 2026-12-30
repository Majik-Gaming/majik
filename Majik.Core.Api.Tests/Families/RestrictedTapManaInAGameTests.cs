using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class RestrictedTapManaInAGameTests
{
    private const string Haven = "Haven of the Spirit Dragon";
    private const string Dragon = "Dragon Hatchling";
    private const string Changeling = "Universal Automaton";
    private const string FamilyId = "line.tap-for-mana";
    private const string Partition = TapForManaFamily.CreatureSpellMana;
    private static readonly string[] Colours = ["W", "U", "B", "R", "G"];

    // The named-card and generated variant sweeps play all five abilities, then cast a real changeling with each.
    internal static async Task PlayPrintedLine(string name, Variant variant, string parameters)
    {
        var subtype = Enum.Parse<CardSubtype>(parameters.Split(';')[1]);
        var filter = CostSpellFilter.CreatureOfSubtype(subtype);
        foreach (var colour in Colours)
        {
            using var game = Table.New(variant);
            var table = Table.Of(game);
            var you = table.You;
            var land = table.Put(name);
            var abilities = land.EffectiveAbilities.OfType<ManaAbility>().ToList();
            var restricted = abilities.Where(a => a.SpendRestriction is not null).ToList();
            restricted.Select(a => a.ManaGenerated).Should().BeEquivalentTo(Colours.Select(ManaCost.Parse));
            restricted.Should().OnlyContain(a => a.SpendRestriction!.SpellFilter == filter && a.Rider == null);
            var mana = restricted.Single(a => a.ManaGenerated == ManaCost.Parse(colour));

            (await game.ActAsync(you, new PriorityAction.ActivateManaAbility(land, mana))).Should().BeTrue();
            you.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(colour)));
            land.IsTapped.Should().BeTrue();
            game.Services.Stack.IsEmpty.Should().BeTrue();
            game.Players.Where(p => p != you).Should().OnlyContain(p => p.ManaPool.IsEmpty);

            // The other player's turn is a separate check that the third seat can activate at priority.
            // Move to its main phase without advancing the step and emptying its pool.
            game.SetTurn(you);
            var spell = game.Place(you, Changeling, ZoneType.Hand);
            (await game.CastAsync(you, spell)).Should().BeTrue("a creature with changeling is every creature type (CR 702.73a)");
            await game.ResolveAsync();
            spell.Zone.Should().Be(ZoneType.Battlefield);
            you.ManaPool.IsEmpty.Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Haven, 2)]
    public async Task ADeckBuiltHaven_PaysForADragonButNotOtherSpells(int seats)
    {
        using var game = MainPhase(seats);
        var you = game.Players[^1];
        game.SetTurn(you);
        var land = (Permanent)game.Place(you, Haven);
        land.CardTypes.Should().Equal(CardType.Land);
        land.Subtypes.Should().BeEmpty();
        land.Supertypes.Should().BeEmpty();
        land.ManaCost.Should().BeEmpty();
        var dragon = game.Place(you, Dragon, ZoneType.Hand);
        var goblin = game.Place(you, "Goblin Guide", ZoneType.Hand);
        var bolt = game.Place(you, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(you, "1");

        (await game.CastAsync(you, goblin)).Should().BeFalse();
        (await game.CastAsync(you, bolt, game.Alice)).Should().BeFalse();
        land.IsTapped.Should().BeFalse();
        (await game.CastAsync(you, dragon)).Should().BeTrue("Haven alone can supply the red pip");
        await game.ResolveAsync();
        dragon.Zone.Should().Be(ZoneType.Battlefield);
        (goblin.Zone, bolt.Zone).Should().Be((ZoneType.Hand, ZoneType.Hand));
        land.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APlayersGameAndDeckAdmission_AcceptTheGeneratedHaven(int seats)
    {
        var cards = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Haven], cards, seats).Should().BeEmpty();
        var generated = DefinitionGenerator.Generate(cards.GetByName(Haven)!);
        generated.Card.Should().NotBeNull();
        generated.Refusals.Should().BeEmpty();
        using var game = MainPhase(seats, playersGame: true);
        var land = game.Place(game.Alice, Haven, ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land))).Should().BeTrue();
        land.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AKindredInstantWithChangeling_CannotSpendTheBlack()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, Haven);
        var inversion = game.Place(game.Alice, "Nameless Inversion", ZoneType.Hand);
        var target = game.Place(game.Bob, "Grizzly Bears");
        CurrentCharacteristics.HasSubtype(inversion, CardSubtype.Dragon).Should().BeTrue();
        CurrentCharacteristics.HasType(inversion, CardType.Creature).Should().BeFalse();
        await Tap(game, game.Alice, land, "B");
        game.AddMana(game.Alice, "1");

        (await game.CastAsync(game.Alice, inversion, target)).Should().BeFalse();
        inversion.Zone.Should().Be(ZoneType.Hand);
        game.Alice.ManaPool.Black.Should().Be(1);

        game.AddMana(game.Alice, "B");
        (await game.CastAsync(game.Alice, inversion, target)).Should().BeTrue("the unrestricted black pays");
        game.Alice.ManaPool.Black.Should().Be(1, "the restricted black remains");
    }

    [Fact]
    public async Task ColoredMana_CannotPayAnActivation_EvenOnADragon()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, Haven);
        var dragon = game.Place(game.Alice, Dragon);
        var signet = (Permanent)game.Place(game.Alice, "Rakdos Signet");
        var pump = dragon.Abilities.OfType<ActivatedAbility>().Single();

        await Tap(game, game.Alice, land, "R");
        (await game.ActivateAsync(game.Alice, pump)).Should().BeFalse();
        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(signet, signet.Abilities.OfType<ManaAbility>().First()));
        signet.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.Black.Should().Be(0);
        game.Alice.ManaPool.Red.Should().Be(1);

        land.Untap();
        await Tap(game, game.Alice, land, "C");
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(
            signet, signet.Abilities.OfType<ManaAbility>().First()))).Should().BeTrue();
        signet.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.Black.Should().Be(1);
        game.Alice.ManaPool.Red.Should().Be(2);
        game.Alice.ManaPool.Colorless.Should().Be(0);
    }

    [Fact]
    public async Task ARestrictedSourceAndAFilterCanBothBeOffered_WhileTheyCannotPayTogether()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Chameleon Colossus"], Battlefield: [Haven, "Fire-Lit Thicket", "Forest", "Wastes", "Wastes"]), new Seat());
        var spell = table.In(table.Alice, ZoneType.Hand, "Chameleon Colossus");
        var haven = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Haven);
        var thicket = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Fire-Lit Thicket");
        var forest = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Forest");
        var wastes = table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.Name == "Wastes").ToArray();
        table.ManaAnswer = _ => new ChooseManaCommand([haven.InstanceId, thicket.InstanceId, .. wastes.Select(c => c.InstanceId)]);
        var recovered = false;
        table.ManaAnswerAfterRefusal = _ =>
        {
            recovered = true;
            return new ChooseManaCommand([haven.InstanceId, forest.InstanceId, .. wastes.Select(c => c.InstanceId)]);
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)), maxTurns: 1);

        var prompt = table.Prompts.Select(p => p.ManaPayment).OfType<ManaPaymentViewDto>().First();
        prompt.PayableSources!.Select(s => s.PermanentId).Should().BeEquivalentTo(
            new[] { haven.InstanceId, thicket.InstanceId, forest.InstanceId }.Concat(wastes.Select(c => c.InstanceId)));
        table.Problems.Should().ContainSingle(p => p.StartsWith("ChooseManaCommand rejected", StringComparison.Ordinal));
        recovered.Should().BeTrue();
        spell.Zone.Should().Be(ZoneType.Battlefield);
        (haven.IsTapped, thicket.IsTapped, forest.IsTapped).Should().Be((true, false, true));
        wastes.Should().OnlyContain(c => c.IsTapped);
    }

    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Graveyard)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task FloatingManaKeepsItsRestrictionAfterTheLandLeaves(ZoneType destination)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, Haven);
        await Tap(game, game.Alice, land, "R");
        game.Leave(land, destination);
        var dragon = game.Place(game.Alice, Dragon, ZoneType.Hand);
        var goblin = game.Place(game.Alice, "Goblin Guide", ZoneType.Hand);
        game.AddMana(game.Alice, "1");

        (await game.CastAsync(game.Alice, goblin)).Should().BeFalse();
        (await game.CastAsync(game.Alice, dragon)).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory, SecondEffectCase]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Partition)]
    public async Task ReplacingTheColorLeavesTheRestrictionOnTheMana(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        await ScenarioKit.Cast(game, game.Alice, "False Dawn", "1W");
        await game.ResolveAsync();
        var land = (Permanent)game.Place(game.Alice, Haven);
        await Tap(game, game.Alice, land, "R");
        var creature = game.Place(game.Alice, "Thraben Inspector", ZoneType.Hand);
        var changeling = game.Place(game.Alice, Changeling, ZoneType.Hand);

        game.Alice.ManaPool.White.Should().Be(1);
        game.Alice.ManaPool.Red.Should().Be(0);
        (await game.CastAsync(game.Alice, creature)).Should().BeFalse();
        (await game.CastAsync(game.Alice, changeling)).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task AGameForkKeepsFloatingRestrictionsAndCanSpendIndependently()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, Haven);
        await Tap(game, game.Alice, land, "R");
        var dragon = game.Place(game.Alice, Dragon, ZoneType.Hand);
        var goblin = game.Place(game.Alice, "Goblin Guide", ZoneType.Hand);
        game.AddMana(game.Alice, "1");
        var fork = Fork(game.Players, game.Services.Stack, game.Services.TurnState);
        var child = Fork(fork.Game.Players, fork.Game.Services.Stack, fork.Game.Services.TurnState);

        using (child.Driver.Open())
        {
            var you = child.Game.Players[0];
            child.Driver.SetPosition(you, 1, StepStateType.PreCombatMain);
            var childDragon = child.State.CardMap[dragon.InstanceId];
            var childGoblin = child.State.CardMap[goblin.InstanceId];
            (await child.Driver.ActAsync(you, new PriorityAction.CastSpell(childGoblin, []))).Should().BeFalse();
            (await child.Driver.ActAsync(you, new PriorityAction.CastSpell(childDragon, []))).Should().BeTrue();
            childDragon.Zone.Should().Be(ZoneType.Stack);
        }

        fork.Game.Players[0].ManaPool.Red.Should().Be(1);
        fork.State.CardMap[dragon.InstanceId].Zone.Should().Be(ZoneType.Hand);
        game.Alice.ManaPool.Red.Should().Be(1);
        dragon.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BotUsesHavenForDragonsAndDoesNotSpendItOnTheGoblin(int seats)
    {
        using var game = MainPhase(seats);
        var you = game.Players[^1];
        var land = (Permanent)game.Place(you, Haven);
        var wastes = (Permanent)game.Place(you, "Wastes");
        var dragon = game.Place(you, "Woodland Changeling", ZoneType.Hand);
        var goblin = game.Place(you, "Goblin Guide", ZoneType.Hand);
        game.SetAgent(you, new BotPlayerAgent(you, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1)));

        await game.RunTurnAsync(you);

        dragon.Zone.Should().Be(ZoneType.Battlefield);
        goblin.Zone.Should().Be(ZoneType.Hand);
        (land.IsTapped, wastes.IsTapped).Should().Be((true, true));
    }

    private static TestGame MainPhase(int seats, bool playersGame = false)
    {
        var seat = new TestSeat(Deck: ["Grizzly Bears", "Grizzly Bears"]);
        return new TestGame(seat, seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            playersGame: playersGame);
    }

    private static async Task Tap(TestGame game, Player player, Permanent land, string colour)
    {
        var ability = land.EffectiveAbilities.OfType<ManaAbility>().Single(a => a.ManaGenerated == ManaCost.Parse(colour));
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeTrue();
    }

    private static SandboxGame Fork(IReadOnlyList<Player> players, Majik.Core.Stack.Stack stack, TurnState turn) =>
        SandboxGame.From(players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            stack, turn, EmbeddedCardRepository.Shared);
}
