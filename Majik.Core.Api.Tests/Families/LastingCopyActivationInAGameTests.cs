using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A permanent that becomes a copy of an artifact with no duration, by an activation whose X is the artifact's mana
/// value (CR 107.3a, 601.2b, 602.1, 608.2b, 611.2a, 613.2a, 707.2).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(LastingCopyActivationFamily.FamilyName)]
public sealed class LastingCopyActivationInAGameTests
{
    private const string Gardens = "The Mycosynth Gardens";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => card.Name == Gardens;

    public static IPlaysLine LineGame => CardLineGame.OfCard(
        _ => new LastingCopyActivationInAGameTests().ItBecomesTheArtifactAndStaysSoPastCleanup(2),
        canPlay: name => name == Gardens);

    private static TestGame Table(int seats)
    {
        var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        game.SetTurn(game.Alice);
        return game;
    }

    private static ActivatedAbility Copy(Permanent gardens) => gardens.Abilities.OfType<ActivatedAbility>().Single();

    private static Task<bool> Activate(TestGame game, Permanent gardens, int x, Permanent target)
    {
        game.AddMana(game.Alice, "WWUUBB");
        game.Script(game.Alice).QueueX(x);
        return game.ActivateAsync(game.Alice, Copy(gardens), target);
    }

    private static void IsMindStone(TestGame game, Permanent gardens)
    {
        CurrentCharacteristics.HasType(gardens, CardType.Artifact).Should().BeTrue();
        CurrentCharacteristics.HasType(gardens, CardType.Land).Should().BeFalse("the copy is what Mind Stone is (CR 707.2)");
        var mana = gardens.Abilities.OfType<ManaAbility>().Should().ContainSingle().Subject;
        mana.Source.Should().BeSameAs(gardens);
        mana.ExtraCost.Should().BeNull();
        mana.ManaGenerated.Colorless.Should().Be(1);
        EffectiveManaAbilities.For(gardens, game.Services.Effects, game.Alice).Should().ContainSingle().Which.Should().BeSameAs(mana);
    }

    private static void IsItself(Permanent gardens)
    {
        CurrentCharacteristics.HasType(gardens, CardType.Land).Should().BeTrue();
        CurrentCharacteristics.HasType(gardens, CardType.Artifact).Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ItBecomesTheArtifactAndStaysSoPastCleanup(int seats)
    {
        using var game = Table(seats);
        var gardens = (Permanent)game.Place(game.Alice, Gardens);
        var stone = (Permanent)game.Place(game.Alice, "Mind Stone");

        (await Activate(game, gardens, x: 2, stone)).Should().BeTrue();
        gardens.IsTapped.Should().BeTrue("the ability costs {X}, {T} (CR 602.2b)");
        game.Alice.ManaPool.Total.Should().Be(4, "X was two");
        await game.ResolveAsync();
        IsMindStone(game, gardens);
        gardens.IsTapped.Should().BeTrue("becoming a copy does not untap the permanent (CR 707.2)");

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        game.Leave(stone, ZoneType.Graveyard);
        IsMindStone(game, gardens);

        game.Leave(gardens, ZoneType.Hand);
        IsItself(gardens);
    }

    [Theory]
    [InlineData("Mind Stone", true)]
    [InlineData("Grizzly Bears", false)]
    public async Task OnlyAnArtifactYouControlWithManaValueXIsATarget(string name, bool anOpponents)
    {
        using var game = Table(2);
        var gardens = (Permanent)game.Place(game.Alice, Gardens);
        var target = (Permanent)game.Place(anOpponents ? game.Bob : game.Alice, name);

        (await Activate(game, gardens, x: 2, target)).Should().BeFalse();
        IsItself(gardens);
    }

    // The script names the Sol Ring: with X announced as 2 it is no legal answer (CR 115.1, 601.2c), which the engine records.
    [Fact]
    [ExpectsContainedFault]
    public async Task AnArtifactOfAnotherManaValue_IsNotATarget()
    {
        using var game = Table(2);
        var gardens = (Permanent)game.Place(game.Alice, Gardens);
        var ring = (Permanent)game.Place(game.Alice, "Sol Ring");

        await Activate(game, gardens, x: 2, ring);
        await game.ResolveAsync();

        IsItself(gardens);
    }

    [Fact]
    public async Task TheTargetMustStillHaveTheAnnouncedManaValueWhenTheAbilityResolves()
    {
        using var game = Table(4);
        var gardens = (Permanent)game.Place(game.Alice, Gardens);
        var stone = (Permanent)game.Place(game.Alice, "Mind Stone");
        var ring = (Permanent)game.Place(game.Alice, "Sol Ring");
        (await Activate(game, gardens, x: 2, stone)).Should().BeTrue();

        // CR 608.2b, 707.2. Same object, now with mana value one.
        using (game.Game.EnterScope())
            CopyEffects.RegisterCopy(game.Services.Effects, stone, ring, expiresAtEndOfTurn: true);
        await game.ResolveAsync();

        IsItself(gardens);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheTargetOrTheLandLeavesInResponse_NothingCopies(bool theLandLeaves)
    {
        using var game = Table(2);
        var gardens = (Permanent)game.Place(game.Alice, Gardens);
        var stone = (Permanent)game.Place(game.Alice, "Mind Stone");
        (await Activate(game, gardens, x: 2, stone)).Should().BeTrue();

        game.Leave(theLandLeaves ? gardens : stone, ZoneType.Hand);
        await game.ResolveAsync();

        IsItself(gardens);
    }
}
