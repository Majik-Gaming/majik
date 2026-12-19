using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class DestroyCreatureWithTokenInAGameTests
{
    private const string Rapid = "Rapid Hybridization";
    private const string Pongify = "Pongify";

    [Theory]
    [InlineData(Rapid, false)]
    [InlineData(Rapid, true)]
    [InlineData(Pongify, false)]
    [InlineData(Pongify, true)]
    [Validates(Rapid, 1)]
    [Validates(Pongify, 1)]
    public async Task DestroysDespiteRegeneration_AndTheCurrentControllerCreatesTheToken(string name, bool fourSeats)
    {
        var extra = fourSeats ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra, playersGame: true);
        var target = (Permanent)game.Place(game.Bob, "River Boa");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var moved = game.Record<CardMovedEvent>();
        game.AddMana(game.Alice, "U");
        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();

        var recipient = game.Players.Last();
        if (fourSeats)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Effects.Register(ControlEffects.Gain(target, recipient));
        }
        target.Controller.Should().BeSameAs(recipient);
        var regenerate = target.Abilities.OfType<IActivatedAbility>().Single(ability => ability is not IManaAbility);
        game.AddMana(recipient, "G");
        (await game.ActivateAsync(recipient, regenerate)).Should().BeTrue();
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Graveyard, "the spell's destruction cannot be regenerated");
        game.Bob.Zones.Graveyard.GetCards().Should().Contain(target);
        var token = AssertToken(game, name, recipient);
        moved.Select(entry => entry.Card).Should().ContainInOrder(target, token);
        moved.Should().ContainSingle(entry => entry.Card == token && entry.ToZone == ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(Rapid)]
    [InlineData(Pongify)]
    public async Task AnIndestructibleTargetSurvives_AndItsControllerStillCreatesTheToken(string name)
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, "Darksteel Myr");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        target.HasEffectiveKeyword("Indestructible").Should().BeTrue();
        game.AddMana(game.Alice, "U");

        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Battlefield);
        AssertToken(game, name, game.Bob);
    }

    [Theory]
    [InlineData(Rapid, false)]
    [InlineData(Rapid, true)]
    [InlineData(Pongify, false)]
    [InlineData(Pongify, true)]
    public async Task Replacement_CanPreventOrRedirectTheSingleToken(string name, bool redirect)
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => intent.Controller == game.Bob,
            (intent, _) => redirect ? intent with { Controller = game.Alice } : intent with { Count = 0 },
            oneShot: true));
        game.AddMana(game.Alice, "U");

        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Graveyard);
        if (redirect)
            AssertToken(game, name, game.Alice);
        else
            Tokens(game).Should().BeEmpty();
    }

    [Theory]
    [InlineData(Rapid)]
    [InlineData(Pongify)]
    public async Task ATargetThatLeavesBeforeResolution_ProducesNoToken(string name)
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var unsummon = game.Place(game.Bob, "Unsummon", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();
        game.AddMana(game.Alice, "U");
        game.AddMana(game.Bob, "U");

        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();
        (await game.CastAsync(game.Bob, unsummon, target)).Should().BeTrue();
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Hand);
        countered.Should().ContainSingle().Which.Reason.Should().Be(SpellCounterReason.AllTargetsIllegal, "CR 608.2b");
        Tokens(game).Should().BeEmpty();
    }

    private static Creature AssertToken(TestGame game, string spell, Player recipient)
    {
        var token = Tokens(game).Should().ContainSingle().Which;
        token.Owner.Should().BeSameAs(recipient);
        token.Controller.Should().BeSameAs(recipient);
        (token.Power, token.Toughness).Should().Be((3, 3));
        CardColors.GetColors(token).Should().Equal(ManaColor.Green);
        token.Name.Should().Be(spell == Rapid ? "Frog Lizard Token" : "Ape Token");
        token.Subtypes.Should().Equal(spell == Rapid ? [CardSubtype.Frog, CardSubtype.Lizard] : [CardSubtype.Ape]);
        return token;
    }

    private static IEnumerable<Creature> Tokens(TestGame game) =>
        game.Players.SelectMany(player => player.Zones.Battlefield.GetCards()).OfType<Creature>().Where(card => card.IsToken);
}
