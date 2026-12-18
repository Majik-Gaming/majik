using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Agatha's Soul Cauldron hands a creature the activated abilities of the cards exiled with it, as its own
/// (CR 613.1f, 607.2a). A card that prints "{T}: Add one mana of any color in your commander's color identity." hands
/// over that mana ability, and it reads the commanders of whoever controls the creature (CR 903.4, 109.5).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class CommanderIdentityGrantedTests
{
    private const string Clause = "{T}: Add one mana of any color in your commander's color identity.";

    private static string Usable(TestGame game, Permanent source)
    {
        using var scope = game.Game.EnterScope();
        var colors = source.Abilities.OfType<ManaAbility>().Where(a => a.CanActivate() && !a.ManaGenerated.IsZero)
            .Select(a => a.ManaGenerated.ToBraceString().Trim('{', '}'));
        return string.Concat("WUBRG".Where(c => colors.Contains(c.ToString())));
    }

    private static Permanent Bearer(TestGame game, Player controller, string text)
    {
        var bearer = (Permanent)game.Place(controller, "Grizzly Bears");
        bearer.ClearSummoningSickness();
        var imprinted = game.Place(controller, "Grizzly Bears", ZoneType.Exile);
        var cauldron = game.Place(controller, "Sol Ring");
        foreach (var ability in GrantedActivatedAbilities.For([imprinted], bearer, controller, cauldron,
                     name => new CardEntity { Name = name, OracleText = text }))
            bearer.AddAbility(ability);
        return bearer;
    }

    [Fact]
    public void AnImprintedClause_IsTheBearersAbility_ReadingItsControllersCommander_AndAnotherAfterAControlChange()
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new(Commanders: ["Aurelia, the Warleader"]), bob: new(Commanders: ["Tasigur, the Golden Fang"]));
        var bearer = Bearer(game, game.Alice, Clause);

        Usable(game, bearer).Should().Be("WR");

        game.Services.Effects.Register(ControlEffects.Gain(bearer, game.Bob));
        bearer.ClearSummoningSickness();
        Usable(game, bearer).Should().Be("UBG", "the new controller's commander decides (CR 109.5)");
    }

    [Fact]
    public void AnImprintedClauseWithNoCommander_GrantsAnAbilityThatMakesNoMana()
    {
        // A game of another format: every seat of a Commander game has a commander (CR 903.3).
        using var game = new TestGame();
        var bearer = Bearer(game, game.Alice, Clause);

        Usable(game, bearer).Should().BeEmpty();
        using var scope = game.Game.EnterScope();
        bearer.Abilities.OfType<ManaAbility>().Should().ContainSingle(a => a.ManaGenerated.IsZero && a.CanActivate());
    }

    [Theory]
    [InlineData("{1}, {T}: Add one mana of any color in your commander's color identity.")]
    [InlineData("{T}: Add {C}.")]
    [InlineData("Creatures you control have \"" + Clause + "\"")]
    public void AnotherLine_GrantsNoIdentityMana(string text)
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new(Commanders: ["Aurelia, the Warleader"]), bob: new(Commanders: ["Tasigur, the Golden Fang"]));
        var bearer = Bearer(game, game.Alice, text);

        Usable(game, bearer).Should().NotContainAny("W", "U", "B", "R", "G");
    }
}
