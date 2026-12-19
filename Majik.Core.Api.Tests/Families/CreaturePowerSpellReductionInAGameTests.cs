using FluentAssertions;
using Majik.Core.CardData.MDFCs;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CreaturePowerSpellReductionInAGameTests
{
    private const string Reducer = "Goreclaw, Terror of Qal Sisma";

    [Fact]
    public async Task TheCreatureIsDiscountedAndItsAdventureIsNot()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Reducer);
        var card = game.Place(game.Alice, "Bonecrusher Giant", ZoneType.Hand);
        game.SetTurn(game.Alice);

        var options = CastOptions.Candidates(game.Alice, game.Context(game.Alice))
            .Where(option => ReferenceEquals(option.Card, card)).ToArray();
        options.Single(option => option.Alternative is null).ManaCost.ToBraceString()
            .Should().Be("{R}");
        options.Single(option => option.Alternative is AdventureAlternativeCost).ManaCost.ToBraceString().Should().Be("{1}{R}");
        card.Zone.Should().Be(ZoneType.Hand);

        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Fact]
    public async Task ThePriceStaysLockedWhenGoreclawIsSacrificedForMana()
    {
        using var game = new TestGame();
        var goreclaw = game.Place(game.Alice, Reducer);
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var card = game.Place(game.Alice, "Bonecrusher Giant", ZoneType.Hand);
        game.Script(game.Alice).QueueManaFrom(altar);
        game.SetTurn(game.Alice);

        // CR 601.2f-h. The Altar makes the only mana for the cast after the price locks.
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        goreclaw.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AFaceDownCreaturePaysTheUndiscountedCost()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Reducer);
        var mauler = game.Place(game.Alice, "Sagu Mauler", ZoneType.Hand);
        // The printed card still has its separate Morph implementation refusal (#4859).
        var fixture = CardDefinition.Creature("Fixture Morpher", "{4}{G}{U}", 6, 6)
            .WithAbility(new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{3}{G}{U}"))).Build();
        var castable = game.Place(game.Alice, DefinitionBuild.Build(fixture, game.Alice), ZoneType.Hand);
        game.SetTurn(game.Alice);

        var maulerOptions = CastOptions.Candidates(game.Alice, game.Context(game.Alice))
            .Where(option => ReferenceEquals(option.Card, mauler)).ToArray();
        maulerOptions.Single(option => option.Alternative is null).ManaCost.ToBraceString()
            .Should().Be(ManaCost.Parse("{2}{G}{U}").ToBraceString());
        maulerOptions.Single(option => option.Alternative is FaceDownCastCost).ManaCost.ToBraceString().Should().Be("{3}");

        var faceDown = CastOptions.Candidates(game.Alice, game.Context(game.Alice))
            .Single(option => ReferenceEquals(option.Card, castable) && option.Alternative is FaceDownCastCost);
        game.AddMana(game.Alice, "2");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(castable, [], AlternativeCost: faceDown.Alternative)))
            .Should().BeFalse("a face-down 2/2 costs three mana");
        game.AddMana(game.Alice, "1");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(castable, [], AlternativeCost: faceDown.Alternative)))
            .Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Fact]
    public async Task ACreatureBackFaceUsesItsOwnPrintedPower()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Reducer);
        var front = CardDefinition.Creature("Fixture Scout", "{3}{G}", 2, 2).Build();
        var back = CardDefinition.Creature("Fixture Giant", "{3}{G}", 4, 4).Build();
        var definition = new CardDefinition("Fixture Scout // Fixture Giant", Layout.ModalDfc,
            Seq.Of(front.Faces[0], back.Faces[0]));
        var card = (Card)DefinitionBuild.Build(definition, game.Alice);
        card.MdfcState = new MdfcState("Fixture Scout", "Fixture Giant",
            MdfcFace.Permanent("Fixture Giant", "{3}{G}", [CardType.Creature], [],
                owner =>
                {
                    var face = (Card)DefinitionBuild.Build(back, owner);
                    face.MdfcState = new MdfcState("Fixture Scout", "Fixture Giant");
                    face.MdfcState.TurnBackFaceUpToEnter();
                    return face;
                },
                static (_, _, _, _) => SpellDefinition.Of()));
        game.Place(game.Alice, card, ZoneType.Hand);
        game.SetTurn(game.Alice);
        var options = CastOptions.Candidates(game.Alice, game.Context(game.Alice))
            .Where(option => ReferenceEquals(option.Card, card)).ToArray();

        options.Single(option => option.BackFace != true).ManaCost.ToBraceString().Should().Be("{3}{G}");
        options.Single(option => option.BackFace == true).ManaCost.ToBraceString().Should().Be("{1}{G}");
        card.Name.Should().Be("Fixture Scout");

        game.AddMana(game.Alice, "1G");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], MdfcBackFace: true)))
            .Should().BeTrue("the quoted cost is payable: {0}", string.Join(", ", game.Script(game.Alice).ActionsReversed));
        game.Alice.ManaPool.Total.Should().Be(0);
        game.Services.Stack.Top.Should().BeOfType<Majik.Core.Spells.Spell>().Which.Card.Name.Should().Be("Fixture Giant");
    }

    [Fact]
    public async Task CastingAnOpponentsExiledCreatureReadsTheCastersPowerAndPaysTheQuotedCost()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Reducer);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Forest");
        var card = (Card)game.Place(game.Bob, "Cultivator Colossus", ZoneType.Exile);
        card.GrantRuntimeExileCast(game.Alice, PermittedCastPrice.ItsManaCost);
        game.SetTurn(game.Alice);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent(), game.Services.Stack);
        game.Place(game.Alice, "Forest");
        using (fork.Game.EnterScope())
        {
            var caster = fork.State.PlayerFor(game.Alice);
            var owner = fork.State.PlayerFor(game.Bob);
            var copied = owner.Zones.Exile.GetCards().Single(c => c.InstanceId == card.InstanceId);
            CostReduction.TotalCost(copied, caster, fork.State.Players).ToBraceString()
                .Should().Be("{4}{G}{G}{G}", "the copied caster still controls three lands");
        }

        var option = CastOptions.Candidates(game.Alice, game.Context(game.Alice))
            .Single(candidate => ReferenceEquals(candidate.Card, card));
        option.ManaCost.ToBraceString().Should().Be("{2}{G}{G}{G}");
        card.Owner.Should().BeSameAs(game.Bob);
        card.Zone.Should().Be(ZoneType.Exile);

        game.AddMana(game.Alice, "2GGG");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: option.Alternative)))
            .Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
        card.Zone.Should().Be(ZoneType.Stack);
    }

    [Fact]
    public async Task TheProposedSpellDoesNotCountItselfInTheGraveyard()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Reducer);
        var card = (Card)game.Place(game.Alice, "Mortivore", ZoneType.Graveyard);
        card.GrantRuntimeEscape(exileCount: 3);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.SetTurn(game.Alice);

        string Price() => CastOptions.Candidates(game.Alice, game.Context(game.Alice))
            .Single(candidate => ReferenceEquals(candidate.Card, card)).ManaCost.ToBraceString();

        Price().Should().Be("{2}{B}{B}", "only the three other creature cards count");
        card.Zone.Should().Be(ZoneType.Graveyard);
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        Price().Should().Be("{B}{B}", "now the proposed spell has power four");
        var escape = CastOptions.Candidates(game.Alice, game.Context(game.Alice))
            .Single(candidate => ReferenceEquals(candidate.Card, card)).Alternative;
        game.AddMana(game.Alice, "BB");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: escape)))
            .Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Fact]
    public async Task TheReductionAppliesToTheTotalIncludingCommanderTax()
    {
        using var game = new TestGame(new(Commanders: ["Ghalta, Primal Hunger"]),
            new(Commanders: ["Isamaru, Hound of Konda"]), format: GameFormat.Commander);
        game.Place(game.Alice, Reducer);
        game.SetTurn(game.Alice);
        var commander = game.CommandersOf(game.Alice).Single();

        var option = CastOptions.Candidates(game.Alice, game.Context(game.Alice))
            .Single(candidate => ReferenceEquals(candidate.Card, commander));
        option.ManaCost.ToBraceString().Should().Be("{4}{G}{G}");
        game.AddMana(game.Alice, "4GG");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(commander, [], AlternativeCost: option.Alternative)))
            .Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
        game.Leave(commander, ZoneType.Command);

        CastOptions.Candidates(game.Alice, game.Context(game.Alice))
            .Single(candidate => ReferenceEquals(candidate.Card, commander)).ManaCost.ToBraceString()
            .Should().Be("{6}{G}{G}");
    }
}
