using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class InstructionModeGames
{
    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(4, 0)]
    [InlineData(4, 1)]
    [InlineData(4, 2)]
    public async Task AetherChannelerAnnouncesOnlyTheChosenModesTargets(int seats, int mode)
    {
        const string name = "Aether Channeler";
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Assert.Single(PrintedLines.Of(card), line => line.IsModal);
        var family = new ModalTriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.DefineOn(card, reading)!.Value));
        var modal = Assert.IsType<EffectDef.Modal>(frame.Effect);
        Assert.Empty(modal.Modes[0].Targets);
        Assert.Single(modal.Modes[1].Targets);
        Assert.Empty(modal.Modes[2].Targets);

        var seat = new TestSeat(Deck: ["Island", "Mountain", "Forest"]);
        var generated = DefinitionGenerator.GenerateReplacing(card);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        using var game = new TestGame(seat, seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            definitions: new Dictionary<string, CardDefinition> { [name] = generated.Card!.Definition });
        var target = game.Place(game.Players[^1], "Grizzly Bears");
        var land = game.Place(game.Players[^1], "Forest");
        game.Script(game.Alice).QueueMode(mode);
        if (mode == 1) game.Script(game.Alice).QueueTargets([target]);
        var source = await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();
        Assert.Equal(mode == 1 ? ZoneType.Hand : ZoneType.Battlefield, target.Zone);
        Assert.Equal(mode == 2 ? 1 : 0, game.Alice.Zones.Hand.GetCards().Count());
        Assert.Equal(mode == 0 ? 2 : 1, game.Alice.Zones.Battlefield.GetCards().Count());
        if (mode == 0)
        {
            var bird = Assert.IsType<Creature>(Assert.Single(game.Alice.Zones.Battlefield.GetCards(),
                card => card.Name == "Bird Token"));
            Assert.Equal((1, 1), (bird.BasePower, bird.BaseToughness));
            Assert.True(bird.IsToken && bird.HasSubtype(CardSubtype.Bird) && CombatAbilities.HasKeyword(bird, "Flying"));
            Assert.Contains(ManaColor.White, CardColors.GetColors(bird));
        }
        if (mode == 1)
        {
            var targets = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
            Assert.Equal(1, targets.MinTargets);
            Assert.DoesNotContain(land, targets.LegalCandidates);
            Assert.DoesNotContain(source, targets.LegalCandidates);
            Assert.Contains(target, game.Players[^1].Zones.Hand.GetCards());
        }
        else Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
    }

    [Theory]
    [InlineData("choose up to one", "", 0)]
    [InlineData("choose up to one", "1", 2)]
    [InlineData("choose one or both", "10", 3)]
    [InlineData("choose one or more", "210", 6)]
    [InlineData("choose two", "20", 4)]
    public async Task AModalTriggerResolvesTheAnnouncedNumberOfModes(string choice, string indexes, int life)
    {
        var definition = Fixture(choice, "You gain 1 life.", "You gain 2 life.",
            choice == "choose one or both" ? null : "You gain 3 life.");
        using var game = new TestGame();
        var before = game.Alice.LifeTotal;
        var modes = indexes.Select(index => index - '0').ToArray();
        var entries = game.Record<StackObjectAddedEvent>();
        game.Script(game.Alice).QueueModes(modes);
        await Enter(game, definition);
        await game.ResolveAsync();
        Assert.Equal(modes.Length == 0 ? 0 : 1, entries.Count);
        Assert.Equal(before + life, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUnavailableTargetDoesNotRequireChoosingAMode(bool allUnavailable)
    {
        var definition = Fixture("choose one", "Destroy target enchantment.",
            allUnavailable ? "Destroy target artifact." : "You gain 2 life.");
        using var game = new TestGame();
        var before = game.Alice.LifeTotal;
        await Enter(game, definition);
        await game.ResolveAsync();
        Assert.Equal(before + (allUnavailable ? 0 : 2), game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DreamshackleGeistCanLeaveBothModesUnchosen(int seats)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        game.Place(game.Alice, "Dreamshackle Geist");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var entries = game.Record<StackObjectAddedEvent>();
        game.Script(game.Alice).QueueModes();

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        Assert.Empty(entries);
        Assert.False(target.IsTapped);
        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
    }

    [Fact]
    public async Task AChosenTargetThatLeavesDoesNotFallThroughToAnotherMode()
    {
        var definition = Fixture("choose one", "Destroy target artifact.", "You gain 2 life.");
        using var game = new TestGame();
        var before = game.Alice.LifeTotal;
        var target = game.Place(game.Bob, "Ornithopter");
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var trigger = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            var entry = game.Services.Stack.TopEntryId!.Value;
            Assert.Equal(0, Assert.Single(trigger.ModeOfEntry(entry)!.Value.Choice));
            game.Leave(target, ZoneType.Exile);
            return PriorityAction.Pass;
        });
        await Enter(game, definition);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, target.Zone);
        Assert.Equal(before, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BotsTakeLifeGainWhenTheirOwnArtifactIsTheOnlyRemovalTarget(bool heuristic)
    {
        var definition = Fixture("choose one", "Destroy target artifact.", "You gain 2 life.");
        using var game = new TestGame();
        var before = game.Alice.LifeTotal;
        var artifact = game.Place(game.Alice, "Ornithopter");
        game.SetAgent(game.Alice, heuristic ? new HeuristicBotAgent()
            : new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("Burn", PrioritySearchEnabled: false)));
        await Enter(game, definition);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, artifact.Zone);
        Assert.Equal(before + 2, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task TwoFiringsChooseTheirModesSeparately()
    {
        var definition = Fixture("choose one", "You gain 1 life.", "You gain 2 life.");
        using var game = new TestGame();
        var before = game.Alice.LifeTotal;
        game.Place(game.Alice, "Panharmonicon");
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueMode(1);
        await Enter(game, definition);
        await game.ResolveAsync();
        Assert.Equal(before + 3, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task CopyKeepsBothChosenModesForItsNewController()
    {
        var definition = Fixture("choose two", "You gain 1 life.", "You gain 2 life.", "You gain 3 life.");
        using var game = new TestGame();
        var before = game.Alice.LifeTotal;
        game.Script(game.Alice).QueueModes(2, 0);
        await Enter(game, definition);
        using (game.Game.EnterScope())
        {
            var agents = game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player));
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice, agents, game.Context());
            var stack = game.Services.Stack;
            var original = Assert.IsType<StackEntry>(Assert.Single(stack.TargetableEntries()));
            var copy = OntoTheStack.CopyTriggeredMode(stack, original, game.Bob, game.Services.EventBus);
            Assert.Equal(new[] { 2, 0 }, copy.ModeOfEntry(stack.TopEntryId!.Value)!.Value.Choice);
        }

        await game.ResolveAsync();
        Assert.Equal(before + 4, game.Alice.LifeTotal);
        Assert.Equal(before + 4, game.Bob.LifeTotal);
    }

    private static CardDefinition Fixture(string choose, string first, string second, string? third = null)
    {
        var card = new CardEntity
        {
            Name = "Modal fixture", TypeLine = "Creature", Layout = "normal", Power = "2", Toughness = "2",
            OracleText = $"When this creature enters, {choose} —\n• {first}\n• {second}"
                + (third is null ? "" : $"\n• {third}"),
        };
        var family = new ModalTriggeredLineFamily();
        var line = Assert.Single(PrintedLines.Of(card), line => line.IsModal);
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.DefineOn(card, reading)!.Value));
        return CardDefinition.Creature(card.Name, "", 2, 2).WithAbility(frame).Build();
    }

    private static Task<Card> Enter(TestGame game, CardDefinition definition) =>
        game.EnterAsync(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
}
