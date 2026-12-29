using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class KeywordActionsResolutionInAGameTests
{
    [Theory]
    [InlineData(2, ZoneType.Graveyard, 1)]
    [InlineData(4, ZoneType.Exile, 1)]
    [InlineData(4, ZoneType.Library, 0)]
    [ProvesFamily("line.simple-activation", Scenario.Replacement, Partition = "keyword-action")]
    public async Task ConniveCountsTheKnownNonlandDiscard(int seats, ZoneType destination, int counters)
    {
        const string name = "Hypnotic Grifter";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = GeneratedGame(name);
        var discarded = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        if (destination != ZoneType.Graveyard)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == discarded && move.FromZone == ZoneType.Hand,
                (move, _) => move with { ToZone = destination }));
        var discards = game.Record<DiscardedEvent>();
        var actions = game.Record<KeywordActionEvent>();
        var source = (Permanent)game.Place(game.Alice, name);
        game.AddMana(game.Alice, "3");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Same(discarded, Assert.Single(discards).Card);
        Assert.Equal(destination, discarded.Zone);
        Assert.Equal(counters, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(source.Ref, Assert.Single(actions).Subject);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADepartedConniverUsesItsLastControllersHand(int seats)
    {
        const string name = "Raffine's Informant";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = GeneratedGame(name);
        var aliceCard = game.Place(game.Alice, "Forest", ZoneType.Library);
        var bobCard = game.Place(game.Bob, "Grizzly Bears", ZoneType.Library);
        var source = (Permanent)game.Enter(game.Alice, name);
        var old = source.Ref;
        using (game.Game.EnterScope()) source.ChangeController(game.Bob);
        game.Leave(source, ZoneType.Exile);
        var actions = game.Record<KeywordActionEvent>();
        await game.ResolveAsync();

        var action = Assert.Single(actions);
        Assert.Same(game.Bob, action.Player);
        Assert.Equal(old, action.Subject);
        Assert.Equal(ZoneType.Library, aliceCard.Zone);
        Assert.Equal(ZoneType.Graveyard, bobCard.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily("line.simple-activation", Scenario.LastKnownInformation, Partition = "keyword-action")]
    public async Task ADepartedExplorerUsesItsLastControllersLibrary(int seats)
    {
        const string name = "Seeker of Sunlight";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = GeneratedGame(name);
        var aliceCard = game.Place(game.Alice, "Forest", ZoneType.Library);
        var bobCard = game.Place(game.Bob, "Island", ZoneType.Library);
        var source = (Permanent)game.Place(game.Alice, name);
        var old = source.Ref;
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2G");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        using (game.Game.EnterScope()) source.ChangeController(game.Bob);
        game.Leave(source, ZoneType.Exile);
        var actions = game.Record<KeywordActionEvent>();
        await game.ResolveAsync();

        var action = Assert.Single(actions);
        Assert.Same(game.Bob, action.Player);
        Assert.Equal(old, action.Subject);
        Assert.Equal(ZoneType.Library, aliceCard.Zone);
        Assert.Equal(ZoneType.Hand, bobCard.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSecondMonstrosityCannotMarkTheSameObjectAgain(int seats)
    {
        const string name = "Gluttonous Cyclops";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = GeneratedGame(name);
        game.Place(game.Alice, "Solemnity");
        var source = (Permanent)game.Place(game.Alice, name);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var events = game.Record<BecameMonstrousEvent>();
        game.AddMana(game.Alice, "10RRRR");

        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        Assert.True(source.IsMonstrous);
        Assert.Equal(source.Ref, Assert.Single(events).Object);
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData("Pharaoh Rama-Tut")]
    [InlineData("Prowler, Clawed Thief")]
    public void ACardNameThatSharesAnInitialWithAnotherActionStillReads(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var generated = DefinitionGenerator.Generate(row);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        Assert.Contains(generated.Card!.Definition.Faces[0].Abilities, ability =>
            ability is TriggeredAbilityDef { Effect: EffectDef.KeywordAction { Action: KeywordActionKind.Connive } });
    }

    [Fact]
    public async Task LedgerShredderDoesNotCountAnUnrevealedDiscardIntoTheLibrary()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Ledger Shredder");
        var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        game.SetTurn(game.Bob);
        var discards = game.Record<DiscardedEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == card && move.FromZone == ZoneType.Hand,
            (move, _) => move with { ToZone = ZoneType.Library }));

        await ScenarioKit.Cast(game, game.Bob, "Fog", "G");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Bob, "Fog", "G");
        await game.ResolveAsync();

        Assert.Same(card, Assert.Single(discards).Card);
        Assert.Equal(ZoneType.Library, card.Zone);
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static TestGame GeneratedGame(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var result = DefinitionGenerator.Generate(row);
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
        return new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = result.Card!.Definition });
    }
}
