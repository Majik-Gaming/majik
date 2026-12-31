using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class ActivationFromTheGraveyardReleaseRulesTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Bramble Wurm", "CCG", false, false)]
    [InlineData("Cobbled Lancer", "CCCU", false, false)]
    [InlineData("Maestros Initiate", "CCCCU", false, false)]
    [InlineData("Photosynthetic Physician", "G", true, false)]
    [InlineData("Rubblebelt Maverick", "G", true, true)]
    [InlineData("Soul of Zendikar", "CCCGG", false, false)]
    public async Task OnlyTheOwnerCanActivateAndExilesTheCardWhenPaying(string name, string mana,
        bool sorcery, bool targets)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var fixture = CardImplementation.IsPlayable(row, out _) ? null : ScenarioKit.WithFixtureName(
            Assert.IsType<GeneratedCard>(DefinitionGenerator.Generate(row).Card).Definition, "Graveyard activation fixture");
        var deck = new TestSeat(Deck: ScenarioKit.Library);
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
            var you = game.Alice;
            var foe = game.Players[^1];
            var source = fixture is null ? game.Place(you, name, ZoneType.Graveyard)
                : game.Place(you, DefinitionBuild.Build(fixture, you), ZoneType.Graveyard);
            var bear = (Permanent)game.Place(you, "Grizzly Bears");
            var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(),
                candidate => candidate.ActivatedFrom == ZoneType.Graveyard);
            object[] picks = targets ? [bear] : [];

            game.SetTurn(foe);
            game.AddMana(foe, mana);
            Assert.False(await game.ActivateAsync(foe, ability, picks)); // Rule 602.2.
            Assert.Equal(ZoneType.Graveyard, source.Zone);

            game.SetTurn(foe, StepStateType.Upkeep);
            game.AddMana(you, mana);
            if (sorcery)
            {
                Assert.False(await game.ActivateAsync(you, ability, picks)); // Rule 602.5d.
                Assert.Equal(ZoneType.Graveyard, source.Zone);
                game.SetTurn(you);
            }
            Assert.True(await game.ActivateAsync(you, ability, picks), string.Join("; ", game.Script(you).ActionsReversed));
            Assert.Equal(ZoneType.Exile, source.Zone); // Rule 602.2b.
            Assert.Single(game.Services.Stack.GetAll());
            Assert.False(await game.ActivateAsync(you, ability, picks));
            if (targets) game.Leave(bear, ZoneType.Hand);
            await game.ResolveAsync();

            Assert.Equal(ZoneType.Exile, source.Zone);
            if (targets)
            {
                Assert.Equal(ZoneType.Hand, bear.Zone);
                Assert.Equal(0, bear.Counters.Count(CounterType.PlusOnePlusOne)); // Rule 608.2b.
            }
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Cobbled Lancer", "CCCU")]
    [InlineData("Maestros Initiate", "CCCCU")]
    public async Task TheBotsSpendSpareManaOnceAndKeepManaForACastableSpell(string name, string mana)
    {
        var observations = new List<(bool Desktop, bool HasSpell, ZoneType Zone, int Exiles, bool Cast)>();
        foreach (var desktop in new[] { false, true })
        foreach (var hasSpell in new[] { false, true })
        {
            using var game = GraveyardAndBoardModesInAFourBotGameTests.Game(desktop);
            var you = game.Alice;
            var source = game.Place(you, name, ZoneType.Graveyard);
            var spell = hasSpell ? game.Place(you, "Opt", ZoneType.Hand) : null;
            if (hasSpell) game.SetTurn(you);
            else game.SetTurn(game.Bob, StepStateType.End);
            game.AddMana(you, mana);
            var moves = game.Record<CardMovedEvent>();
            await game.ResolveAsync().WaitAsync(HangGuard.Bound);

            observations.Add((desktop, hasSpell, source.Zone,
                moves.Count(move => move.Card == source && move.ToZone == ZoneType.Exile),
                spell is not null && moves.Any(move => move.Card == spell && move.ToZone == ZoneType.Stack)));
        }
        Assert.All(observations, result => Assert.Equal(
            (result.HasSpell ? ZoneType.Graveyard : ZoneType.Exile, result.HasSpell ? 0 : 1, result.HasSpell),
            (result.Zone, result.Exiles, result.Cast)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CobbledLancerRequiresACreatureCardInItsCastersGraveyard(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var lancer = game.Place(you, "Cobbled Lancer", ZoneType.Hand);
        var rivalsCreature = game.Place(game.Players[^1], "Grizzly Bears", ZoneType.Graveyard);
        var land = game.Place(you, "Forest", ZoneType.Graveyard);
        game.AddMana(you, "U");
        Assert.False(await game.CastAsync(you, lancer));
        Assert.Equal(ZoneType.Hand, lancer.Zone);

        var payment = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        Assert.True(await game.CastAsync(you, lancer)); // Rule 601.2h: the creature card is paid before resolution.
        Assert.Equal(ZoneType.Exile, payment.Zone);
        Assert.Equal(ZoneType.Graveyard, rivalsCreature.Zone);
        Assert.Equal(ZoneType.Graveyard, land.Zone);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, lancer.Zone);
    }
}
