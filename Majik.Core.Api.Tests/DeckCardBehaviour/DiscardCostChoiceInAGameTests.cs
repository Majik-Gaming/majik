using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #4096 — CR 602.2b: the player chooses the card an activated ability's
/// discard cost discards, among the eligible cards only, before paying. Real
/// games through the dispatcher with deck-built cards; a decoy eligible card
/// is first in hand and the player picks the second.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class DiscardCostChoiceInAGameTests
{
    private static bool IsDiscardPrompt(PromptDto p) =>
        p.ExpectedKinds.Contains(nameof(ChoiceCommand)) && p.Label?.StartsWith("Choose a card to discard", StringComparison.Ordinal) == true;

    private static Guid AbilityWith<TCost>(Permanent source) =>
        source.Abilities.OfType<ActivatedAbility>().Single(a => a.Costs.Any(c => c is TCost)).Id;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveAndReplayRetainsTheSacrificeOnTheSpellOnTheStack(bool retainCast)
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Neoform"], Battlefield: ["Forest", "Island", "Grizzly Bears", "Llanowar Elves"],
                Library: ["Forest", "Centaur Courser", "Centaur Courser"]),
            new Seat(Library: ["Centaur Courser"]), new Seat());
        var table = Position();
        using var facade = table.Facade;
        var neoform = table.In(table.Alice, ZoneType.Hand, "Neoform");
        table.PreferNames.Add("Grizzly Bears");
        GameSnapshot? saved = null;
        table.Observe = prompt =>
        {
            if (saved is null && prompt.LegalActions is not null && facade.LiveStack.Top is Majik.Core.Spells.Spell)
                saved = facade.SaveSnapshot();
        };
        await table.RunAsync(_ => table.AliceTurn && table.IsMain && neoform.Zone == ZoneType.Hand
            ? LiveTable.Cast(neoform) : null);
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        var snapshot = System.Text.Json.JsonSerializer.Deserialize<GameSnapshot>(System.Text.Json.JsonSerializer.Serialize(saved))!;
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade);
        var spell = Assert.IsType<Majik.Core.Spells.Spell>(restored.LiveStack.Top);
        spell.PaidObjects.Should().ContainSingle().Which.Objects.Should().ContainSingle().Which.View.Name.Should().Be("Grizzly Bears");
        restored.Alice.Zones.Graveyard.GetCards().Should().Contain(c => c.Name == "Grizzly Bears");

        var fork = Fork(restored.Game);
        var original = Assert.IsType<Majik.Core.Spells.Spell>(fork.Game.Services.Stack.Top);
        using (fork.Game.EnterScope())
        {
            if (retainCast)
            {
                SpellCopier.RetainCast(original);
                Majik.Core.CardData.OracleSpellBinder.CounterSpell(fork.Game.Services.Stack, original).Should().BeTrue();
            }
            SpellCopier.PushCopyOfTopSpell(fork.Game.Services.Stack, original, fork.Game.Players[1]);
        }

        var child = Fork(fork.Game);
        foreach (var branch in new[] { child, fork })
        {
            var spells = branch.Game.Services.Stack.GetAll().Cast<Majik.Core.Spells.Spell>().ToArray();
            Assert.Equal(retainCast ? 1 : 2, spells.Length);
            if (!retainCast) Assert.Equal(spell.Id, spells[0].Id);
            Assert.True(spells[^1].IsCopy);
            Assert.Same(branch.Game.Players[1], spells[^1].Controller);
            Assert.NotNull(spell.Program);
            Assert.All(spells, occurrence =>
            {
                Assert.Same(spell.Program, occurrence.Program);
                // CR 608.2h and 707.10: both use the sacrificed creature's last mana value.
                var paid = Assert.Single(Assert.Single(occurrence.PaidObjects).Objects);
                Assert.Equal(2, paid.View.ManaValue);
            });
            using (branch.Driver.Open()) await branch.Driver.PriorityRoundAsync();
            var alice = branch.Game.Players[0];
            var bob = branch.Game.Players[1];
            Assert.Equal(!retainCast, alice.Zones.Battlefield.GetCards().Any(c => c.Name == "Centaur Courser"));
            Assert.Contains(bob.Zones.Battlefield.GetCards(), c => c.Name == "Centaur Courser");
            Assert.Contains(alice.Zones.Graveyard.GetCards(), c => c.Name == "Grizzly Bears");
        }
        Assert.Same(spell, restored.LiveStack.Top);

        // CR 707.10: a copy made on the facade carries the views of its announced face.
        using (restored.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(restored.LiveStack, spell, restored.Game.Players[1]);
        var parentView = Appearance(restored.Game);
        var childView = Appearance(Fork(restored.Game).Game);
        Assert.Equal(parentView.Full.Name, childView.Full.Name);
        Assert.NotSame(parentView.Seats, childView.Seats);
        Assert.NotSame(parentView.Full.Types, childView.Full.Types);

        static CardObservation Appearance(Majik.Core.Game.Game game) =>
            Assert.IsType<CardObservation>(Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top).CopiedAppearance);

        static SandboxGame Fork(Majik.Core.Game.Game game) =>
            SandboxGame.From(game.Players, new GameRandom(1),
                _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState);

    }

    /// <summary>Fauna Shaman offers only creatures. The player chooses Craw Wurm, the second card.</summary>
    [Fact]
    public async Task FaunaShaman_DiscardsTheCreatureCardThePlayerChose()
    {
        var t = LiveTable.Create(
            new Seat(Hand: new[] { "Grizzly Bears", "Lightning Bolt", "Craw Wurm" },
                Battlefield: new[] { "Fauna Shaman", "Forest" },
                Library: new[] { "Llanowar Elves" }),
            new Seat());
        var shaman = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Fauna Shaman");
        var bears = t.In(t.Alice, ZoneType.Hand, "Grizzly Bears");
        var bolt = t.In(t.Alice, ZoneType.Hand, "Lightning Bolt");
        var wurm = t.In(t.Alice, ZoneType.Hand, "Craw Wurm");
        t.PreferNames.Add("Craw Wurm");
        t.Observe = prompt =>
        {
            if (!IsDiscardPrompt(prompt)) return;
            prompt.PlayerId.Should().Be(t.Alice.Id);
            var fromBob = t.Facade.GetStateFor(t.Bob.Id)!.Players.Single(p => p.Id == t.Alice.Id);
            fromBob.Hand.Cards.Should().OnlyContain(card => card.Name == "(hidden)");
            fromBob.Graveyard.Cards.Should().NotContain(card => card.Name == "Craw Wurm");
        };
        var activated = false;

        await t.RunAsync(p =>
        {
            if (activated || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            activated = true;
            return new ActivateAbilityCommand(shaman.InstanceId, AbilityWith<DiscardFilteredCost>(shaman));
        });

        t.Problems.Should().BeEmpty();
        var prompt = t.Prompts.Where(p => p.PlayerId == t.Alice.Id).Where(IsDiscardPrompt).Should().ContainSingle().Subject;
        prompt.ChoiceOptions!.Select(o => o.Id).Should().BeEquivalentTo(new[] { bears.InstanceId, wurm.InstanceId },
            "only creature cards can pay \"discard a creature card\"");
        prompt.ExpectedKinds.Should().Contain(nameof(CancelCastCommand), "nothing is paid yet (CR 734.1)");
        wurm.Zone.Should().Be(ZoneType.Graveyard, "the player chose Craw Wurm");
        t.Facade.GetStateFor(t.Bob.Id)!.Players.Single(p => p.Id == t.Alice.Id)
            .Graveyard.Cards.Should().Contain(card => card.Name == "Craw Wurm");
        bears.Zone.Should().Be(ZoneType.Hand, "the first creature card is not taken");
        bolt.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>Seismic Assault: "Discard a land card: This enchantment deals 2
    /// damage to any target." The prompt lists only the land cards; the
    /// player discards Mountain, not Forest (first).</summary>
    [Fact]
    public async Task SeismicAssault_DiscardsTheLandCardThePlayerChose()
    {
        var t = LiveTable.Create(
            new Seat(Hand: new[] { "Forest", "Lightning Bolt", "Mountain" },
                Battlefield: new[] { "Seismic Assault" }),
            new Seat());
        var assault = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Seismic Assault");
        var forest = t.In(t.Alice, ZoneType.Hand, "Forest");
        var mountain = t.In(t.Alice, ZoneType.Hand, "Mountain");
        var bobLife = t.Bob.LifeTotal;
        t.PreferNames.Add("Mountain");
        var activated = false;

        await t.RunAsync(p =>
        {
            if (activated || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            activated = true;
            return new ActivateAbilityCommand(assault.InstanceId, AbilityWith<DiscardFilteredCost>(assault));
        });

        t.Problems.Should().BeEmpty();
        var prompt = t.Prompts.Where(p => p.PlayerId == t.Alice.Id).Where(IsDiscardPrompt).Should().ContainSingle().Subject;
        prompt.ChoiceOptions!.Select(o => o.Id).Should().BeEquivalentTo(new[] { forest.InstanceId, mountain.InstanceId },
            "only land cards can pay \"discard a land card\"");
        prompt.ExpectedKinds.Should().Contain(nameof(CancelCastCommand));
        mountain.Zone.Should().Be(ZoneType.Graveyard, "the player chose Mountain");
        forest.Zone.Should().Be(ZoneType.Hand, "the first land card is not taken");
        t.Bob.LifeTotal.Should().Be(bobLife - 2, "the ability resolved at Bob");
    }
}
