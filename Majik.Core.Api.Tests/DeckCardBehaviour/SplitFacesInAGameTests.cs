using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class SplitFacesInAGameTests
{
    private const string WearTear = "Wear // Tear";
    private const string Artifact = "Mind Stone";
    private const string Enchantment = "Glorious Anthem";

    [Theory]
    [InlineData(2, "split-left", 3)]
    [InlineData(2, "split-right", 2)]
    [InlineData(2, "fuse", 4)]
    [InlineData(4, "split-left", 3)]
    [InlineData(4, "split-right", 2)]
    [InlineData(4, "fuse", 4)]
    public async Task EachHandCastPaysThaliasTaxAndDestroysOnlyItsOwnTargets(int seats, string way, int mana)
    {
        var table = Table(seats, new Seat(Hand: [WearTear], Battlefield: ["Mountain", "Mountain", "Plains", "Plains"]),
            new Seat(Battlefield: [Artifact, Enchantment, "Thalia, Guardian of Thraben"]));
        using var game = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, WearTear);
        var artifact = table.In(table.Bob, ZoneType.Battlefield, Artifact);
        var enchantment = table.In(table.Bob, ZoneType.Battlefield, Enchantment);
        table.PreferTargets.AddRange([artifact.InstanceId, enchantment.InstanceId]);
        var receipts = new List<int>();
        game.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (e.Spell is Spell spell && spell.Card == card) receipts.Add(spell.ManaSpent.Total);
        });
        var sent = false;

        await table.RunAsync(p => CastOnce(p, card, way, ref sent));

        table.Problems.Should().BeEmpty();
        sent.Should().BeTrue();
        receipts.Should().Equal(mana);
        artifact.Zone.Should().Be(way == "split-right" ? ZoneType.Battlefield : ZoneType.Graveyard);
        enchantment.Zone.Should().Be(way == "split-left" ? ZoneType.Battlefield : ZoneType.Graveyard);
        AssertWhole(card, ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2, "Minor Misstep", ZoneType.Graveyard)]
    [InlineData(4, "Minor Misstep", ZoneType.Graveyard)]
    [InlineData(2, "Narset's Reversal", ZoneType.Hand)]
    [InlineData(4, "Narset's Reversal", ZoneType.Hand)]
    public async Task AnAnswerSeesOnlyTearAndThePhysicalCardBecomesWhole(int seats, string answer, ZoneType destination)
    {
        var table = Table(seats, new Seat(Hand: [WearTear], Battlefield: ["Plains"]),
            new Seat(Hand: [answer], Battlefield: ["Island", "Island", Artifact, Enchantment]));
        using var game = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, WearTear);
        var response = table.In(table.Bob, ZoneType.Hand, answer);
        var enchantment = table.In(table.Bob, ZoneType.Battlefield, Enchantment);
        table.PreferTargets.Add(enchantment.InstanceId);
        var copied = new List<(string[] Names, int ManaValue, ManaColor[] Colors)>();
        game.EventBus.Subscribe<SpellCopiedEvent>(e =>
        {
            var spell = Assert.IsType<Spell>(e.Spell);
            copied.Add((CardNames.Of(spell.Card).ToArray(), SpellManaValue.Of(spell), CardColors.GetColors(spell.Card).ToArray()));
        });
        var sent = false;
        var answered = false;

        await table.RunAsync(p => CastOnce(p, card, "split-right", ref sent),
            p => table.StackCount == 1 && card.Zone == ZoneType.Stack
                ? CastOnce(p, response, "normal", ref answered) : null);

        table.Problems.Should().BeEmpty();
        sent.Should().BeTrue();
        answered.Should().BeTrue();
        AssertWhole(card, destination);
        if (destination == ZoneType.Graveyard)
        {
            copied.Should().BeEmpty();
            enchantment.Zone.Should().Be(ZoneType.Battlefield);
        }
        else
        {
            var copy = Assert.Single(copied);
            copy.Names.Should().Equal("Tear");
            copy.ManaValue.Should().Be(1);
            copy.Colors.Should().Equal(ManaColor.White);
            enchantment.Zone.Should().Be(ZoneType.Graveyard);
        }
        table.In(table.Bob, ZoneType.Battlefield, Artifact).Should().NotBeNull();
    }

    [Fact]
    public async Task ForkKeepsItsOwnHalfReferencesWhenTheLiveCastIsCancelled()
    {
        var table = Table(4, new Seat(Hand: [WearTear], Battlefield: ["Mountain", "Mountain", "Plains"]),
            new Seat(Battlefield: [Artifact, Enchantment]));
        using var game = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, WearTear);
        var left = SplitCards.HalfReference(card, SplitCardCast.Half.Left);
        var agent = new ScriptedAgent { PlainAnswers = true };
        var fork = SandboxGame.From(game.Seats, new GameRandom(1), _ => agent,
            liveStack: game.LiveStack, cardRepo: EmbeddedCardRepository.Shared);
        var forkCard = fork.State.CardMap[card.InstanceId];
        var forkLeft = SplitCards.HalfReference(forkCard, SplitCardCast.Half.Left);
        fork.State.IsComplete.Should().BeTrue();
        forkLeft.Should().NotBeSameAs(left);
        SplitCards.For(forkCard).Should().BeSameAs(SplitCards.For(card));
        Assert.True(SplitCards.TryGetHalf(forkLeft, out var forkWhole, out var half));
        Assert.Same(forkCard, forkWhole);
        Assert.Equal(SplitCardCast.Half.Left, half);

        var artifact = table.In(table.Bob, ZoneType.Battlefield, Artifact);
        var forkAlice = fork.State.PlayerFor(table.Alice);
        agent.QueueTargets([fork.State.CardMap[artifact.InstanceId]]);
        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(forkAlice, 1, StepStateType.PreCombatMain);
            (await fork.Driver.ActAsync(forkAlice, new PriorityAction.CastSpell(forkCard, []))).Should().BeTrue();
        }
        forkCard.Zone.Should().Be(ZoneType.Stack);
        CardNames.Of(forkCard).Should().Equal("Wear");
        AssertWhole(card, ZoneType.Hand);
        var sent = false;
        var cancelled = false;
        Task? concession = null;
        table.CancelPrompt = p =>
        {
            if (concession is not null || !p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) return false;
            concession = game.ConcedeAsync(game.Seats[3].Id);
            return true;
        };
        table.CancelAt = p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) && (cancelled = true);

        await table.RunAsync(p => CastOnce(p, card, "split-right", ref sent));
        Assert.NotNull(concession);
        await concession.WaitAsync(Majik.TestSupport.HangGuard.Bound);
        game.Seats[3].HasLost.Should().BeTrue();

        table.Problems.Should().BeEmpty();
        sent.Should().BeTrue();
        cancelled.Should().BeTrue();
        AssertWhole(card, ZoneType.Hand);
        forkCard.Zone.Should().Be(ZoneType.Stack);
        CardNames.Of(forkCard).Should().Equal("Wear");
        SplitCards.HalfReference(card, SplitCardCast.Half.Left).Should().BeSameAs(left);
        SplitCards.HalfReference(forkCard, SplitCardCast.Half.Left).Should().BeSameAs(forkLeft);
    }


    [Fact]
    public async Task ANameSearchFindsTheWholeCardByItsRightName()
    {
        const string brainName = "The Stone Brain";
        var table = Table(4, new Seat(Battlefield: [brainName, "Wastes", "Wastes"]),
            new Seat(Hand: [WearTear], Graveyard: [WearTear], Library: [WearTear]));
        using var game = table.Facade;
        var brain = table.In(table.Alice, ZoneType.Battlefield, brainName);
        var cards = new[] { ZoneType.Hand, ZoneType.Graveyard, ZoneType.Library }
            .Select(zone => table.In(table.Bob, zone, WearTear)).ToArray();
        table.PreferNames.Add("Tear");
        table.PreferTargets.Add(table.Bob.Id);

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(brain.InstanceId, ((Permanent)brain).EffectiveAbilities.OfType<IActivatedAbility>().Single().Id)));

        table.Problems.Should().BeEmpty();
        brain.Zone.Should().Be(ZoneType.Exile);
        table.Bob.Zones.Exile.GetCards().Should().BeEquivalentTo(cards);
        foreach (var card in cards) AssertWhole(card, ZoneType.Exile);
    }

    private static void AssertWhole(ICard card, ZoneType zone)
    {
        card.Zone.Should().Be(zone);
        CardNames.Of(card).Should().Equal("Wear", "Tear");
        ((Card)card).ManaCostValue.TotalValue.Should().Be(3);
        CardColors.GetColors(card).Should().BeEquivalentTo(new[] { ManaColor.Red, ManaColor.White });
    }

    private static LiveTable Table(int seats, Seat alice, Seat bob) =>
        seats == 4 ? LiveTable.Create(alice, bob, new Seat(), new Seat()) : LiveTable.Create(alice, bob);

    private static GameCommand? CastOnce(PromptDto prompt, ICard card, string id, ref bool sent)
    {
        if (sent || prompt.LegalActions?.CastOptions?.FirstOrDefault(o => o.CardInstanceId == card.InstanceId && o.Id == id) is not { } option)
            return null;
        sent = true;
        return new CastSpellCommand(card.InstanceId, [], null, null, option.Id);
    }
}
