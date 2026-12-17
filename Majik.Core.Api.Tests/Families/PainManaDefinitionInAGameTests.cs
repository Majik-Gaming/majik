using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class PainManaDefinitionInAGameTests
{
    private const string SaltFlats = "Salt Flats";

    private static readonly string[] Cohort = ["Caldera Lake", "Pine Barrens", SaltFlats, "Scabland", "Skyshroud Forest"];

    private static Task<bool> Activate(TestGame game, Player player, Permanent land, string color) =>
        game.ActAsync(player, new PriorityAction.ActivateManaAbility(land,
            land.EffectiveAbilities.OfType<ManaAbility>().Single(a => a.ManaGenerated == ManaCost.Parse(color))));

    [Fact]
    public void TheFiveLands_AreAdmittedAtTwoAndThreeSeats()
    {
        foreach (var seats in new[] { 2, 3 })
            CardPlayability.RefusedIn(Cohort, EmbeddedCardRepository.Shared, seats: seats).Should().BeEmpty();

        using var game = new TestGame(carol: new(), playersGame: true);
        foreach (var name in Cohort)
            game.Place(game.Carol, name).Definition.Should().NotBeNull(name);
    }

    [Theory]
    [InlineData("Caldera Lake", "U", "R")]
    [InlineData("Pine Barrens", "B", "G")]
    [InlineData(SaltFlats, "W", "B")]
    [InlineData("Scabland", "R", "W")]
    [InlineData("Skyshroud Forest", "G", "U")]
    public async Task EachLand_EntersTappedAndKeepsItsThreeModesInPrintedOrder(string name, string first, string second)
    {
        using var game = new TestGame(carol: new());
        var land = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        var hits = game.Record<DamageDealtEvent>();

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land))).Should().BeTrue();
        land.IsTapped.Should().BeTrue("the land enters tapped (CR 614.1c)");
        land.EffectiveAbilities.OfType<ManaAbility>().Select(a => a.ManaGenerated.ToBraceString())
            .Should().Equal("{C}", "{" + first + "}", "{" + second + "}");
        (await Activate(game, game.Alice, land, first)).Should().BeFalse();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();

        Fx.Untap(land);
        (await Activate(game, game.Alice, land, "C")).Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("C")));
        hits.Should().BeEmpty("colorless mana is painless");
        (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal).Should().Be((20, 20, 20));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task AtOneLife_TheColoredModeIsLegal_AndItsDamageCanBePrevented(bool prevent, int life)
    {
        using var game = new TestGame(alice: new(Life: 1));
        var land = (Permanent)game.Place(game.Alice, SaltFlats);
        var hits = game.Record<DamageDealtEvent>();
        if (prevent) game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));

        (await Activate(game, game.Alice, land, "B")).Should().BeTrue();

        land.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("B")));
        game.Alice.LifeTotal.Should().Be(life);
        hits.Should().HaveCount(prevent ? 0 : 1);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task AStolenCopy_IsTheDamageSource_AndItsControllerGetsLifelink()
    {
        using var game = new TestGame(carol: new());
        var original = (Permanent)game.Place(game.Alice, SaltFlats);
        game.Script(game.Alice).QueueFromPile(original);
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Vesuva");
        copy.IsTapped.Should().BeTrue();
        Fx.Untap(copy);
        game.Services.Effects.Register(ControlEffects.Gain(copy, game.Carol));
        EffectDef.GrantKeywords.GrantTo(copy, "lifelink");
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.TargetPlayer, game.Carol),
            (intent, _) => intent with { TargetPlayer = game.Bob }));
        var hits = game.Record<DamageDealtEvent>();
        game.SetTurn(game.Carol);

        (await Activate(game, game.Alice, copy, "W")).Should().BeFalse();
        (await Activate(game, game.Carol, copy, "W")).Should().BeTrue();

        var hit = hits.Should().ContainSingle().Subject;
        hit.SourceCard.Should().BeSameAs(copy);
        hit.TargetPlayer.Should().BeSameAs(game.Bob);
        hit.Amount.Should().Be(1);
        (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal).Should().Be((20, 19, 21));
        game.Carol.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("W")));
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        original.IsTapped.Should().BeFalse();

        var departure = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        await departure.WaitAsync(HangGuard.Bound);
        copy.Controller.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public async Task AfterBlink_ForksCanPickDifferentModesWithoutChangingTheirParents()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, SaltFlats);
        var before = land.Ref;
        (await Activate(game, game.Alice, land, "C")).Should().BeTrue();
        game.Leave(land, ZoneType.Exile);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(land, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        land.Ref.Should().NotBe(before);
        land.IsTapped.Should().BeTrue("the new object still enters tapped");
        Fx.Untap(land);

        static SandboxGame Fork(Majik.Core.Game.Game parent, int seed) =>
            SandboxGame.From(parent.Players, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                parent.Services.Stack, parent.Services.TurnState, EmbeddedCardRepository.Shared);

        var first = Fork(game.Game, 1);
        var second = Fork(first.Game, 2);
        var firstLand = (Permanent)first.State.CardMap[land.InstanceId];
        var secondLand = (Permanent)second.State.CardMap[firstLand.InstanceId];
        using (second.Game.EnterScope())
            secondLand.EffectiveAbilities.OfType<ManaAbility>().Single(a => a.ManaGenerated == ManaCost.Parse("B")).Activate();
        firstLand.IsTapped.Should().BeFalse();
        firstLand.Controller!.LifeTotal.Should().Be(20);

        using (first.Game.EnterScope())
            firstLand.EffectiveAbilities.OfType<ManaAbility>().Single(a => a.ManaGenerated == ManaCost.Parse("C")).Activate();
        firstLand.IsTapped.Should().BeTrue();
        firstLand.Controller!.LifeTotal.Should().Be(20);
        secondLand.IsTapped.Should().BeTrue();
        secondLand.Controller!.LifeTotal.Should().Be(19);
        land.IsTapped.Should().BeFalse();
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CastingWithTheLand_OnlyTapsAndDealsDamageAfterCommit_AndReplays(bool cancel)
    {
        static LiveTable Position() => LiveTable.Create(new(Battlefield: [SaltFlats], Hand: ["Savannah Lions"]), new());
        var table = Position();
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var land = (Permanent)table.In(table.Alice, ZoneType.Battlefield, SaltFlats);
        var lions = table.In(table.Alice, ZoneType.Hand, "Savannah Lions");
        var hits = new List<DamageDealtEvent>();
        facade.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
        var asks = 0;
        table.ManaAnswer = _ =>
        {
            asks++;
            hits.Should().BeEmpty();
            land.IsTapped.Should().BeFalse();
            return cancel ? new CancelCastCommand() : new ChooseManaCommand([land.InstanceId]);
        };
        GameSnapshot? saved = null;
        var checkedResult = false;

        await table.RunAsync(table.InMain(() => LiveTable.Cast(lions), () =>
        {
            checkedResult = true;
            lions.Zone.Should().Be(cancel ? ZoneType.Hand : ZoneType.Battlefield);
            land.IsTapped.Should().Be(!cancel);
            hits.Should().HaveCount(cancel ? 0 : 1);
            table.Alice.LifeTotal.Should().Be(cancel ? 20 : 19);
            table.Alice.ManaPool.IsEmpty.Should().BeTrue();
            if (!cancel) saved = facade.SaveSnapshot();
            return null;
        }));

        table.Problems.Should().BeEmpty();
        asks.Should().Be(1);
        checkedResult.Should().BeTrue();
        if (cancel) return;

        saved.Should().NotBeNull();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var alice = replay.GetState().Players[0];
        alice.Life.Should().Be(19);
        alice.Battlefield.Cards.Single(c => c.Name == SaltFlats).Tapped.Should().BeTrue();
        alice.Battlefield.Cards.Select(c => c.Name).Should().Contain("Savannah Lions");
        replay.LiveStack.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(false, 0, 0)]
    [InlineData(false, 1, 1)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 1, 1)]
    public async Task ManaDamage_WaitsForTheAffectedPlayerToOrderPreventionAndDoubling(bool casting, int choice, int amount)
    {
        var table = LiveTable.Create(new(Battlefield: [SaltFlats], Hand: ["Savannah Lions"]), new(Battlefield: ["Furnace of Rath"]));
        using var facade = table.Facade;
        var land = table.In(table.Alice, ZoneType.Battlefield, SaltFlats);
        var lions = table.In(table.Alice, ZoneType.Hand, "Savannah Lions");
        table.ManaAnswer = _ => new ChooseManaCommand([land.InstanceId]);
        var shield = new PreventNextNDamageToAnyTargetShield(1);
        facade.Replacements.Register(shield);
        var hits = new List<DamageDealtEvent>();
        facade.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
        var orders = 0;
        table.Observe = prompt =>
        {
            if (prompt.ModeOptions?.Count != 2) return;
            orders++;
            prompt.PlayerId.Should().Be(table.Alice.Id);
            hits.Should().BeEmpty();
            table.Alice.LifeTotal.Should().Be(20);
            shield.RemainingPool.Should().Be(1);
        };
        table.ModeAnswer = choice;

        await table.RunAsync(table.InMain(
            () => casting ? LiveTable.Cast(lions) : new ActivateManaAbilityCommand(land.InstanceId, "W"),
            () =>
            {
                table.Alice.ManaPool.Counts.Should().Be(casting ? default : ManaCounts.Of(ManaCost.Parse("W")));
                lions.Zone.Should().Be(casting ? ZoneType.Battlefield : ZoneType.Hand);
                return null;
            }));

        table.Problems.Should().BeEmpty();
        orders.Should().Be(1);
        shield.RemainingPool.Should().Be(0);
        hits.Select(hit => hit.Amount).Should().Equal(amount == 0 ? [] : [amount]);
        table.Alice.LifeTotal.Should().Be(20 - amount);
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#6499")]
    public async Task ConcedingAtTheDamageChoice_ReturnsTheBorrowedLandAndRemovesTheDepartingPlayersSpell()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Savannah Lions"]),
            new Seat(Battlefield: [SaltFlats, "Furnace of Rath"]), new Seat());
        using var facade = table.Facade;
        var land = (Permanent)table.In(table.Bob, ZoneType.Battlefield, SaltFlats);
        var lions = (Card)table.In(table.Alice, ZoneType.Hand, "Savannah Lions");
        facade.Game.Services.Effects.Register(ControlEffects.Gain(land, table.Alice));
        facade.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));
        table.ManaAnswer = _ => new ChooseManaCommand([land.InstanceId]);
        Task? departure = null;
        table.Observe = prompt =>
        {
            if (prompt.PlayerId == table.Alice.Id && prompt.ModeOptions?.Count == 2)
                departure ??= facade.ConcedeAsync(table.Alice.Id);
        };
        table.CancelPrompt = prompt => departure is not null && prompt.PlayerId == table.Alice.Id;

        await table.RunAsync(table.InMain(() => LiveTable.Cast(lions)));

        table.Problems.Should().BeEmpty();
        departure.Should().NotBeNull();
        await departure!.WaitAsync(HangGuard.Bound);
        table.Alice.HasLost.Should().BeTrue();
        facade.RemoteAgentOf(table.Alice.Id).HasPending.Should().BeFalse();
        lions.HasLeftTheGame.Should().BeTrue();
        facade.LiveStack.IsEmpty.Should().BeTrue();
        land.Zone.Should().Be(ZoneType.Battlefield);
        land.Controller.Should().BeSameAs(table.Bob);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    public async Task ManyLands_InstallThreeModesEach_AndActivateWithoutUsingTheStack(int count)
    {
        using var game = new TestGame(alice: new(Life: count + 1));
        var lands = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Alice, SaltFlats)).ToArray();
        var hits = game.Record<DamageDealtEvent>();
        lands.Sum(land => land.Abilities.OfType<ManaAbility>().Count()).Should().Be(3 * count);

        foreach (var land in lands)
            (await Activate(game, game.Alice, land, "W")).Should().BeTrue();

        game.Alice.ManaPool.Total.Should().Be(count);
        hits.Select(hit => hit.SourceCard).Should().Equal(lands);
        game.Alice.LifeTotal.Should().Be(1);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }
}
