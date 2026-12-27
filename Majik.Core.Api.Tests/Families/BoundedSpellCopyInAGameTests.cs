using FluentAssertions;
using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed partial class BoundedSpellCopyInAGameTests
{
    internal const string Instruction = "copy target instant or sorcery spell with mana value 4 or less. You may choose new targets for the copy";
    private const string SplitCard = "Expansion // Explosion";
    private const string Fixture = "Expansion face fixture";

    [Fact]
    public void ThePrintedFaceRoundTripsWhileTheSplitCardRemainsGated()
    {
        var row = ExpansionFace();
        var family = new InstructionSpellFamily();
        var reading = family.Read(row, row.OracleText!);
        reading.Should().NotBeNull();
        reading!.Parameters.Should().Be($"copy-target-spell;{Instruction}");
        family.TryRender(reading).Should().Be(row.OracleText);
        var generated = DefinitionGenerator.Generate(row).Card;
        generated.Should().NotBeNull();
        DefinitionSource.Write(generated!).Should().Contain("SpellManaValueAtMost(4)");
        CardImplementation.RefusalOf(SplitCard).Should().NotBeNull();
    }

    [Theory]
    [InlineData("Copy target instant or sorcery spell with mana value X or less.")]
    [InlineData("Copy target instant or sorcery spell with mana value 4 or greater.")]
    [InlineData("Copy target instant or sorcery spell with mana value 4.")]
    [InlineData("Copy target creature spell with mana value 4 or less.")]
    [InlineData("Copy target instant or sorcery spell with mana value 4 or less you control.")]
    [InlineData("Copy target instant or sorcery spell with mana value 4 or less, then return it to its owner's hand.")]
    public void OtherSelectorsAndBoundedReturnAreOutsideTheRows(string text) =>
        new InstructionSpellFamily().Read(ExpansionFace(text), text).Should().BeNull();

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 47)]
    public async Task ACopyOfferChecksBothKindAndAnnouncedManaValue(int seats, int intervening)
    {
        using var game = Table(seats);
        var copier = HoldCopyInstruction(game);
        var foe = game.Players[^1];
        game.SetTurn(foe);
        var creature = await CannotBeCounteredGames.Cast(game, foe, game.Place(foe, "Hill Giant", ZoneType.Hand), "3R");
        var eligible = await CastXInstant(game, 3);
        var aboveBound = await CastXInstant(game, 4);
        for (var i = 0; i < intervening; i++) await CastXInstant(game, 4);

        var spec = copier.Definition!.Faces[0].Spell!.Targets.Single();
        var context = game.Context(game.Alice);
        var chooser = new TargetChooser(game.Alice, copier);
        TargetEvaluator.StillLegal(spec, eligible, context, chooser).Should().BeTrue();
        TargetEvaluator.StillLegal(spec, aboveBound, context, chooser).Should().BeFalse();
        TargetEvaluator.StillLegal(spec, creature, context, chooser).Should().BeFalse();
        await CannotBeCounteredGames.Cast(game, game.Alice, copier, "UR", eligible);
        var request = game.Script(game.Alice).TargetRequestsSeen[^1];
        request.LegalCandidates.Should().Equal(eligible);
        var decision = new ChooseTargets(game.Alice, new DecisionContext(DecisionReason.Targets, request.Description), request);
        decision.Check([aboveBound]).IsLegal.Should().BeFalse();
        game.Script(game.Alice).QueueTargets([foe]);
        var copies = game.Record<SpellCopiedEvent>();
        await ResolveTop(game);

        var copy = copies.Should().ContainSingle().Which.Spell.Should().BeOfType<Spell>().Subject;
        copy.ChosenX.Should().Be(3);
        copy.ChosenTargets.Should().Equal(foe);
        eligible.ChosenTargets.Should().Equal(game.Alice);
        await ResolveTop(game);
        foe.LifeTotal.Should().Be(17);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ACopyOnTheStackIsEligibleUntilItLeaves(int seats, bool counterCopy)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        game.SetTurn(foe);
        var original = await CastXInstant(game, 3);
        await ScenarioKit.Cast(game, game.Alice, "Twincast", "UU", original);
        game.Script(game.Alice).QueueTargets([]);
        await ResolveTop(game);
        var firstCopy = (Spell)game.Services.Stack.Top!;
        await ScenarioKit.Cast(game, foe, "Counterspell", "UU", original);
        await ResolveTop(game);

        var copies = game.Record<SpellCopiedEvent>();
        await CannotBeCounteredGames.Cast(game, game.Alice, HoldCopyInstruction(game), "UR", firstCopy);
        if (counterCopy)
            await ScenarioKit.Cast(game, foe, "Counterspell", "UU", firstCopy);
        else
            game.Script(game.Alice).QueueTargets([foe]);
        await game.ResolveAsync();

        copies.Should().HaveCount(counterCopy ? 0 : 1);
        foe.LifeTotal.Should().Be(counterCopy ? 20 : 17);
        game.Alice.LifeTotal.Should().Be(counterCopy ? 20 : 17);
    }

    [Fact]
    public async Task TheBotCopiesTheLegalSpellWhenTheFiveManaSpellWasFree()
    {
        using var game = Table(4);
        var foe = game.Players[^1];
        game.SetTurn(foe);
        var shock = await CannotBeCounteredGames.Cast(game, foe, game.Place(foe, "Shock", ZoneType.Hand), "R", game.Alice);
        var free = (Card)game.Place(foe, "Jace's Ingenuity", ZoneType.Exile);
        ExilePlayPermission.Grant(free, foe, PermittedCastPrice.WithoutPayingItsManaCost);
        var cost = PlayPermissions.Casts(foe, game.Players, foe, 1).Single(way => way.Card == free).Cost;
        (await game.ActAsync(foe, new PriorityAction.CastSpell(free, [], AlternativeCost: cost))).Should().BeTrue();
        var original = (Spell)game.Services.Stack.Top!;
        original.ManaSpent.Total.Should().Be(0);
        SpellManaValue.Of(original).Should().Be(5);
        HoldCopyInstruction(game);
        game.AddMana(game.Alice, "UR");
        var copies = game.Record<SpellCopiedEvent>();
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1));

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        copies.Should().ContainSingle().Which.Spell.Card.Should().BeSameAs(shock.Card);
        game.Alice.LifeTotal.Should().Be(18);
        game.Players.Skip(1).Sum(player => 20 - player.LifeTotal).Should().Be(2);
    }

    [Fact]
    public async Task RetargetingKeepsTheChosenModesAndTheirSlotOrder()
    {
        using var game = Table(4);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueModes([0, 2]);
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Prismari Command", ZoneType.Hand), "1UR", game.Alice, game.Bob);
        await CannotBeCounteredGames.Cast(game, game.Alice, HoldCopyInstruction(game), "UR", original);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        game.Script(game.Alice).QueueTargets([game.Alice]);
        var copies = game.Record<SpellCopiedEvent>();
        await ResolveTop(game);
        await ResolveTop(game);

        copies.Should().ContainSingle().Which.Spell.Should().BeOfType<Spell>().Which.ChosenTargets.Should().Equal(game.Carol, game.Alice);
        game.Carol.LifeTotal.Should().Be(18);
        game.Alice.Zones.Battlefield.GetCards().Should().ContainSingle(card => card.Name == "Treasure Token");
    }

    [Fact]
    public async Task RetargetingMovesTheOriginalDamageShare()
    {
        using var game = Table(4);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueTargets([game.Bob, game.Alice]);
        game.Script(game.Bob).QueueDamageDivision(1, 2);
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Arc Lightning", ZoneType.Hand), "2R");
        await CannotBeCounteredGames.Cast(game, game.Alice, HoldCopyInstruction(game), "UR", original);
        game.Script(game.Alice).QueueTargets([]);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        var copies = game.Record<SpellCopiedEvent>();
        await ResolveTop(game);
        await ResolveTop(game);

        var copy = copies.Should().ContainSingle().Which.Spell.Should().BeOfType<Spell>().Subject;
        copy.ChosenDamageDivision!.Select(share => (share.Target, share.Amount))
            .Should().Equal(((object)game.Bob, 1), ((object)game.Carol, 2));
        game.Bob.LifeTotal.Should().Be(19);
        game.Carol.LifeTotal.Should().Be(18);
        game.Alice.LifeTotal.Should().Be(20);
    }

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray());
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static Card HoldCopyInstruction(TestGame game)
    {
        var result = DefinitionGenerator.Generate(ExpansionFace());
        result.Card.Should().NotBeNull(string.Join(", ", result.Refusals));
        return (Card)game.Place(game.Alice, DefinitionBuild.Build(result.Card!.Definition, game.Alice), ZoneType.Hand);
    }

    private static CardEntity ExpansionFace(string? text = null)
    {
        var face = EmbeddedCardRepository.Shared.GetByName(SplitCard)!.Faces[0];
        return new CardEntity
        {
            Name = Fixture, Layout = "normal", TypeLine = face.TypeLine!, ManaCost = face.ManaCost,
            OracleText = text ?? face.OracleText, IsImplemented = true,
        };
    }

    private static Task<Spell> CastXInstant(TestGame game, int x)
    {
        var caster = game.Players[^1];
        var definition = CardDefinition.Instant("X instant fixture", "{X}{R}")
            .WithSpell(new SpellDef(Seq.Of(TargetSpec.AnyTarget()),
                new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.AnnouncedX))).Build();
        var card = game.Place(caster, DefinitionBuild.Build(definition, caster), ZoneType.Hand);
        game.Script(caster).QueueX(x);
        return CannotBeCounteredGames.Cast(game, caster, card, $"{x}R", game.Alice);
    }

    private static async Task ResolveTop(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
    }
}
