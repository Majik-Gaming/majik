using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Spells;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class ChosenTypeManaInAGameTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task OldManaStillPaysForTheOriginalType(bool returns, bool fourSeats)
    {
        using var game = new TestGame(carol: fourSeats ? new() : null, dave: fourSeats ? new() : null);
        var alice = game.Alice;
        Choose("Elf");
        var land = await game.EnterAsync(alice, "Cavern of Souls");
        var elf = game.Place(alice, "Llanowar Elves", ZoneType.Hand);
        var cat = game.Place(alice, "Wild Nacatl", ZoneType.Hand);
        var bounce = game.Place(alice, "Boomerang", ZoneType.Hand);
        var oldObject = land.Ref;
        CreatureTypes.ChosenFor(land).Should().Be("Elf");
        await Float("G");
        game.AddMana(alice, "UU");
        (await game.CastAsync(alice, bounce, land)).Should().BeTrue();
        await game.ResolveAsync();
        land.Zone.Should().Be(ZoneType.Hand);

        if (returns)
        {
            Choose("Cat");
            (await game.ActAsync(alice, new PriorityAction.PlayLand(land))).Should().BeTrue();
            land.Ref.Should().NotBe(oldObject);
            CreatureTypes.ChosenFor(land).Should().Be("Cat");
            await Float("R");
        }

        alice.ManaPool.Units.Should().ContainSingle(u => u.Source == oldObject);
        var actions = PriorityLegalActions.Build(game.Context(alice), game.Services.Effects);
        actions.CastableCardIds.Should().Contain(elf.InstanceId).And.NotContain(cat.InstanceId);
        if (returns && !fourSeats)
        {
            await BothBotsCanPayForTheElf(game, alice, elf, oldObject);
            await CheckFork(game, alice, cat, elf);
        }
        (await game.CastAsync(alice, cat)).Should().BeFalse();
        (await game.CastAsync(alice, elf)).Should().BeTrue();
        game.Services.Stack.GetAll().OfType<ISpell>().Single().CannotBeCountered.Should().BeTrue();
        await game.ResolveAsync();
        elf.Zone.Should().Be(ZoneType.Battlefield);
        cat.Zone.Should().Be(ZoneType.Hand);
        alice.ManaPool.Units.Should().NotContain(u => u.Source == oldObject);
        if (returns)
        {
            var fresh = alice.ManaPool.Units.Should().ContainSingle().Which;
            fresh.Source.Should().Be(land.Ref);
            fresh.CanSpendOn(ManaSpendContext.ForProspectiveCast(cat, alice)).Should().BeTrue();
            fresh.CanSpendOn(ManaSpendContext.ForProspectiveCast(elf, alice)).Should().BeFalse();
        }

        void Choose(string name) => ChooseType(game, alice, name);
        Task Float(string color) => FloatMana(game, alice, land, color);
    }

    [Fact]
    public async Task BothReplacementUnitsKeepTheTypeAndOnlyTheirSpellsGetTheRider()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var alice = game.Alice;
        ChooseType(game, alice, "Elf");
        var land = await game.EnterAsync(alice, "Cavern of Souls");
        game.Services.Replacements.Register(new LambdaReplacement<ManaAddition>((intent, _) =>
            ReferenceEquals(intent.Source, land), (intent, _) => intent with { Mana = ManaCost.Parse("GG") }, oneShot: true));
        var bounce = game.Place(alice, "Boomerang", ZoneType.Hand);
        var elf = game.Place(alice, "Llanowar Elves", ZoneType.Hand);
        var otherElf = game.Place(alice, "Elvish Visionary", ZoneType.Hand);
        var cat = game.Place(alice, "Wild Nacatl", ZoneType.Hand);
        var wastes = game.Place(alice, "Wastes");
        await FloatMana(game, alice, land, "G");
        game.AddMana(alice, "UU");
        (await game.CastAsync(alice, bounce, land)).Should().BeTrue();
        await game.ResolveAsync();

        alice.ManaPool.Units.Should().HaveCount(2);
        (await game.CastAsync(alice, cat)).Should().BeFalse();
        await CastAndCheckRider(elf, true);
        var colorless = wastes.Abilities.OfType<ManaAbility>().Single();
        (await game.ActAsync(alice, new PriorityAction.ActivateManaAbility(wastes, colorless))).Should().BeTrue();
        await CastAndCheckRider(otherElf, true);
        alice.ManaPool.Units.Should().BeEmpty();
        game.AddMana(alice, "G");
        await CastAndCheckRider(cat, false);

        async Task CastAndCheckRider(ICard card, bool uncounterable)
        {
            (await game.CastAsync(alice, card)).Should().BeTrue();
            game.Services.Stack.GetAll().OfType<ISpell>().Single().CannotBeCountered.Should().Be(uncounterable);
            await game.ResolveAsync();
        }
    }

    [Fact]
    public async Task TheAbilityClauseAlsoKeepsItsOriginalType()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var alice = game.Alice;
        ChooseType(game, alice, "Elf");
        var land = await game.EnterAsync(alice, "Secluded Courtyard");
        var elf = game.Place(alice, "Elvish Aberration", ZoneType.Hand);
        var golem = game.Place(alice, "Hollow One", ZoneType.Hand);
        var bounce = game.Place(alice, "Boomerang", ZoneType.Hand);
        await FloatMana(game, alice, land, "G");
        game.AddMana(alice, "1UU");
        (await game.CastAsync(alice, bounce, land)).Should().BeTrue();
        await game.ResolveAsync();

        (await game.ActivateAsync(alice, Cycling(golem))).Should().BeFalse();
        (await game.ActivateAsync(alice, Cycling(elf))).Should().BeTrue();
        await game.ResolveAsync();
        golem.Zone.Should().Be(ZoneType.Hand);
        elf.Zone.Should().Be(ZoneType.Graveyard);
        alice.ManaPool.Units.Should().BeEmpty();

        static IActivatedAbility Cycling(ICard card) => card.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);
    }

    [Fact]
    public async Task ManaProducedAfterSacrificingTheSourceUsesItsLastChoice()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        ChooseType(game, alice, "Elf");
        var land = (Permanent)await game.EnterAsync(alice, "Cavern of Souls");
        var source = land.Ref;
        var restriction = land.Abilities.OfType<ManaAbility>().First(a => a.SpendRestriction is not null).SpendRestriction!;
        var sacrifice = new ManaAbility(land, alice, ManaCost.Parse("G"), canActivateCheck: null,
            ManaAbilityCosts.Pays(Primitives.Costs.SacrificeSelf(land))) { CostSacrificesOnlyItsSource = true };
        sacrifice.RestrictSpending(restriction);
        land.AddAbility(sacrifice);
        var elf = game.Place(alice, "Llanowar Elves", ZoneType.Hand);
        var cat = game.Place(alice, "Wild Nacatl", ZoneType.Hand);

        (await game.ActAsync(alice, new PriorityAction.ActivateManaAbility(land, sacrifice))).Should().BeTrue();
        land.Zone.Should().Be(ZoneType.Graveyard);
        alice.ManaPool.Units.Should().ContainSingle().Which.Source.Should().Be(source);
        (await game.CastAsync(alice, cat)).Should().BeFalse();
        (await game.CastAsync(alice, elf)).Should().BeTrue();
    }

    [Fact]
    public async Task AReplayRebuildsBothChoicesAndTheManaAlreadyInThePool()
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Cavern of Souls", "Boomerang", "Llanowar Elves", "Wild Nacatl"],
                Battlefield: ["Island", "Island", "Exploration"]), new Seat());
        var table = Position();
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var land = table.In(table.Alice, ZoneType.Hand, "Cavern of Souls");
        var bounce = table.In(table.Alice, ZoneType.Hand, "Boomerang");
        var elf = table.In(table.Alice, ZoneType.Hand, "Llanowar Elves");
        table.PreferTargets.Add(land.InstanceId);
        table.PreferNames.Add("Elf");
        GameSnapshot? saved = null;
        await table.RunAsync(table.InMain(
            () => new PlayLandCommand(land.InstanceId),
            () => new ActivateManaAbilityCommand(land.InstanceId, "G"),
            () => LiveTable.Cast(bounce),
            () =>
            {
                table.PreferNames.Clear();
                table.PreferNames.Add("Cat");
                return new PlayLandCommand(land.InstanceId);
            },
            () => new ActivateManaAbilityCommand(land.InstanceId, "R"),
            () => { saved = facade.SaveSnapshot(); return LiveTable.Cast(elf); }));
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        elf.Zone.Should().Be(ZoneType.Battlefield);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var alice = restored.Alice;
        var returned = alice.Zones.Battlefield.CardsView.Single(card => card.Name == land.Name);
        CreatureTypes.ChosenFor(returned).Should().Be("Cat");
        var replayedElf = alice.Zones.Hand.CardsView.Single(card => card.Name == elf.Name);
        var replayedCat = alice.Zones.Hand.CardsView.Single(card => card.Name == "Wild Nacatl");
        var oldMana = alice.ManaPool.Units.Single(unit => unit.Color == ManaColor.Green);
        oldMana.CanSpendOn(ManaSpendContext.ForProspectiveCast(replayedElf, alice)).Should().BeTrue();
        oldMana.CanSpendOn(ManaSpendContext.ForProspectiveCast(replayedCat, alice)).Should().BeFalse();
    }

    [Fact]
    public void AnOrdinaryRestrictionNeedsNoAllocationToAttachOrCheck()
    {
        var restriction = PrintedSpendRestriction.Parse("Spend this mana only to activate an ability.", new Land("Mana source"))!.Restriction;
        var spend = ManaSpendContext.ForAbilityCost(null);
        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 100; i++)
            {
                var attached = restriction.ForProduction(default, null, null);
                if (!ReferenceEquals(restriction, attached) || !spend.Permits(attached))
                    throw new InvalidOperationException("Ordinary mana reuses its restriction and still pays for the ability.");
            }
        }).AtMost(0);
    }

    private static void ChooseType(TestGame game, Player player, string name) =>
        game.Script(player).QueueChoice(options => [options.OfType<CreatureTypeOption>().Single(option => option.Name == name)]);

    private static async Task FloatMana(TestGame game, Player player, ICard source, string color)
    {
        var ability = source.Abilities.OfType<ManaAbility>().Single(a =>
            a.SpendRestriction is not null && a.ManaGenerated.ToString() == color);
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(source, ability))).Should().BeTrue();
    }

    private static async Task BothBotsCanPayForTheElf(TestGame game, Player player, ICard elf, ObjectRef oldObject)
    {
        foreach (var bot in new IPlayerAgent[] { new HeuristicBotAgent(), Majik.Bot.BotSeat.Create(player, "Default", 1) })
        {
            var request = TestPayments.Request(player, "G", elf);
            var answer = await bot.ChoosePaymentAsync(game.Context(player), request);
            request.Check(answer).Should().BeNull($"{bot.GetType().Name} can use the original Elf mana");
            var plan = answer.Plan ?? request.Proposal!;
            plan.Assignments.Should().ContainSingle().Which.Unit.Source.Should().Be(oldObject);
        }
    }

    private static async Task CheckFork(TestGame game, Player live, ICard cat, ICard elf)
    {
        var fork = SandboxGame.From(game.Players, new GameRandom(7),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        using var scope = fork.Driver.Open();
        var player = fork.State.Players.Single(seat => seat.Id == live.Id);
        fork.Driver.SetPosition(player, 1, StepStateType.PreCombatMain);
        (await fork.Driver.ActAsync(player, new PriorityAction.CastSpell(fork.State.CardMap[cat.InstanceId], [])))
            .Should().BeFalse();
        (await fork.Driver.ActAsync(player, new PriorityAction.CastSpell(fork.State.CardMap[elf.InstanceId], [])))
            .Should().BeTrue();
        fork.Game.Services.Stack.GetAll().OfType<ISpell>().Single().CannotBeCountered.Should().BeTrue();
    }
}
