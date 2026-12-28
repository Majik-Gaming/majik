using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

public sealed class SourceBoundExileCastingTests
{
    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    [InlineData("Banishing Light", "2W")]
    [InlineData("Borrowed Time", "2W")]
    [InlineData("Cast Out", "3W")]
    [InlineData("Conclave Tribunal", "3W")]
    [InlineData("Portable Hole", "W")]
    [InlineData("Seal Away", "1W")]
    [InlineData("Werefox Bodyguard", "1WW")]
    [InlineData("Leyline Binding", "5W")]
    [InlineData("Sheltered by Ghosts", "1W")]
    [InlineData("Glass Casket", "1W")]
    public async Task TheCastOffersOnlyLegalVictimsAndDepartureReturnsTheChosenCard(string name, string mana)
    {
        using var game = new TestGame(carol: new());
        var yours = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var land = game.Place(game.Bob, "Forest");
        var rock = game.Place(game.Bob, "Sol Ring");
        var big = game.Place(game.Bob, "Craw Wurm");
        var untapped = game.Place(game.Bob, "Hill Giant");
        var fox = (Permanent)game.Place(game.Bob, "Filigree Familiar");
        var victim = (Permanent)game.Place(game.Carol!, name == "Glass Casket" ? "Man-o'-War" : "Grizzly Bears");
        victim.ChangeController(game.Bob);
        var source = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        if (name == "Seal Away")
        {
            victim.Tap();
            yours.Tap();
            fox.Tap();
        }
        game.AddMana(game.Alice, mana);
        Assert.True(name == "Sheltered by Ghosts"
            ? await game.CastAsync(game.Alice, source, yours)
            : await game.CastAsync(game.Alice, source));
        game.Script(game.Alice).QueueTargets([victim]);
        await game.ResolveAsync();

        var request = game.Script(game.Alice).TargetRequestsSeen.Last();
        if (name == "Werefox Bodyguard") Assert.True(request.NotItsSource);
        var offered = request.LegalCandidates;
        var expected = name switch
        {
            "Glass Casket" => new ICard[] { victim, fox },
            "Portable Hole" => [victim, rock],
            "Seal Away" => [victim, fox],
            "Werefox Bodyguard" => [victim, yours, big, untapped],
            _ => [victim, rock, big, untapped, fox],
        };
        Assert.Equal(expected.Length, offered.Count);
        Assert.All(expected, card => Assert.Contains(card, offered));
        Assert.DoesNotContain(land, offered);
        Assert.DoesNotContain(source, offered);
        Assert.Equal(ZoneType.Exile, victim.Zone);
        game.Leave(source, ZoneType.Hand);
        Assert.Equal(ZoneType.Battlefield, victim.Zone);
        Assert.Same(game.Carol, victim.Controller);

        game.Leave(victim, ZoneType.Graveyard);
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
    }

    [Fact]
    public async Task BanishingLightDoesNothingIfItsControllerGainsTheTargetInResponse()
    {
        using var game = new TestGame();
        var victim = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var response = game.Place(game.Alice, "Act of Aggression", ZoneType.Hand);
        await PutExileTriggerOnStack(game, "Banishing Light", victim);

        game.AddMana(game.Alice, "3RR");
        Assert.True(await game.CastAsync(game.Alice, response, victim));
        await game.ResolveAsync();

        Assert.Same(game.Alice, victim.Controller);
        Assert.Equal(ZoneType.Battlefield, victim.Zone);
    }

    [Fact]
    public async Task SealAwayDoesNothingIfItsTargetIsUntappedInResponse()
    {
        using var game = new TestGame();
        var victim = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        victim.Tap();
        var response = game.Place(game.Alice, "Act of Heroism", ZoneType.Hand);
        await PutExileTriggerOnStack(game, "Seal Away", victim);

        game.AddMana(game.Alice, "1W");
        Assert.True(await game.CastAsync(game.Alice, response, victim));
        await game.ResolveAsync();

        Assert.False(victim.IsTapped);
        Assert.Equal(ZoneType.Battlefield, victim.Zone);
    }

    [Fact]
    public async Task WerefoxBodyguardDoesNothingIfItsTargetBecomesAFoxInResponse()
    {
        using var game = new TestGame();
        var victim = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await PutExileTriggerOnStack(game, "Werefox Bodyguard", victim);

        game.Services.Effects.Register(TypeEffects.AddSubtype(victim, CardSubtype.Fox, untilEndOfTurn: true));
        Assert.Contains(CardSubtype.Fox, victim.GetEffectiveSubtypes());
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, victim.Zone);
    }

    private static async Task PutExileTriggerOnStack(TestGame game, string name, Permanent victim)
    {
        game.Script(game.Alice).QueueTargets([victim]);
        var source = game.Enter(game.Alice, name);
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context()));
        var trigger = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(source, trigger.Source);
        Assert.Same(victim, Assert.Single(Assert.Single(trigger.ChosenTargets)));
    }

    [Fact]
    public async Task ACardThatLeavesExileRemainsGoneWhenBanishingLightLeaves()
    {
        using var game = new TestGame();
        var victim = game.Place(game.Bob, "Grizzly Bears");
        var source = game.Place(game.Alice, "Banishing Light", ZoneType.Hand);
        game.AddMana(game.Alice, "2W");
        Assert.True(await game.CastAsync(game.Alice, source));
        game.Script(game.Alice).QueueTargets([victim]);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, victim.Zone);
        game.Services.Zones.MoveCard(victim, ZoneType.Exile, ZoneType.Graveyard);
        game.Leave(source, ZoneType.Hand);
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
    }

    [Fact]
    public async Task LeylineBindingCanBeCastOnTheOpponentsTurnForItsWhitePipAtFullDomain()
    {
        using var game = new TestGame();
        foreach (var land in new[] { "Plains", "Island", "Swamp", "Mountain", "Forest" })
            game.Place(game.Alice, land);
        var victim = game.Place(game.Bob, "Grizzly Bears");
        var source = (Permanent)game.Place(game.Alice, "Leyline Binding", ZoneType.Hand);
        Assert.Contains(ManaColor.White, source.GetEffectiveColors());
        Assert.True(source.HasType(CardType.Enchantment));
        foreach (var land in game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()) land.Tap();
        game.SetTurn(game.Bob, StepStateType.Upkeep);
        game.AddMana(game.Alice, "W");
        Assert.True(await game.CastAsync(game.Alice, source));
        game.Script(game.Alice).QueueTargets([victim]);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, victim.Zone);
        game.Leave(source, ZoneType.Graveyard);
        Assert.Same(game.Bob, victim.Controller);
        Assert.Equal(ZoneType.Battlefield, victim.Zone);
    }
}
