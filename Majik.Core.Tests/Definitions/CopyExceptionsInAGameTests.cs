using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>
/// CR 707.9, 608.2h — the copy exceptions of a definition in real games: what a token copy and a permanent that becomes
/// a copy take, and copy onward.
/// </summary>
public sealed class CopyExceptionsInAGameTests : IDisposable
{
    private readonly TestGame _game = new();
    private Player Alice => _game.Alice;

    public void Dispose() => _game.Dispose();

    private static readonly CopyExceptionsDef Legendary = new(AddSupertypes: Seq.Of(CardSupertype.Legendary));

    private static readonly CopyExceptionsDef LegendaryDragon = new(
        Name: "Fixture Name",
        PowerToughness: (4, 4),
        AddTypes: Seq.Of(CardType.Creature),
        AddSubtypes: Seq.Of(CardSubtype.Dragon),
        AddSupertypes: Seq.Of(CardSupertype.Legendary),
        AddKeywords: Seq.Of("Flying"));

    private Creature Place(string name, int power = 2, int toughness = 2, params CardSupertype[] supertypes)
    {
        var card = new Creature(name, "{1}{G}", power, toughness, supertypes: supertypes, subtypes: [CardSubtype.Bear]);
        card.SetOwner(Alice);
        card.SetController(Alice);
        return _game.Place(Alice, card);
    }

    // The token the definition's activated ability makes of the target.
    private async Task<Permanent> TokenCopy(Permanent target, CopyExceptionsDef? except)
    {
        var maker = (Creature)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Copier", "{U}", 1, 1)
                .Activated(static c => c.Mana("{0}"), static t => t.Target("target permanent"),
                    new EffectDef.CreateTokenCopies(new CopiedObject.Target(0), new QuantityDef.Fixed(1), except))
                .Build(), Alice);
        _game.Place(Alice, maker);
        _game.SetTurn(Alice);
        (await _game.ActivateAsync(Alice, maker.Abilities.OfType<ActivatedAbility>().Single(), target)).Should().BeTrue();
        await _game.ResolveAsync();
        return Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(card => card.IsToken);
    }

    private void ShouldBeTheException(Permanent copy)
    {
        var values = (CreatureCharacteristics)_game.Services.Effects.Compute(copy);
        values.Name.Should().Be("Fixture Name");
        (values.Power, values.Toughness).Should().Be((4, 4));
        values.Types.Should().Contain(CardType.Creature);
        values.Subtypes.Should().BeEquivalentTo([CardSubtype.Bear, CardSubtype.Dragon]);
        values.Supertypes.Should().BeEquivalentTo([CardSupertype.Legendary]);
        copy.HasEffectiveKeyword("Flying").Should().BeTrue();
    }

    [Fact]
    public async Task ATokenCopy_HasEveryException()
    {
        var bear = Place("Fixture Bear");

        ShouldBeTheException(await TokenCopy(bear, LegendaryDragon));

        bear.Power.Should().Be(2, "the source is not changed");
        _game.Services.Effects.Compute(bear).Name.Should().Be("Fixture Bear");
    }

    [Fact]
    public async Task ACopyOfACopy_KeepsTheExceptions()
    {
        var token = await TokenCopy(Place("Fixture Bear"), LegendaryDragon);
        var second = Place("Fixture Recipient", 1, 1);

        CopyEffects.RegisterCopy(_game.Services.Effects, second, token);
        var third = TokenFactory.CreateCopies(second, _game.Bob).Single();

        ShouldBeTheException(second);
        ShouldBeTheException(third);
    }

    [Fact]
    public void APermanentThatBecomesACopy_HasTheAddedSupertype_UntilTheCopyEnds()
    {
        var donor = Place("Fixture Bear");
        var recipient = Place("Fixture Recipient", 1, 1);

        CopyEffects.RegisterCopy(_game.Services.Effects, recipient, donor, expiresAtEndOfTurn: true,
            except: LegendaryDragon.ToExceptions());
        ShouldBeTheException(recipient);
        _game.Services.Effects.ExpireEndOfTurn();

        _game.Services.Effects.Compute(recipient).Name.Should().Be("Fixture Recipient");
        _game.Services.Effects.Compute(recipient).Supertypes.Should().BeEmpty();
    }

    [Fact]
    public async Task AddingASupertypeItAlreadyHas_GivesOneLegendary()
    {
        // The source is Bob's, so the legend rule (CR 704.5j) leaves both.
        var bear = Place("Fixture Legend", 2, 2, CardSupertype.Legendary);
        _game.Leave(bear, ZoneType.Exile);
        bear.SetOwner(_game.Bob);
        bear.SetController(_game.Bob);
        _game.Place(_game.Bob, bear);

        var token = await TokenCopy(bear, Legendary);

        _game.Services.Effects.Compute(token).Supertypes.Should().BeEquivalentTo([CardSupertype.Legendary]);
        token.Supertypes.Count(type => type == CardSupertype.Legendary).Should().Be(1);
    }

    // A token built as its printed card is built takes the exceptions' supertypes too.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATokenCopyOfAPrintedCard_HasTheSupertypesTheExceptionsLeave(bool remove)
    {
        var builder = CardDefinition.Creature("Fixture Printed", "{2}{G}", 2, 2);
        if (remove) builder = builder.WithSupertype(CardSupertype.Legendary);
        var definition = builder.Build();
        var source = (Creature)DefinitionBuild.Build(definition, _game.Bob);
        _game.Place(_game.Bob, source);
        var except = remove
            ? new CopyExceptionsDef(RemoveSupertypes: Seq.Of(CardSupertype.Legendary)) : Legendary;

        var token = await TokenCopy(source, except);

        token.HasSupertype(CardSupertype.Legendary).Should().Be(!remove);
        _game.Services.Effects.Compute(token).Supertypes.Contains(CardSupertype.Legendary).Should().Be(!remove);
        source.HasSupertype(CardSupertype.Legendary).Should().Be(remove);
    }

    [Fact]
    public async Task ATokenCopyWithNoExceptions_IsThePlainCopy()
    {
        var token = await TokenCopy(Place("Fixture Bear"), null);

        var values = _game.Services.Effects.Compute(token);
        values.Name.Should().Be("Fixture Bear");
        values.Supertypes.Should().BeEmpty();
    }

    // CR 608.2h: the source left, and its card came back as another object, before the copy effect was made.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACopyOfASourceThatLeft_UsesItsLastKnownCopiableValues(bool returned)
    {
        var dragon = new Creature("Fixture Dragon", "{4}{R}", 5, 5, subtypes: [CardSubtype.Dragon]);
        dragon.SetOwner(Alice);
        dragon.SetController(Alice);
        _game.Place(Alice, dragon);
        var source = Place("Fixture Shapeshifter", 1, 1);
        CopyEffects.RegisterCopy(_game.Services.Effects, source, dragon);
        var reference = source.Ref;
        _game.Leave(source, ZoneType.Exile);
        if (returned)
        {
            using var scope = _game.Game.EnterScope();
            _game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, Alice);
        }
        var recipient = Place("Fixture Recipient", 1, 1);

        CopyEffects.RegisterCopy(_game.Services.Effects, recipient, source, except: Legendary.ToExceptions(),
            sourceObject: reference);

        var values = (CreatureCharacteristics)_game.Services.Effects.Compute(recipient);
        values.Name.Should().Be("Fixture Dragon");
        (values.Power, values.Toughness).Should().Be((5, 5));
        values.Subtypes.Should().BeEquivalentTo([CardSubtype.Dragon]);
        values.Supertypes.Should().BeEquivalentTo([CardSupertype.Legendary]);
    }

    // CR 608.2h: a departed source that was a copy of an ability-less permanent has no ability, whatever its card prints.
    [Fact]
    public void ACopyOfASourceThatLeft_DoesNotReadTheAbilitiesOfItsCard()
    {
        var vanilla = Place("Fixture Vanilla");
        var source = (Creature)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Pumper", "{R}", 1, 1)
                .Activated(static c => c.Mana("{0}"), static t => { },
                    EffectDef.Pump(new Affected.ThisObject(), QuantityDef.Of(1), QuantityDef.Of(0)))
                .Build(), Alice);
        _game.Place(Alice, source);
        CopyEffects.RegisterCopy(_game.Services.Effects, source, vanilla);
        var reference = source.Ref;
        _game.Leave(source, ZoneType.Exile);
        var recipient = Place("Fixture Recipient", 1, 1);

        CopyEffects.RegisterCopy(_game.Services.Effects, recipient, source, sourceObject: reference);

        _game.Services.Effects.Compute(recipient).Name.Should().Be("Fixture Vanilla");
        recipient.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
    }
}
