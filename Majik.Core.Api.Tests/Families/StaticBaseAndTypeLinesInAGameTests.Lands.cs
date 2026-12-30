using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticBaseAndTypeLinesInAGameTests
{
    internal static CardSubtype[] BasicLandTypesIn(string line)
    {
        if (line.Contains("every basic land type", StringComparison.Ordinal)) return [.. BasicLandManaColors.Types];
        var words = line.Split([' ', '.', ','], StringSplitOptions.RemoveEmptyEntries);
        return [.. BasicLandManaColors.Types.Where(type => words.Contains(type.ToString()) || words.Contains(type + "s"))];
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SwampbendersCountsLandsItsOwnStaticGivesTheType(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Plains");
        game.Place(game.Bob, "Island");
        game.Place(game.Bob, "Swamp");
        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Swampbenders", "4GG");
        await game.ResolveAsync();
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((3, 3));
        source.ChangeController(game.Bob);
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((2, 2));
    }

    private static async Task PlayAllColors(string? name, FoundLine line)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        game.SetTurn(game.Alice);
        var own = (Permanent)game.Place(game.Alice, "Sol Ring");
        var opposing = (Permanent)game.Place(game.Bob, "Savannah Lions");
        var arbor = (Permanent)game.Place(game.Alice, "Dryad Arbor");
        var fixture = CardDefinition.Enchantment("Color fixture", "{1}").WithAbility(Family.Define(line.Reading)!.Value.Single());
        var source = (Permanent)(name is null ? game.Place(game.Alice, DefinitionBuild.Build(fixture.Build(), game.Alice))
            : await ScenarioKit.Cast(game, game.Alice, name, "GGGG"));
        await game.ResolveAsync();
        ManaColor[] all = [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green];
        own.GetEffectiveColors().Should().BeEquivalentTo(all);
        opposing.GetEffectiveColors().Should().Equal(ManaColor.White);
        arbor.GetEffectiveColors().Should().Equal(ManaColor.Green);

        source.ChangeController(game.Bob);
        own.GetEffectiveColors().Should().BeEmpty();
        opposing.GetEffectiveColors().Should().BeEquivalentTo(all);
        game.Leave(source, ZoneType.Exile);
        opposing.GetEffectiveColors().Should().Equal(ManaColor.White);
    }

    private static async Task PlayLandChange(string? name, FoundLine line)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        game.SetTurn(game.Alice);
        var own = (Permanent)game.Place(game.Alice, "Bayou");
        var opposing = (Permanent)game.Place(game.Bob, "Bayou");
        var bystanders = game.Players.Skip(2).Select(seat => (Permanent)game.Place(seat, "Bayou")).ToArray();
        var basic = (Permanent)game.Place(game.Alice, "Plains");
        var arbor = (Permanent)game.Place(game.Alice, "Dryad Arbor");
        var nonland = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        game.Services.Effects.Register(AbilityEffects.Grant(arbor, "Flying"));

        var text = line.Text;
        var attached = text.StartsWith("Enchanted land is ", StringComparison.Ordinal);
        var controlled = text.StartsWith("Lands you control are ", StringComparison.Ordinal);
        var nonbasic = text.StartsWith("Nonbasic lands are ", StringComparison.Ordinal);
        var additive = text.Contains(" in addition to ", StringComparison.Ordinal);
        var expected = BasicLandTypesIn(text);
        expected.Should().NotBeEmpty();

        Permanent source;
        if (name is null)
        {
            var fixture = CardDefinition.Enchantment("Land type fixture", "{1}");
            if (attached)
                fixture.WithSubtypes(CardSubtype.Aura).WithAbility(new EnchantCreatureFamily.EnchantCreatureDef(
                    EnchantCreatureFamily.Host.Land));
            source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(
                fixture.WithAbility(Family.Define(line.Reading)!.Value.Single()).Build(), game.Alice));
            if (attached) source.AttachTo(opposing);
        }
        else
        {
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            if (row.ManaCost is null or "")
            {
                var land = game.Place(game.Alice, name, ZoneType.Hand);
                (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land))).Should().BeTrue();
                source = (Permanent)land;
            }
            else
            {
                var hand = game.Alice.Zones.Hand.CardsView.Count;
                // The only hybrid cost in this form has green in every symbol.
                var cost = row.ManaCost.Contains('/', StringComparison.Ordinal) ? "GGGG" : SpellLines.Mana(row.ManaCost);
                source = (Permanent)await ScenarioKit.Cast(game, game.Alice, name, cost, attached ? [opposing] : []);
                await game.ResolveAsync();
                if (row.OracleText!.Contains("When this Aura enters, draw a card.", StringComparison.Ordinal))
                    game.Alice.Zones.Hand.CardsView.Count.Should().Be(hand + 1);
            }
        }
        source.Zone.Should().Be(ZoneType.Battlefield);
        if (attached) source.AttachedTo.Should().BeSameAs(opposing);
        if (CurrentCharacteristics.HasType(source, CardType.Land)) Check(source, true);
        Check(own, !attached, CardSubtype.Forest, CardSubtype.Swamp);
        Check(opposing, !controlled, CardSubtype.Forest, CardSubtype.Swamp);
        foreach (var other in bystanders) Check(other, !attached && !controlled, CardSubtype.Forest, CardSubtype.Swamp);
        Check(basic, !attached && !nonbasic, CardSubtype.Plains);
        Check(arbor, !attached, CardSubtype.Dryad, CardSubtype.Forest);
        CurrentCharacteristics.HasType(arbor, CardType.Creature).Should().BeTrue();
        CurrentCharacteristics.HasType(arbor, CardType.Land).Should().BeTrue();
        arbor.HasEffectiveKeyword("Flying").Should().BeTrue();
        CurrentCharacteristics.Subtypes(nonland).Should().NotContain(type => BasicLandManaColors.IsBasicLandSubtype(type));
        basic.HasEffectiveSupertype(CardSupertype.Basic).Should().BeTrue();

        if (controlled)
        {
            source.ChangeController(game.Bob);
            Check(own, false, CardSubtype.Forest, CardSubtype.Swamp);
            Check(opposing, true, CardSubtype.Forest, CardSubtype.Swamp);
        }

        var payable = !attached ? own : opposing;
        var payer = payable.Controller!;
        game.SetTurn(payer);
        var abilities = Payment.AbilitiesOf(payable, game.Services.Effects);
        var payment = abilities.First();
        (await game.ActAsync(payer, new PriorityAction.ActivateManaAbility(payable, payment))).Should().BeTrue();
        payable.IsTapped.Should().BeTrue();

        if (attached)
        {
            source.AttachTo(own);
            Check(own, true, CardSubtype.Forest, CardSubtype.Swamp);
            Check(opposing, false, CardSubtype.Forest, CardSubtype.Swamp);
        }

        game.Leave(source, ZoneType.Exile);
        Check(own, false, CardSubtype.Forest, CardSubtype.Swamp);
        Check(opposing, false, CardSubtype.Forest, CardSubtype.Swamp);
        foreach (var other in bystanders) Check(other, false, CardSubtype.Forest, CardSubtype.Swamp);
        Check(basic, false, CardSubtype.Plains);
        Check(arbor, false, CardSubtype.Dryad, CardSubtype.Forest);

        void Check(Permanent land, bool affected, params CardSubtype[] printed)
        {
            var types = !affected ? printed : additive ? printed.Union(expected)
                : printed.Where(type => !LandSubtypes.IsLandType(type)).Concat(expected);
            var subtypes = types.ToArray();
            CurrentCharacteristics.Subtypes(land).Should().BeEquivalentTo(subtypes);
            game.Services.Effects.Compute(land).Subtypes.Should().BeEquivalentTo(subtypes);
            var symbols = subtypes.Where(BasicLandManaColors.IsBasicLandSubtype).Select(type => BasicLandManaColors.Map[type]);
            Payment.AbilitiesOf(land, game.Services.Effects).Select(ability => ability.ManaGenerated.ToString())
                .Should().BeEquivalentTo(symbols);
        }
    }
}
