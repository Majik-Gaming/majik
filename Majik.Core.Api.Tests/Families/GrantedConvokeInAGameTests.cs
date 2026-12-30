using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("how a granted convoke pays the total after each card's own cost, which playing its lines does not show")]
public sealed class GrantedConvokeInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates("Chief Engineer", 1)]
    public async Task ChiefEngineerGrantsConvokeToItsControllersArtifactSpells(bool borrowed)
    {
        using var game = new TestGame();
        var chief = (Permanent)await game.EnterAsync(borrowed ? game.Bob : game.Alice, "Chief Engineer");
        if (borrowed) game.Services.Effects.Register(ControlEffects.Gain(chief, game.Alice));
        var artifact = game.Place(game.Alice, "Bonesplitter", ZoneType.Hand);
        var creature = game.Place(game.Alice, "Savannah Lions", ZoneType.Hand);
        var opponentsArtifact = game.Place(game.Bob, "Bonesplitter", ZoneType.Hand);
        var opponentsCreature = (Permanent)game.Place(game.Bob, "Savannah Lions");

        (await game.CastAsync(game.Alice, creature)).Should().BeFalse("the grant applies to artifact spells");
        game.SetTurn(game.Bob);
        (await game.CastAsync(game.Bob, opponentsArtifact)).Should().BeFalse("the grant follows Chief Engineer's controller");
        opponentsCreature.IsTapped.Should().BeFalse();

        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueChoice(options =>
        {
            options.Should().ContainSingle().Which.Should().BeSameAs(chief);
            return [chief];
        });
        (await game.CastAsync(game.Alice, artifact)).Should().BeTrue("CR 611.3a, 613.1f, 702.51a");
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        chief.IsTapped.Should().BeTrue();
        await game.ResolveAsync();
        artifact.Zone.Should().Be(ZoneType.Battlefield);

        var spare = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = game.Place(game.Alice, "Bonesplitter", ZoneType.Hand);
        ScenarioKit.Leave(game, chief, ZoneType.Exile);
        (await game.CastAsync(game.Alice, second)).Should().BeFalse("the static grant ends when its source leaves");
        spare.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task LosingTheGrantDuringManaProductionPreventsTheChosenTap()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Etherium Sculptor"], Battlefield: ["Chief Engineer", "Memnite"]), new Seat());
        using var facade = table.Facade;
        var chief = table.In(table.Alice, ZoneType.Battlefield, "Chief Engineer");
        var payer = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Memnite");
        var spell = table.In(table.Alice, ZoneType.Hand, "Etherium Sculptor");
        var blue = ManaCost.Parse("{U}");
        var source = new Artifact("Mana source that removes the grant", "{0}");
        source.ChangeOwner(table.Alice);
        source.AddAbility(new ManaAbility(source, table.Alice, () =>
        {
            facade.Zones.MoveCard(chief, ZoneType.Battlefield, ZoneType.Exile);
            return blue;
        }, printedManaGenerated: blue));
        table.PlaceBuilt(table.Alice, source);
        table.ChoiceAnswer = prompt => prompt.Label?.StartsWith("Convoke:", StringComparison.Ordinal) == true
            ? new ChoiceCommand(prompt.ChoiceView!.Kind, [payer.InstanceId])
            : null;
        table.ManaAnswer = _ => new ChooseManaCommand([source.InstanceId]);
        var reversals = new List<CastReversedEvent>();
        facade.EventBus.Subscribe<CastReversedEvent>(reversals.Add);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        reversals.Should().ContainSingle().Which.Reason.Should().Contain("lost convoke before payment");
        spell.Zone.Should().Be(ZoneType.Hand);
        payer.IsTapped.Should().BeFalse();
    }

    /// <summary>CR 601.2f, 702.51b: convoke pays the total, after the spell's own alternative cost,
    /// kicker, X and other keywords have made it what it is. No mana in any of them.</summary>
    [Theory]
    [InlineData("Fieldmist Borderpost", "Alternative", new[] { "Island" }, 1, 0)]
    [InlineData("Lesser Masticore", "Normal", new[] { "Memnite" }, 2, 0)]
    [InlineData("Skyclave Relic", "Kicked", new[] { "Memnite", "Memnite", "Memnite", "Memnite", "Memnite" }, 6, 0)]
    [InlineData("Walking Ballista", "Normal", new[] { "Memnite" }, 2, 0)]
    [InlineData("Barricade Breaker", "Normal", new[] { "Memnite", "Memnite", "Memnite", "Sol Ring", "Sol Ring", "Sol Ring" }, 1, 6)]
    public async Task TheGrantPaysTheTotalOfASpellWithItsOwnCosts(
        string name, string kind, string[] board, int convoked, int improvised)
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Alice, "Chief Engineer");
        foreach (var permanent in board) game.Place(game.Alice, permanent);
        var other = game.Place(game.Alice, "Shock", ZoneType.Hand);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        KeywordLines.Offer(game, game.Alice).CastOptions.Should().Contain(o => o.CardInstanceId == spell.InstanceId && o.Kind == kind);
        CastOption way;
        using (game.Game.EnterScope())
            way = CastOptions.Candidates(game.Alice, game.Context()).Single(o => ReferenceEquals(o.Card, spell) && o.Kind == kind);
        var agent = new TapsEverything();
        game.SetAgent(game.Alice, agent);

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(
            spell, [], AlternativeCost: way.Alternative, AdditionalCosts: way.Additional))).Should().BeTrue();

        spell.Zone.Should().Be(ZoneType.Stack);
        agent.Paid.GetValueOrDefault("Convoke").Should().Be(convoked);
        agent.Paid.GetValueOrDefault("Improvise").Should().Be(improvised);
        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => p.IsTapped).Should().Be(convoked + improvised);
        if (name == "Lesser Masticore") other.Zone.Should().Be(ZoneType.Graveyard, "its discard is paid too (CR 601.2h)");
        if (name == "Fieldmist Borderpost") game.Alice.Zones.Hand.GetCards().Should().Contain(c => c.Name == "Island");
    }

    [Fact]
    public async Task ACostNamedUpFrontReadsTheGrant()
    {
        using var game = new TestGame();
        var chief = (Permanent)await game.EnterAsync(game.Alice, "Chief Engineer");
        var spell = game.Place(game.Alice, "Bonesplitter", ZoneType.Hand);

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(
            spell, [], AdditionalCosts: [new ConvokeAdditionalCost(spell, [chief])]))).Should().BeTrue();

        chief.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 601.2h, 702.51a: Memnite and the two black mana of Phyrexian Tower are {3}, but the
    /// Tower can sacrifice only Memnite or the tapped Chief Engineer, and either ends the payment.
    /// A second Chief Engineer keeps the grant.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManaThatSacrificesTheOnlyGranterDoesNotPayBesideConvoke(bool second)
    {
        using var game = new TestGame();
        foreach (var _ in Enumerable.Range(0, second ? 2 : 1))
            ((Permanent)await game.EnterAsync(game.Alice, "Chief Engineer")).Tap();
        game.Place(game.Alice, "Memnite");
        game.Place(game.Alice, "Phyrexian Tower");
        var spell = game.Place(game.Alice, "Skyclave Relic", ZoneType.Hand);

        KeywordLines.Offer(game, game.Alice).CastableCardIds.Contains(spell.InstanceId).Should().Be(second);
    }

    [Fact]
    public async Task TheGrantFollowsTheGranterAndTheFaceBeingCast()
    {
        using var game = new TestGame();
        var chief = (Permanent)await game.EnterAsync(game.Alice, "Chief Engineer");
        var artifact = (Card)game.Place(game.Alice, "Altar of Bhaal // Bone Offering", ZoneType.Hand);
        var creature = (Card)game.Place(game.Alice, "Halvar, God of Battle // Sword of the Realms", ZoneType.Hand);

        Convokes(artifact).Should().BeTrue();
        Convokes(creature).Should().BeFalse();
        using (artifact.ReadAsFace(Back("Bone Offering", "{2}{B}", CardType.Sorcery)))
            Convokes(artifact).Should().BeFalse("the adventure is a sorcery (CR 716.3b)");
        using (creature.ReadAsFace(Back("Sword of the Realms", "{1}{W}", CardType.Artifact)))
            Convokes(creature).Should().BeTrue("the back face is an artifact (CR 712.6)");

        game.Services.Effects.Register(AbilityEffects.LoseAll(chief));
        Convokes(artifact).Should().BeFalse("Chief Engineer has no ability (CR 613.1f)");
        var second = (Permanent)await game.EnterAsync(game.Alice, "Chief Engineer");
        Convokes(artifact).Should().BeTrue();
        game.Services.Effects.Register(ControlEffects.Gain(second, game.Bob));
        Convokes(artifact).Should().BeFalse("its new controller's spells have convoke (CR 109.5)");

        bool Convokes(Card card)
        {
            using var scope = game.Game.EnterScope();
            return TotalCostPayments.HasConvoke(card, game.Alice);
        }

        static SpellFace Back(string name, string cost, CardType type) =>
            SpellFace.Spell(name, ManaCost.Parse(cost), type) with { Selection = FaceSelection.Back };
    }

    /// <summary>The offer reads the grant for every castable card, several times: the read does not
    /// grow with the cards of the game.</summary>
    [Fact]
    public async Task ReadingTheGrantDoesNotReadTheLibraries()
    {
        var small = (await Allocated(library: 10)).ForGrowthBaseline("Convoke with 10 cards in the library.");
        (await Allocated(library: 400)).AtMost(small * 3 / 2 - 1,
            $"Convoke with 400 cards in the library against {small:N0} bytes for 10.");

        static async Task<AllocationMeasurement.Samples> Allocated(int library)
        {
            using var game = new TestGame();
            await game.EnterAsync(game.Alice, "Chief Engineer");
            var spell = game.Place(game.Alice, "Bonesplitter", ZoneType.Hand);
            foreach (var _ in Enumerable.Range(0, library)) game.Place(game.Alice, "Forest", ZoneType.Library);
            using var scope = game.Game.EnterScope();
            for (var i = 0; i < 20; i++) TotalCostPayments.HasConvoke(spell, game.Alice).Should().BeTrue();
            return AllocationMeasurement.MeasureBytes(() =>
            {
                for (var i = 0; i < 20; i++) TotalCostPayments.HasConvoke(spell, game.Alice);
            });
        }
    }

    /// <summary>The read holds only the spell and the granters, so a grant that asks about the rest of
    /// the board has no frame.</summary>
    [Fact]
    public void AStackGrantThatReadsTheBoardIsRefused()
    {
        using var game = new TestGame();
        CardDefinition Grants(ObjectFilter filter) => CardDefinition.Creature("Granter", "{1}", 1, 1)
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.CardsIn(ZoneType.Stack, filter),
                new LayerPart.Abilities(AbilityChange.AddKeywords("Convoke")))));

        DefinitionBuild.Build(Grants(ObjectFilter.YouControl & !ObjectFilter.Is(CardType.Land)), game.Alice).Should().NotBeNull();
        var refused = () => DefinitionBuild.Build(
            Grants(ObjectFilter.YouControlA(ObjectFilter.Is(CardType.Artifact))), game.Alice);
        refused.Should().Throw<NotSupportedException>();
    }

    /// <summary>Taps as much as each keyword takes and gives the least any other choice asks for.</summary>
    private sealed class TapsEverything : StubAgent, IPlayerAgent
    {
        public Dictionary<string, int> Paid { get; } = [];

        public Task<IReadOnlyList<object>> ChooseAsync(GameContext context, ChoiceRequest request, CancellationToken ct)
        {
            var count = request.PaysPartOfTotal is null ? request.Min : request.Max;
            if (request.PaysPartOfTotal is { } part) Paid[part.Kind.Keyword] = count;
            return Task.FromResult<IReadOnlyList<object>>([.. request.Candidates.Take(count)]);
        }

        public Task<int> ChooseXAsync(GameContext context, ICard source, CancellationToken ct) => Task.FromResult(1);
    }
}
