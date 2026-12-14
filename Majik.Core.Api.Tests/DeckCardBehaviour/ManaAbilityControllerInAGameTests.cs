using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>CR 109.5, 602.2, 605.3, 106.4. The activating player spends and receives the mana.</summary>
public sealed class ManaAbilityControllerInAGameTests
{
    [Theory]
    [InlineData("Azorius Signet", "C", "WU", true)]
    [InlineData("Boros Signet", "C", "RW", true)]
    [InlineData("Dimir Signet", "C", "UB", true)]
    [InlineData("Golgari Signet", "C", "BG", true)]
    [InlineData("Gruul Signet", "C", "RG", true)]
    [InlineData("Izzet Signet", "C", "UR", true)]
    [InlineData("Orzhov Signet", "C", "WB", true)]
    [InlineData("Rakdos Signet", "C", "BR", true)]
    [InlineData("Selesnya Signet", "C", "GW", true)]
    [InlineData("Simic Signet", "C", "GU", true)]
    [InlineData("Energy Refractor", "CC", "U", false)]
    [InlineData("Cave of Temptation", "C", "U", true)]
    [InlineData("Painted Bluffs", "C", "U", true)]
    [InlineData("Shimmering Grotto", "C", "U", true)]
    [InlineData("Unknown Shores", "C", "U", true)]
    [InlineData("Fire-Lit Thicket", "R", "GG", true)]
    public async Task AStolenSource_SpendsAndAddsManaForItsController(string name, string price, string output, bool taps)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Bob, name);
        source.ChangeController(game.Alice);
        var made = ManaCost.Parse(output);
        var ability = Assert.Single(source.Abilities.OfType<IManaAbility>(),
            a => a.ExtraCost?.Mana is not null && a.ManaGenerated == made);
        var activate = new PriorityAction.ActivateManaAbility(source, ability);

        game.AddMana(game.Bob, price);
        game.AddMana(game.Carol, "G");
        Assert.False(ability.CanActivate());
        game.Bob.EmptyManaPool();
        game.AddMana(game.Alice, price);

        Assert.True(await game.ActAsync(game.Alice, activate));
        Assert.Equal(ManaCounts.Of(made), game.Alice.ManaPool.Counts);
        Assert.True(game.Bob.ManaPool.IsEmpty);
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("G")), game.Carol.ManaPool.Counts);
        Assert.Equal(taps, source.IsTapped);
    }

    [Fact]
    public async Task ACopyOfASignet_ChargesTheCopyControllerAndTapsOnlyTheCopy()
    {
        using var game = new TestGame(carol: new());
        var original = (Permanent)game.Place(game.Bob, "Dimir Signet");
        game.Script(game.Alice).QueueFromPile(original);
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Sculpting Steel");
        copy.ChangeController(game.Carol);
        game.AddMana(game.Carol, "C");

        var ability = Assert.Single(copy.Abilities.OfType<IManaAbility>());
        Assert.True(await game.ActAsync(game.Carol, new PriorityAction.ActivateManaAbility(copy, ability)));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("UB")), game.Carol.ManaPool.Counts);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.True(game.Bob.ManaPool.IsEmpty);
        Assert.True(copy.IsTapped);
        Assert.False(original.IsTapped);
    }

    [Fact]
    public async Task AStolenChromaticSphere_DrawsForTheActivatingPlayerEvenAfterSacrifice()
    {
        using var game = new TestGame(carol: new());
        var sphere = (Permanent)game.Place(game.Bob, "Chromatic Sphere");
        sphere.ChangeController(game.Alice);
        var draw = game.Place(game.Alice, "Island", ZoneType.Library);
        var ownersTopCard = game.Place(game.Bob, "Swamp", ZoneType.Library);
        var blue = ManaCost.Parse("U");
        var ability = Assert.Single(sphere.Abilities.OfType<IManaAbility>(), a => a.ManaGenerated == blue);
        game.AddMana(game.Alice, "C");

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(sphere, ability)));
        Assert.Contains(sphere, game.Bob.Zones.Graveyard.GetCards());
        Assert.Contains(draw, game.Alice.Zones.Hand.GetCards());
        Assert.Contains(ownersTopCard, game.Bob.Zones.Library.GetCards());
        Assert.Equal(ManaCounts.Of(blue), game.Alice.ManaPool.Counts);
        Assert.True(game.Bob.ManaPool.IsEmpty);
        Assert.True(game.Carol.ManaPool.IsEmpty);
        Assert.Empty(game.Services.Stack.GetAll());
    }

    [Fact]
    public async Task AStolenBoseiju_PaysItsControllersLife()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Bob, "Boseiju, Who Shelters All");
        source.ChangeController(game.Alice);
        game.Bob.SetLifeTotal(1);

        var ability = Assert.Single(source.Abilities.OfType<IManaAbility>());
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, ability)));
        Assert.Equal(18, game.Alice.LifeTotal);
        Assert.Equal(1, game.Bob.LifeTotal);
        Assert.Equal(20, game.Carol.LifeTotal);
        Assert.Equal(1, game.Alice.ManaPool.Colorless);
        Assert.True(game.Bob.ManaPool.IsEmpty);
        Assert.True(game.Carol.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASignetStolenMidTurn_OffersAutoPayAndReplaysTheSeparatePools(bool ownerFloatsMana)
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Zealous Conscripts", "Psychic Frog"],
                Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain", "Mountain", "Wastes"]),
            new Seat(Battlefield: ["Dimir Signet", "Wastes"]),
            new Seat(Battlefield: ["Forest"]));

        var table = Position();
        using var facade = table.Facade;
        var signet = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Dimir Signet");
        var conscripts = table.In(table.Alice, ZoneType.Hand, "Zealous Conscripts");
        var frog = table.In(table.Alice, ZoneType.Hand, "Psychic Frog");
        var bobLand = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Wastes");
        var carolLand = (Permanent)table.In(table.Carol, ZoneType.Battlefield, "Forest");
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = facade.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await facade.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(19)).WaitAsync(HangGuard.Bound);

        var castConscripts = false;
        var castFrog = false;
        var frogPayment = false;
        while (true)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (frog.Zone == ZoneType.Battlefield && prompt.PlayerId == table.Alice.Id) break;
            GameCommand command;
            if (prompt.ExpectedKinds.Contains(nameof(MulliganCommand))) command = new MulliganCommand(true);
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                command = new ChooseTargetsCommand([signet.InstanceId]);
            else if (prompt.ManaPayment is { } mana)
            {
                if (castFrog)
                {
                    frogPayment = true;
                    Assert.Equal(table.Alice.Id, prompt.PlayerId);
                    Assert.True(mana.AutoPayAvailable);
                    Assert.Contains(mana.PayableSources!, s => s.PermanentId == signet.InstanceId);
                }
                command = new ChooseManaCommand([]);
            }
            else if (!castConscripts && prompt.PlayerId == table.Alice.Id && facade.CurrentPhase == StepStateType.PreCombatMain)
            {
                castConscripts = true;
                command = LiveTable.Cast(conscripts);
            }
            else if (castConscripts && table.StackCount > 0 && prompt.PlayerId == table.Bob.Id && ownerFloatsMana && !bobLand.IsTapped)
                command = new ActivateManaAbilityCommand(bobLand.InstanceId, "C");
            else if (castConscripts && table.StackCount > 0 && prompt.PlayerId == table.Carol.Id && !carolLand.IsTapped)
                command = new ActivateManaAbilityCommand(carolLand.InstanceId, "G");
            else if (!castFrog && prompt.PlayerId == table.Alice.Id && signet.Controller == table.Alice)
            {
                Assert.True(table.Alice.ManaPool.IsEmpty);
                Assert.Equal(ownerFloatsMana ? 1 : 0, table.Bob.ManaPool.Colorless);
                Assert.Equal(1, table.Carol.ManaPool.Green);
                Assert.Contains(frog.InstanceId, prompt.LegalActions!.CastableCardIds);
                castFrog = true;
                command = LiveTable.Cast(frog);
            }
            else command = new PassPriorityCommand();

            await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        Assert.True(frogPayment);
        CheckPosition(facade);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()))!;
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        CheckPosition(restored);

        void CheckPosition(GameFacade game)
        {
            var alice = game.Seats[0];
            Assert.Contains(alice.Zones.Battlefield.GetCards(), c => c.Name == "Psychic Frog");
            var borrowed = Assert.IsAssignableFrom<Permanent>(Assert.Single(alice.Zones.Battlefield.GetCards(), c => c.Name == "Dimir Signet"));
            Assert.Same(game.Seats[1], borrowed.Owner);
            Assert.Same(alice, borrowed.Controller);
            Assert.True(borrowed.IsTapped);
            Assert.True(alice.ManaPool.IsEmpty);
            Assert.Equal(ownerFloatsMana ? 1 : 0, game.Seats[1].ManaPool.Colorless);
            Assert.Equal(1, game.Seats[2].ManaPool.Green);
        }
    }
}
