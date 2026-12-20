using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Tap an untapped permanent you control" as a cost, in games with printed cards (<c>Majik-Gaming/majik#6325</c>):
/// CR 118.3, 302.6, 602.2b, 601.2g-h, 701.26a and 707.10.</summary>
public sealed partial class TapCostRulesInAGameTests
{
    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static ActivatedAbility Ability(Permanent source) => source.Abilities.OfType<ActivatedAbility>().Single();

    private static bool Offered(TestGame game, Player player, Permanent source) =>
        PriorityLegalActions.Build(game.Context(player), game.Services.Effects).ActivatableAbilities
            .Any(action => action.PermanentInstanceId == source.InstanceId);

    /// <summary>CR 302.6, 107.5: the restriction of a new creature is on its own {T} and {Q}, not on a cost that taps it.</summary>
    [Fact]
    public async Task ACreatureThatArrivedThisTurnIsTappedForTheCost()
    {
        using var game = new TestGame();
        var scotty = Put(game, game.Alice, "Scotty, Chief Engineer");
        var thopter = Put(game, game.Alice, "Ornithopter");
        var attacker = Put(game, game.Bob, "Grizzly Bears");
        thopter.HasSummoningSickness = true;

        (await game.ActivateAsync(game.Alice, Ability(scotty), attacker)).Should().BeTrue();
        thopter.IsTapped.Should().BeTrue();
        scotty.IsTapped.Should().BeFalse();
        await game.ResolveAsync();

        game.Services.Effects.HasRestriction(attacker, CombatRestriction.CannotBeBlocked).Should().BeTrue();
    }

    /// <summary>CR 601.2g-h: a permanent tapped for mana while paying is tapped already and pays no tap cost.</summary>
    [Fact]
    public async Task APermanentTappedForTheManaIsNotTappedForTheCostAsWell()
    {
        using var game = new TestGame();
        var oak = Put(game, game.Alice, "Black Oak of Odunos");
        var birds = Put(game, game.Alice, "Birds of Paradise");
        birds.ClearSummoningSickness();

        Offered(game, game.Alice, oak).Should().BeFalse("the only other creature is the only source of {B}");
        (await game.ActivateAsync(game.Alice, Ability(oak))).Should().BeFalse();
        birds.IsTapped.Should().BeFalse("a refused activation taps nothing");

        var swamp = Put(game, game.Alice, "Swamp");
        Offered(game, game.Alice, oak).Should().BeTrue();
        (await game.ActivateAsync(game.Alice, Ability(oak))).Should().BeTrue();
        swamp.IsTapped.Should().BeTrue("the Birds pay the tap, so the Swamp pays the mana");
        birds.IsTapped.Should().BeTrue();
        await game.ResolveAsync();
        oak.GetEffectiveToughness().Should().Be(6);
    }

    /// <summary>CR 601.2g-h: the same with a generic cost and the source's own {T}.</summary>
    [Fact]
    public async Task TheLastSourceOfManaCannotBeTheCreatureTapped()
    {
        using var game = new TestGame();
        var horn = Put(game, game.Alice, "Revelsong Horn");
        horn.ClearSummoningSickness();
        var elves = Put(game, game.Alice, "Llanowar Elves");
        elves.ClearSummoningSickness();

        Offered(game, game.Alice, horn).Should().BeFalse();
        (await game.ActivateAsync(game.Alice, Ability(horn), elves)).Should().BeFalse();
        elves.IsTapped.Should().BeFalse();
        horn.IsTapped.Should().BeFalse();
    }

    /// <summary>"Another" excludes the source; "an" does not (CR 602.2b).</summary>
    [Fact]
    public async Task TheSourcePaysItsOwnCostOnlyWhereTheCardAllowsIt()
    {
        using var game = new TestGame();
        var oak = Put(game, game.Alice, "Black Oak of Odunos");
        game.AddMana(game.Alice, "B");
        Offered(game, game.Alice, oak).Should().BeFalse("another creature is asked for");
        (await game.ActivateAsync(game.Alice, Ability(oak))).Should().BeFalse();
        oak.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(1, "no mana is spent when the activation is refused (CR 118.3)");
        game.Alice.EmptyManaPool();

        var myr = Put(game, game.Alice, "Lodestone Myr");
        var power = myr.GetEffectivePower();
        (await game.ActivateAsync(game.Alice, Ability(myr))).Should().BeTrue("the Myr is an untapped artifact you control");
        myr.IsTapped.Should().BeTrue();
        await game.ResolveAsync();
        myr.GetEffectivePower().Should().Be(power + 1);
        Offered(game, game.Alice, myr).Should().BeFalse("it is tapped now");
    }

    /// <summary>CR 118.3: two are two objects, and a payment that cannot be made whole is not made at all.</summary>
    [Fact]
    public async Task TwoPermanentsAreTwoObjectsAndAShortPaymentTapsNothing()
    {
        using var game = new TestGame();
        var ally = Put(game, game.Alice, "Root-Kin Ally");
        Offered(game, game.Alice, ally).Should().BeFalse("one creature is not two");
        (await game.ActivateAsync(game.Alice, Ability(ally))).Should().BeFalse();
        ally.IsTapped.Should().BeFalse();

        var bears = Put(game, game.Alice, "Grizzly Bears");
        Offered(game, game.Alice, ally).Should().BeTrue();
        (await game.ActivateAsync(game.Alice, Ability(ally))).Should().BeTrue();
        ally.IsTapped.Should().BeTrue();
        bears.IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task ASnowCostTakesOnlyASnowLand()
    {
        using var game = new TestGame();
        var giant = Put(game, game.Alice, "Karplusan Giant");
        var forest = Put(game, game.Alice, "Forest");
        Offered(game, game.Alice, giant).Should().BeFalse();

        var snow = Put(game, game.Alice, "Snow-Covered Forest");
        (await game.ActivateAsync(game.Alice, Ability(giant))).Should().BeTrue();
        snow.IsTapped.Should().BeTrue();
        forest.IsTapped.Should().BeFalse();
    }

    /// <summary>CR 108.3, 110.2: what you control and do not own pays, stays on the battlefield, and may change control with the
    /// ability on the stack without undoing anything (CR 113.7a).</summary>
    [Fact]
    public async Task AnotherPlayersCardUnderYourControlPaysAndStays()
    {
        using var game = new TestGame();
        var snap = Put(game, game.Alice, "Bramblesnap");
        var borrowed = ControlledNotOwned.Put(game, game.Bob, game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueChoice(_ => [borrowed]);

        (await game.ActivateAsync(game.Alice, Ability(snap))).Should().BeTrue();
        borrowed.IsTapped.Should().BeTrue();
        game.Services.Effects.Register(ControlEffects.Gain(borrowed, game.Bob));
        await game.ResolveAsync();

        borrowed.Zone.Should().Be(Majik.Core.Zones.ZoneType.Battlefield);
        borrowed.IsTapped.Should().BeTrue();
        snap.GetEffectivePower().Should().Be(2);
    }

    /// <summary>CR 707.10: a copy of the ability has no cost to pay.</summary>
    [Fact]
    public async Task ACopyOfTheAbilityTapsNothingMore()
    {
        using var game = new TestGame();
        var snap = Put(game, game.Alice, "Bramblesnap");
        var first = Put(game, game.Alice, "Grizzly Bears");
        var second = Put(game, game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueChoice(_ => [first]);

        (await game.ActivateAsync(game.Alice, Ability(snap))).Should().BeTrue();
        using (game.Game.EnterScope())
            OntoTheStack.CopyActivation(game.Services.Stack, (StackActivation)game.Services.Stack.Top!, game.Alice,
                game.Services.EventBus);
        await game.ResolveAsync();

        snap.GetEffectivePower().Should().Be(3, "the ability and its copy each give +1/+1");
        first.IsTapped.Should().BeTrue();
        second.IsTapped.Should().BeFalse();
    }

    /// <summary>The bot taps what costs it no attack first, then the weakest (<see cref="TapCostPolicy"/>).</summary>
    [Fact]
    public async Task TheBotPaysWithWhatItNeedsLeast()
    {
        using var game = new TestGame();
        var ally = Put(game, game.Alice, "Root-Kin Ally");
        var memnite = Put(game, game.Alice, "Memnite");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var giant = Put(game, game.Alice, "Hill Giant");
        ally.ClearSummoningSickness();
        memnite.ClearSummoningSickness();
        bears.ClearSummoningSickness();
        giant.HasSummoningSickness = true;
        game.SetAgent(game.Alice, new HeuristicBotAgent());

        (await game.ActivateAsync(game.Alice, Ability(ally))).Should().BeTrue();

        giant.IsTapped.Should().BeTrue("it cannot attack this turn anyway");
        memnite.IsTapped.Should().BeTrue("it is the weakest of the rest");
        bears.IsTapped.Should().BeFalse();
        ally.IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void PartialTapReadingsStillLackACompleteProof(int seats)
    {
        string[] names = ["Kumena, Tyrant of Orazca", "Shadow Stinger"];
        var refused = CardPlayability.RefusedIn(names, EmbeddedCardRepository.Shared, seats);
        refused.Select(c => c.Name).Should().BeEquivalentTo(names);
        refused.Should().OnlyContain(c => c.Summary == CardRecords.NotProvedSummary);
        foreach (var name in names) CardImplementation.NotProved(name).Should().NotBeNull();
    }

    [Fact]
    public async Task AnotherMerfolkExcludesKumenaButIncludesAChangeling()
    {
        using var game = new TestGame();
        var source = Put(game, game.Alice, "Kumena, Tyrant of Orazca");
        var other = Put(game, game.Bob, "Merfolk of the Pearl Trident");
        var ability = source.Abilities.OfType<ActivatedAbility>().Single(a => a.Costs.OfType<TapUntappedPermanentsCost>()
            .Any(c => c.Requirement.Count == 1));
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();
        var changeling = Put(game, game.Alice, "Mothdust Changeling");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        await game.ResolveAsync();
        source.IsTapped.Should().BeFalse();
        other.IsTapped.Should().BeFalse();
        changeling.IsTapped.Should().BeTrue();
        game.Services.Effects.HasRestriction(source, CombatRestriction.CannotBeBlocked).Should().BeTrue();
    }

    [Fact]
    public async Task AnArtifactCreaturePaysOnlyOneSlotAndTheSorceryWindowMatters()
    {
        using var game = new TestGame();
        var source = Put(game, game.Alice, "Goldfury Strider");
        game.SetTurn(game.Alice);
        Offered(game, game.Alice, source).Should().BeFalse();
        var other = Put(game, game.Alice, "Memnite");
        game.SetTurn(game.Bob);
        Offered(game, game.Alice, source).Should().BeFalse();
        game.SetTurn(game.Alice);
        (await game.ActivateAsync(game.Alice, Ability(source), other)).Should().BeTrue();
        source.IsTapped.Should().BeTrue();
        other.IsTapped.Should().BeTrue();
        await game.ResolveAsync();
        other.GetEffectivePower().Should().Be(3);
    }

    [Fact]
    public async Task ManaAbilitiesRemoveTheirPayersFromTheLaterTapPrompt()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Black Oak of Odunos", "Birds of Paradise", "Memnite", "Hill Giant"]),
            new Seat());
        using var facade = table.Facade;
        var oak = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Black Oak of Odunos");
        var birds = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Birds of Paradise");
        birds.ClearSummoningSickness();
        table.ManaAnswer = _ => new ChooseManaCommand([birds.InstanceId]);
        table.PreferNames.Add("Hill Giant");
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(oak.InstanceId, Ability(oak).Id)), maxTurns: 1);
        table.Problems.Should().BeEmpty();
        var prompt = table.Prompts.Single(p => p.ExpectedKinds.Contains(nameof(ChoiceCommand)));
        prompt.Candidates!.Select(c => c.Name).Should().BeEquivalentTo(["Memnite", "Hill Giant"]);
        table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.IsTapped)
            .Select(c => c.Name).Should().BeEquivalentTo(["Birds of Paradise", "Hill Giant"]);
    }

    [Fact]
    public async Task AnAnimatedHornNeedsItsOwnTapAndAnotherCreature()
    {
        using var game = new TestGame();
        var horn = Put(game, game.Alice, "Revelsong Horn");
        game.Services.Effects.Register(TypeEffects.AddType(horn, CardType.Creature));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(horn, 2, 2, untilEndOfTurn: false));
        game.AddMana(game.Alice, "1");
        horn.ClearSummoningSickness();
        Offered(game, game.Alice, horn).Should().BeFalse("the Horn is reserved for its own {T}");
        var other = Put(game, game.Alice, "Memnite");
        horn.HasSummoningSickness = true;
        Offered(game, game.Alice, horn).Should().BeFalse("CR 302.6 applies to its own {T}");
        horn.ClearSummoningSickness();
        other.HasSummoningSickness = true;
        (await game.ActivateAsync(game.Alice, Ability(horn), other)).Should().BeTrue();
        await game.ResolveAsync();
        horn.IsTapped.Should().BeTrue();
        other.IsTapped.Should().BeTrue();
        other.GetEffectivePower().Should().Be(2);
    }

    [Fact]
    public async Task FivePicksFromAHundredMixedTokensCountEachObjectOnce()
    {
        using var game = new TestGame();
        var source = Put(game, game.Alice, "Grizzly Bears");
        var tokens = new[] { "Memnite", "Hill Giant" }.SelectMany(name =>
            TokenFactory.CreateCopies(Put(game, game.Bob, name), game.Alice, 50, game.Services.Zones)).ToArray();
        var frame = Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(
            "Tap five untapped artifacts and/or creatures you control: This creature gets +1/+1 until end of turn.",
            EmbeddedCardRepository.Shared.GetByName(source.Name)!, out _)!;
        var activation = frame.Bind(source, game.Alice);
        source.AddAbility(activation);
        Permanent[] picks = [tokens[0], tokens[1], tokens[49], tokens[50], tokens[99]];
        game.Script(game.Alice).QueueChoice(options =>
        {
            options.Should().HaveCount(101).And.OnlyHaveUniqueItems();
            return picks;
        });
        (await game.ActivateAsync(game.Alice, activation)).Should().BeTrue();
        await game.ResolveAsync();
        tokens.Where(p => p.IsTapped).Should().BeEquivalentTo(picks);
        source.GetEffectivePower().Should().Be(3);
    }
}
