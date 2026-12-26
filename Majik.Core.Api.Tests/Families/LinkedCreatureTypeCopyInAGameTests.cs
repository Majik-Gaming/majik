using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Each claimed enchantment chooses during entry and copies the matching
/// cast in a real game (CR 614.12, 607.2d, 707.10).</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(LinkedCreatureTypeCopyFamily.FamilyName)]
public sealed class LinkedCreatureTypeCopyInAGameTests
{
    private const string Reflections = "Reflections of Littjara";
    private static readonly LinkedCreatureTypeCopyFamily Family = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryClaimChoosesOnEntryAndCopiesAMatchingCast(string name)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        await CheckDragonCopy(game, game.Carol, name);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheGeneratedCardCastsAndCopiesInAStrictGame(int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([Reflections], EmbeddedCardRepository.Shared, seats));
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            playersGame: true, format: GameFormat.Legacy);
        await CheckDragonCopy(game, game.Players[^1], Reflections);
    }

    [Fact]
    public async Task AKindredSpellIsCopiedWithItsOriginalTarget()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var you = game.Alice;
        await CastCopier(game, you, "Goblin");
        var casts = game.Record<SpellCastEvent>();
        var tarfire = game.Place(you, "Tarfire", ZoneType.Hand);
        game.AddMana(you, "R");

        Assert.True(await game.CastAsync(you, tarfire, game.Bob));
        Assert.Single(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();

        Assert.Equal(16, game.Bob.LifeTotal);
        Assert.Equal(20, game.Carol.LifeTotal);
        Assert.Same(tarfire, Assert.Single(casts).Spell.Card);
        Assert.Single(game.Script(you).TargetRequestsSeen);
        Assert.Equal(ZoneType.Graveyard, tarfire.Zone);
    }

    [Fact]
    public async Task TheAdventureUsesItsOwnTypesAndItsCreatureCastFromExileCanMatch()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var you = game.Alice;
        await CastCopier(game, you, "Giant");
        var giant = game.Place(you, "Bonecrusher Giant", ZoneType.Hand);
        game.AddMana(you, "1R");
        game.Script(you).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(giant, [],
            AlternativeCost: new AdventureAlternativeCost(giant.AdventureSpec!))));
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Exile, giant.Zone);

        var permission = Assert.Single(PlayPermissions.Casts(you, game.Players, you, game.Context().TurnNumber),
            offer => ReferenceEquals(offer.Card, giant));
        game.AddMana(you, "2R");
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(giant, [], AlternativeCost: permission.Cost)));
        Assert.Single(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();
        Assert.Single(Tokens(you, giant.Name));
        Assert.Equal(ZoneType.Battlefield, giant.Zone);
    }

    [Fact]
    public async Task TheCreatureTypeThatGristHasOnTheStackQualifiesAfterTheOriginalIsCountered()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        await CastCopier(game, you, "Insect");
        var grist = await ScenarioKit.Cast(game, you, "Grist, the Hunger Tide", "1BG");
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.True(CurrentCharacteristics.HasSubtype(spell.Card, CardSubtype.Insect));
        Assert.Single(game.Services.Triggers.WaitingOrDelayed);

        var remand = game.Place(game.Bob, "Remand", ZoneType.Hand);
        game.AddMana(game.Bob, "1U");
        Assert.True(await game.CastAsync(game.Bob, remand, spell));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, grist.Zone);
        var token = Assert.Single(Tokens(you, grist.Name));
        Assert.True(CurrentCharacteristics.HasType(token, CardType.Planeswalker));
        Assert.False(CurrentCharacteristics.HasType(token, CardType.Creature));
    }

    [Fact]
    public async Task AnEnteringCopyUsesItsOwnChoiceAndBothMatchAChangeling()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var original = await CastCopier(game, you, "Dragon");

        game.Script(you).QueueFromPile(original);
        ChooseType(game, you, "Giant");
        var mirrormade = await ScenarioKit.Cast(game, you, "Mirrormade", "1UU");
        await game.ResolveAsync();
        Assert.Equal("Dragon", CreatureTypes.ChosenFor(original));
        Assert.Equal("Giant", CreatureTypes.ChosenFor(mirrormade));

        var dragon = await ScenarioKit.Cast(game, you, "Shivan Dragon", "4RR");
        Assert.Same(original, Assert.Single(game.Services.Triggers.WaitingOrDelayed).Source);
        await game.ResolveAsync();
        Assert.Single(Tokens(you, dragon.Name));

        var colossus = await ScenarioKit.Cast(game, you, "Chameleon Colossus", "2GG");
        var sources = game.Services.Triggers.WaitingOrDelayed.Select(firing => firing.Source).ToArray();
        Assert.Equal(2, sources.Length);
        Assert.Contains(original, sources);
        Assert.Contains(mirrormade, sources);
        await game.ResolveAsync();
        Assert.Equal(2, Tokens(you, colossus.Name).Count());
    }

    [Fact]
    public async Task BecomingAnotherCopierDoesNotBorrowEitherSourcesChoice()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var you = game.Alice;
        var source = await CastCopier(game, you, "Dragon");
        var other = await CastCopier(game, game.Bob, "Giant");
        game.SetTurn(you);
        var dragon = await ScenarioKit.Cast(game, you, "Shivan Dragon", "4RR");
        var oldFiring = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));

        CopyEffects.RegisterCopy(game.Services.Effects, source, other);
        Assert.Equal("Dragon", CreatureTypes.ChosenFor(source));
        Assert.Equal("Giant", CreatureTypes.ChosenFor(other));
        Assert.Same(source, oldFiring.Source);
        await game.ResolveAsync();
        Assert.Single(Tokens(you, dragon.Name));

        var secondDragon = await ScenarioKit.Cast(game, you, "Shivan Dragon", "4RR");
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();
        Assert.Single(Tokens(you, secondDragon.Name));

        var giant = await ScenarioKit.Cast(game, you, "Hill Giant", "3R");
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();
        Assert.Empty(Tokens(you, giant.Name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheMatchingCastResolvesIndependentlyInANestedFork(bool stacked)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var you = game.Alice;
        await CastCopier(game, you, "Dragon");
        var original = await ScenarioKit.Cast(game, you, "Shivan Dragon", "4RR");
        if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(you);
        var parent = Fork(game.Players, game.Services);
        var nested = Fork(parent.Game.Players, parent.Game.Services);

        Assert.True(parent.State.IsComplete);
        Assert.True(nested.State.IsComplete);
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();
        Assert.Single(Tokens(nested.Game.Players[0], original.Name));
        Assert.Empty(Tokens(parent.Game.Players[0], original.Name));
        Assert.Empty(Tokens(you, original.Name));
        Assert.Equal(ZoneType.Stack, original.Zone);

        using (parent.Driver.Open()) await parent.Driver.PriorityRoundAsync();
        await game.ResolveAsync();
        Assert.Single(Tokens(parent.Game.Players[0], original.Name));
        Assert.Single(Tokens(you, original.Name));
        Assert.Equal(ZoneType.Battlefield, original.Zone);

        static SandboxGame Fork(IReadOnlyList<Player> players, GameServices services) =>
            SandboxGame.From(players, new GameRandom(70710), _ => new ScriptedAgent { PlainAnswers = true },
                services.Stack, services.TurnState, services.Cards);
    }

    [Fact]
    public async Task AQueuedCopyKeepsItsCasterAndNewCastsUseTheCurrentController()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = await CastCopier(game, game.Alice, "Dragon");
        var aliceDragon = await ScenarioKit.Cast(game, game.Alice, "Shivan Dragon", "4RR");
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        await game.ResolveAsync();
        Assert.Single(Tokens(game.Alice, aliceDragon.Name));
        Assert.Empty(Tokens(game.Bob, aliceDragon.Name));

        game.SetTurn(game.Bob);
        var bobDragon = await ScenarioKit.Cast(game, game.Bob, "Shivan Dragon", "4RR");
        await game.ResolveAsync();
        Assert.Single(Tokens(game.Bob, bobDragon.Name));
    }

    private static async Task CheckDragonCopy(TestGame game, Player you, string name)
    {
        var enchantment = await CastCopier(game, you, "Dragon", name);
        Assert.Equal("Dragon", CreatureTypes.ChosenFor(enchantment));
        var casts = game.Record<SpellCastEvent>();
        var original = await ScenarioKit.Cast(game, you, "Shivan Dragon", "4RR");
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Same(enchantment, firing.Source);
        Assert.Same(spell, firing.Firing.CastSpell);
        await game.ResolveAsync();

        Assert.Same(original, Assert.Single(casts).Spell.Card);
        Assert.Equal(ZoneType.Battlefield, original.Zone);
        var token = Assert.Single(Tokens(you, original.Name));
        Assert.NotSame(original, token);
        Assert.Same(you, token.Controller);
        Assert.Empty(game.Services.Stack.GetAll());
    }

    private static async Task<Permanent> CastCopier(TestGame game, Player who, string type, string name = Reflections)
    {
        game.SetTurn(who);
        ChooseType(game, who, type);
        var card = await ScenarioKit.Cast(game, who, name, "4U");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        return Assert.IsAssignableFrom<Permanent>(card);
    }

    private static void ChooseType(TestGame game, Player who, string type) =>
        game.Script(who).QueueChoice(choices => [Assert.Single(choices.OfType<CreatureTypeOption>(), option => option.Name == type)]);

    private static IEnumerable<Permanent> Tokens(Player player, string name) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken && card.Name == name);
}
