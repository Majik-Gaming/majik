using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>An animated land's quoted activated ability is its own while it is animated (CR 113.2c, 611.2c, 613.1f).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(LandAnimationQuotedActivationFamily.FamilyName)]
public sealed class LandAnimationQuotedActivationInAGameTests
{
    private const string Fumarole = "Wandering Fumarole";
    private const string Switch = "{0}: Switch this creature's power and toughness until end of turn.";
    private const string Lavaclaw = "Lavaclaw Reaches";
    private const string Quoted = "{X}: This creature gets +X/+0 until end of turn.";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => card.Name is Lavaclaw or Fumarole;

    public static IPlaysLine LineGame => CardLineGame.OfCard(
        name => name == Fumarole
            ? new LandAnimationQuotedActivationInAGameTests().FumaroleGrantsAFreeSwitchUntilCleanup(2)
            : new LandAnimationQuotedActivationInAGameTests().TheAnimatedLandHasTheQuotedAbilityUntilCleanup(2),
        canPlay: name => name is Lavaclaw or Fumarole);

    [Theory, InlineData(2), InlineData(4)]
    public async Task FumaroleGrantsAFreeSwitchUntilCleanup(int seats)
    {
        using var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        var land = (Permanent)game.Place(game.Alice, Fumarole);
        land.ClearSummoningSickness();
        var animate = Assert.Single(land.Abilities.OfType<ActivatedAbility>());

        game.AddMana(game.Alice, "2UR");
        Assert.True(await game.ActivateAsync(game.Alice, animate));
        await game.ResolveAsync();

        Assert.True(CurrentCharacteristics.HasType(land, CardType.Land));
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Creature));
        Assert.True(land.HasSubtype(CardSubtype.Elemental));
        Assert.Equal(new[] { ManaColor.Blue, ManaColor.Red }, CurrentCharacteristics.Colors(land).OrderBy(color => color));
        Assert.Equal((1, 4), (land.GetEffectivePower(), land.GetEffectiveToughness()));
        var swap = Assert.Single(land.Abilities.OfType<ActivatedAbility>(), ability => ability.Label == Switch);

        for (var activation = 1; activation <= 2; activation++)
        {
            Assert.True(await game.ActivateAsync(game.Alice, swap));
            await game.ResolveAsync();
            Assert.Equal(activation == 1 ? (4, 1) : (1, 4), (land.GetEffectivePower(), land.GetEffectiveToughness()));
        }

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        Assert.False(CurrentCharacteristics.HasType(land, CardType.Creature));
        Assert.DoesNotContain(land.Abilities.OfType<ActivatedAbility>(), ability => ability.Label == Switch);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Lavaclaw, 3)]
    public async Task TheAnimatedLandHasTheQuotedAbilityUntilCleanup(int seats)
    {
        using var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        var land = (Permanent)game.Place(game.Alice, Lavaclaw);
        land.ClearSummoningSickness();
        var animate = Assert.Single(land.Abilities.OfType<ActivatedAbility>());

        game.AddMana(game.Alice, "1BR");
        Assert.True(await game.ActivateAsync(game.Alice, animate));
        await game.ResolveAsync();

        Assert.True(CurrentCharacteristics.HasType(land, CardType.Land));
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Creature));
        Assert.Equal((2, 2), (land.GetEffectivePower(), land.GetEffectiveToughness()));
        var pump = Assert.Single(land.Abilities.OfType<ActivatedAbility>(), a => a.Label == Quoted);

        game.Script(game.Alice).QueueX(3);
        game.AddMana(game.Alice, "3");
        Assert.True(await game.ActivateAsync(game.Alice, pump));
        await game.ResolveAsync();
        Assert.Equal((5, 2), (land.GetEffectivePower(), land.GetEffectiveToughness()));

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        Assert.False(CurrentCharacteristics.HasType(land, CardType.Creature));
        Assert.DoesNotContain(land.Abilities.OfType<ActivatedAbility>(), a => a.Label == Quoted);
    }

    [Fact]
    public async Task TheClientBotSavesThePumpForCombatAndSpendsTheAvailableManaOnce()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var land = (Permanent)game.Place(you, Lavaclaw);
        land.ClearSummoningSickness();
        game.AddMana(you, "1BR");
        Assert.True(await game.ActivateAsync(you, Assert.Single(land.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        foreach (var name in new[] { "Mountain", "Swamp", "Forest", "Forest", "Forest", "Forest", "Forest" })
            game.Place(you, name);
        var activated = game.Record<AbilityActivatedEvent>();
        game.SetAgent(you, new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: 15, Strategy: "heuristic")));
        await game.ResolveAsync();
        Assert.Empty(activated);
        Assert.False(land.IsTapped);

        game.SetTurn(you, StepStateType.DeclareBlockers);
        using (game.Game.EnterScope())
        {
            LiveAttack.Declare(you, game.Bob, land);
            land.Tap();
        }
        await game.ResolveAsync();
        Assert.Equal(7, Assert.IsAssignableFrom<ActivatedAbility>(Assert.Single(activated).Ability).AnnouncedX);
        Assert.Equal(9, land.GetEffectivePower());
    }

    [Fact]
    public async Task EachAnimationGivesAnInstanceOfItsOwn()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, Lavaclaw);
        var animate = Assert.Single(land.Abilities.OfType<ActivatedAbility>());

        for (var i = 0; i < 2; i++)
        {
            game.AddMana(game.Alice, "1BR");
            Assert.True(await game.ActivateAsync(game.Alice, animate));
            await game.ResolveAsync();
        }

        Assert.Equal(2, land.Abilities.OfType<ActivatedAbility>().Count(a => a.Label == Quoted));
    }
}
