using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ModalTriggeredInAGameTests
{
    private const string Gargaroth = "Elder Gargaroth";

    [Fact]
    public void TheCombatParagraphReadsAndWritesAllThreeOwnedModes()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Gargaroth)!;
        var line = Assert.Single(PrintedLines.Of(card), printed => printed.IsModal);
        var family = new ModalTriggeredLineFamily();
        var read = Assert.IsType<LineReading>(family.Read(card, line));
        family.TryRender(read).Should().Be(line.RecordText);
        family.Uncite(family.Cite(read), card).Should().Be(read);

        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(read)!.Value));
        frame.When.Should().BeOfType<TriggerDef.AttacksOrBlocksSelf>();
        ((IAbilitySourceWriter)family).TryWriteAbility(frame, Gargaroth).Should().NotBeNull();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheCompleteCombatModalCardIsAdmitted(int seats) =>
        CardPlayability.RefusedIn([Gargaroth], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates(Gargaroth, 2, 1)]
    public Task TheBeastModeMakesOneGreenBeast(bool blocks) => PlayCombatMode(0, blocks);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates(Gargaroth, 2, 2)]
    public Task TheLifeModeGainsThreeLife(bool blocks) => PlayCombatMode(1, blocks);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates(Gargaroth, 2, 3)]
    public Task TheDrawModeDrawsACard(bool blocks) => PlayCombatMode(2, blocks);

    [Fact]
    public Task ACopyKeepsTheDrawModeAfterTheSourceDeparts() => PlayCombatMode(2, blocks: true, copy: true);

    [Fact]
    public async Task EnteringAttackingDoesNotAnnounceThePrintedChoice()
    {
        using var game = new TestGame();
        var declared = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        declared.ClearSummoningSickness();
        var source = (Permanent)game.Place(game.Alice, Gargaroth, ZoneType.Hand);
        var triggers = game.Record<TriggeredAbilityTriggeredEvent>();
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using (game.Game.EnterScope())
            LiveAttack.Declare(game.Alice, game.Bob, declared);

        game.PushSpell(game.Alice, new Instant("Combat entry fixture", "{0}"),
            Effect.WithContext("Put a creature onto the battlefield attacking", async context =>
                await EntersAttacking.PutAsync(context, source,
                    () => game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, game.Alice),
                    defender: game.Bob)));
        await game.ResolveAsync();

        CombatStatus.Of(game.Alice)!.AttackingCreatures().Should().Contain(source);
        triggers.Should().NotContain(fired => fired.Ability.Source == source);
    }

    private static async Task PlayCombatMode(int mode, bool blocks, bool copy = false)
    {
        var seat = new TestSeat(Deck: ["Forest", "Mountain", "Plains", "Island", "Swamp"]);
        using var game = new TestGame(seat, seat, carol: blocks ? seat : null, dave: blocks ? seat : null);
        var you = game.Alice;
        var opponent = game.Players[^1];
        var active = blocks ? opponent : you;
        var source = (Permanent)game.Place(you, Gargaroth);
        source.ClearSummoningSickness();
        if (blocks)
        {
            var first = (Permanent)game.Place(opponent, "Grizzly Bears");
            var second = (Permanent)game.Place(opponent, "Glory Seeker");
            first.ClearSummoningSickness();
            second.ClearSummoningSickness();
            game.Services.Effects.Register(RuleEffects.AdditionalBlocksThisTurn(source, 1));
            game.Script(opponent).QueueAttackers(new CombatPlan([new(first, you), new(second, you)]));
            game.Script(you).QueueBlockers(new BlockPlan([new(source, first), new(source, second)]));
        }
        else game.Script(you).QueueAttackers(new CombatPlan([new(source, opponent)]));

        var observed = false;
        var handBefore = 0;
        var lifeBefore = 0;
        game.Script(you).QueueMode(mode);
        game.Script(active).QueuePriorityAt(blocks ? StepStateType.DeclareBlockers : StepStateType.DeclareAttackers, _ =>
        {
            observed = true;
            handBefore = you.Zones.Hand.Count;
            lifeBefore = you.LifeTotal;
            game.Services.Stack.Count.Should().Be(1, "the bearer triggers once per declaration");
            var trigger = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            var entry = game.Services.Stack.TopEntryId!.Value;
            trigger.Controller.Should().BeSameAs(you);
            trigger.SourceObjectOf(entry).Should().Be(source.Ref);
            trigger.ModeOfEntry(entry)!.Value.Choice.Should().Equal(mode);
            if (copy)
            {
                var original = game.Services.Stack.TargetableEntries().OfType<StackEntry>().Single();
                OntoTheStack.CopyTriggeredMode(game.Services.Stack, original, you, game.Services.EventBus);
                game.Leave(source, ZoneType.Exile);
            }
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(active);

        observed.Should().BeTrue();
        you.LifeTotal.Should().Be(lifeBefore + (mode == 1 ? 3 : 0));
        you.Zones.Hand.Count.Should().Be(handBefore + (mode == 2 ? (copy ? 2 : 1) : 0));
        var beasts = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        beasts.Should().HaveCount(mode == 0 ? 1 : 0);
        if (mode == 0)
        {
            var beast = Assert.Single(beasts);
            beast.GetEffectiveSubtypes().Should().Equal(CardSubtype.Beast);
            beast.GetEffectiveColors().Should().Equal(ManaColor.Green);
            (beast.GetEffectivePower(), beast.GetEffectiveToughness()).Should().Be((3, 3));
            beast.IsTapped.Should().BeFalse();
        }
    }
}
