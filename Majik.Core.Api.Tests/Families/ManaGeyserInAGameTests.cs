using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(ManaFromTappedOpponentLandsFamily.FamilyName)]
public sealed partial class ManaGeyserInAGameTests
{
    private const string Geyser = "Mana Geyser";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => card.Name == Geyser;

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(4, 3)]
    public async Task EachTappedOpposingLandMakesOneRedMana(int seats, int qualifying)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var caster = game.Players[^1];
        game.SetTurn(caster);
        Tapped(game, caster, "Mountain");
        game.Place(game.Alice, "Mountain");
        Tapped(game, game.Alice, "Bone Saw");
        game.Place(game.Alice, "Damping Sphere");
        foreach (var opponent in game.Players.Take(qualifying))
            Tapped(game, opponent, "Mountain");

        var spell = await Cast(game, caster);
        Assert.Empty(caster.ManaPool.Units);
        Assert.Equal(ZoneType.Stack, spell.Card.Zone);
        var source = Assert.IsAssignableFrom<Card>(spell.Card).Ref;
        Assert.Equal(source, spell.SourceObject);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, spell.Card.Zone);
        AssertMana(caster, source, qualifying);
        foreach (var opponent in game.Players.Where(player => player != caster))
            Assert.Empty(opponent.ManaPool.Units);
    }

    [Theory]
    [InlineData("tap", 1)]
    [InlineData("untap", 0)]
    [InlineData("gain-land-type", 1)]
    [InlineData("lose-land-type", 0)]
    [InlineData("opponent-takes-land", 1)]
    [InlineData("caster-takes-land", 0)]
    public async Task ResolutionCountsTheCurrentStatusTypeAndController(string change, int expected)
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var opponent = game.Bob;
        var permanent = (Permanent)game.Place(change == "opponent-takes-land" ? caster : opponent,
            change is "gain-land-type" or "lose-land-type" ? "Bone Saw" : "Mountain");
        if (change != "tap") permanent.Tap();
        var makeLand = TypeEffects.AddType(permanent, CardType.Land);
        if (change == "lose-land-type") game.Services.Effects.Register(makeLand);
        var spell = await Cast(game, caster);

        switch (change)
        {
            case "tap": permanent.Tap(); break;
            case "untap": permanent.Untap(); break;
            case "gain-land-type": game.Services.Effects.Register(makeLand); break;
            case "lose-land-type": game.Services.Effects.Unregister(makeLand); break;
            case "opponent-takes-land": game.Services.Effects.Register(ControlEffects.Gain(permanent, opponent)); break;
            case "caster-takes-land": game.Services.Effects.Register(ControlEffects.Gain(permanent, caster)); break;
        }
        await game.ResolveAsync();

        AssertMana(caster, spell.SourceObject!.Value, expected);
    }

    [Fact]
    public async Task TeamMembersLandsDoNotContribute()
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1);
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        Assert.False(game.Game.AreOpponents(game.Alice.Id, game.Bob.Id));
        Tapped(game, game.Alice, "Mountain");
        Tapped(game, game.Bob, "Mountain");
        Tapped(game, game.Carol, "Mountain");
        Tapped(game, game.Players[3], "Mountain");
        var spell = await Cast(game, game.Alice);

        await game.ResolveAsync();

        AssertMana(game.Alice, spell.SourceObject!.Value, 2);
    }

    [Fact]
    public async Task TheManaPaysForASpellAndTheRemainingUnitExpires()
    {
        using var game = new TestGame(bob: new(Deck: ["Mountain"]));
        Tapped(game, game.Bob, "Mountain");
        Tapped(game, game.Bob, "Mountain");
        var geyser = await Cast(game, game.Alice);
        await game.ResolveAsync();
        var source = geyser.SourceObject!.Value;
        AssertMana(game.Alice, source, 2);
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);

        Assert.True(await game.CastAsync(game.Alice, bolt, game.Bob));

        var paid = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal(new SpentMana(ManaColor.Red, source, Snow: false), Assert.Single(paid.ManaSpent.Units));
        AssertMana(game.Alice, source, 1);
        await game.ResolveAsync();
        Assert.Equal(17, game.Bob.LifeTotal);
        await game.RunTurnAsync(game.Bob);
        Assert.Empty(game.Alice.ManaPool.Units);
    }

    [Fact]
    public async Task TheCopyAndForkCountOpponentLandsForTheirOwnController()
    {
        using var game = new TestGame(carol: new());
        Tapped(game, game.Alice, "Mountain");
        Tapped(game, game.Alice, "Mountain");
        Tapped(game, game.Bob, "Mountain");
        var mutableLand = Tapped(game, game.Carol, "Mountain");
        var original = await Cast(game, game.Alice);
        await SpellCopier.PushCopyOfTopSpellAsync(game.Services.Stack, original, game.Services.Decisions,
            game.Context(game.Bob), game.Bob);
        var copy = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.True(copy.IsCopy);
        Assert.Same(game.Bob, copy.Controller);

        var fork = SandboxGame.From(game.Players, new GameRandom(152073), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.Empty(fork.State.StackCopyIssues);
        var forkedCopy = Assert.IsType<Spell>(fork.Game.Services.Stack.Top);
        Assert.Equal(copy.Id, forkedCopy.Id);
        using (fork.Driver.Open())
        {
            ((Permanent)fork.State.CardMap[mutableLand.InstanceId]).Untap();
            await fork.Driver.PriorityRoundAsync();
        }

        AssertMana(fork.Game.Players[0], original.SourceObject!.Value, 1);
        AssertMana(fork.Game.Players[1], forkedCopy.SourceObject!.Value, 2);
        Assert.True(mutableLand.IsTapped);
        Assert.Empty(game.Bob.ManaPool.Units);
        await game.ResolveAsync();
        AssertMana(game.Alice, original.SourceObject!.Value, 2);
        AssertMana(game.Bob, copy.SourceObject!.Value, 3);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheCompleteCardPassesProductionAdmission(int seats) =>
        Assert.Empty(CardPlayability.RefusedIn([Geyser], EmbeddedCardRepository.Shared, seats));

    private static Permanent Tapped(TestGame game, Player controller, string name)
    {
        var permanent = (Permanent)game.Place(controller, name);
        permanent.Tap();
        return permanent;
    }

    private static async Task<Spell> Cast(TestGame game, Player caster)
    {
        var card = game.Place(caster, Geyser, ZoneType.Hand);
        game.AddMana(caster, "3RR");
        Assert.True(await game.CastAsync(caster, card));
        return Assert.IsType<Spell>(game.Services.Stack.Top);
    }

    private static void AssertMana(Player player, ObjectRef source, int amount)
    {
        Assert.Equal(amount, player.ManaPool.Total);
        Assert.Equal(Enumerable.Repeat(new ManaUnit(ManaColor.Red, source, null, null, ManaDuration.Step), amount),
            player.ManaPool.Units);
    }
}
