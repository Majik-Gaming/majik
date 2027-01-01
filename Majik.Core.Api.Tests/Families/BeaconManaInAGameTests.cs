using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BeaconManaInAGameTests
{
    internal const string Beacon = "The Beacon of Kahless";

    internal static async Task PlaysCountedLine(string name, Variant variant, bool replace = false)
    {
        using var game = Table.New(variant, deck: ["Island", "Island", "Island", "Island"]);
        var table = Table.Of(game);
        var you = table.You;
        var source = table.Put(name);
        var count = game.Players.Count - 1;
        if (replace)
        {
            var dawn = game.Place(you, "False Dawn", ZoneType.Hand);
            game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                game.AddMana(you, "1W");
                return new PriorityAction.CastSpell(dawn, []);
            });
        }
        Attack(game, you, count);
        var made = new List<ManaCost>();
        game.Services.EventBus.Subscribe<ManaAbilityActivatedEvent>(e =>
        {
            if (e.Ability.Source == source) made.Add(e.ManaGenerated);
        });
        var chosen = ManaCost.OfColor(ManaColor.Blue, count);
        var output = ManaCost.OfColor(replace ? ManaColor.White : ManaColor.Blue, count);
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            Assert.False(source.IsTapped);
            var choices = source.Abilities.OfType<ManaAbility>().Where(a => a.IsDynamic).ToArray();
            Assert.Equal(5, choices.Length);
            Assert.All(choices, choice => Assert.Equal(count, choice.ManaGenerated.TotalValue));
            return new PriorityAction.ActivateManaAbility(source, choices.Single(a => a.ManaGenerated == chosen));
        });
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            Assert.Equal(count, replace ? you.ManaPool.White : you.ManaPool.Blue);
            Assert.Equal(count, you.ManaPool.Total);
            Assert.True(game.Services.Stack.IsEmpty);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.Equal(output, Assert.Single(made));
        Assert.True(source.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AFixedTapBeforeCombatOrACountedTapDuringPaymentUsesTheSameSource(int seats)
    {
        using var game = Table.New(deck: ["Island", "Island", "Island", "Island"], atLeast: seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Beacon);
        var first = game.Place(you, "Savannah Lions", ZoneType.Hand);
        Assert.True(await game.CastAsync(you, first));
        Assert.True(source.IsTapped);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, first.Zone);

        var count = seats == 4 ? 2 : 1;
        Attack(game, you, count);
        var spell = PutSpell(game, you, new string('U', count));
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            Assert.False(source.IsTapped);
            Assert.True(Pays(you, new string('U', count)));
            Assert.False(Pays(you, "WU"));
            Assert.False(Pays(you, new string('U', count + 1)));
            Assert.True(you.ManaPool.IsEmpty);
            return new PriorityAction.CastSpell(spell, []);
        });

        await game.RunTurnAsync(you);

        Assert.True(source.IsTapped);
        Assert.True(game.Services.Stack.IsEmpty);
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
        Assert.True(you.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAttackBeforeCastingASpellThatNeedsTwoMana(bool shippedBot)
    {
        using var game = Table.New(deck: ["Hill Giant", "Hill Giant", "Hill Giant", "Hill Giant"], atLeast: 4);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Beacon);
        var spell = game.Place(you, "Coral Merfolk", ZoneType.Hand);
        foreach (var defender in game.Players.Where(p => p != you).Take(2))
        {
            var attacker = ReadyAttacker(game, you);
            game.Services.AttackRestrictions.Register(new AttackRequirement((a, d) => a == attacker && d == defender));
        }
        game.SetAgent(you, shippedBot ? BotSeat.Create(you, BotSeat.ConfigFor("fixture", 1)) : new HeuristicBotAgent());
        var produced = new List<ManaCost>();
        game.Services.EventBus.Subscribe<ManaAbilityActivatedEvent>(e =>
        {
            if (e.Ability.Source == source) produced.Add(e.ManaGenerated);
        });
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType != StepStateType.BeginningOfCombat) return;
            Assert.False(source.IsTapped);
            Assert.Equal(ZoneType.Hand, spell.Zone);
        });

        await game.RunTurnAsync(you);

        Assert.True(game.Services.TurnState.OpponentsAttackedThisTurnBy(you) >= 2);
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
        Assert.True(source.IsTapped);
        Assert.True(Assert.Single(produced).Blue >= 2);
    }

    [Fact]
    [ProvesFamily("line.tap-for-mana", Scenario.Replacement, Partition = TapForManaFamily.CountedColorMana)]
    public Task ReplacementChangesAllManaOfTheChosenColor() => PlaysCountedLine(Beacon, Variant.Plain, replace: true);

    [Fact]
    [SecondEffectCase]
    public async Task RepeatedAttacksIncludeTheDepartedOpponentAndExcludeWalkersAndBattles()
    {
        using var game = Table.New(deck: ["Island", "Island", "Island", "Island"], atLeast: 4);
        var you = game.Alice;
        var source = (Permanent)game.Place(game.Players[3], Beacon);
        var walker = game.Place(game.Players[3], new Planeswalker("Walker fixture", "", 5));
        var first = ReadyAttacker(game, you);
        var second = ReadyAttacker(game, you);
        game.Script(you).QueueChoice(_ => [game.Players[3]]);
        var battle = await game.EnterAsync(you, new Battle("Siege fixture", "{2}{R}", 5, subtypes: [CardSubtype.Siege]));
        game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType != StepStateType.EndOfCombat) return;
            // CR 701.26b. Attackers are different in each combat.
            if (first.IsTapped) first.Untap();
            if (second.IsTapped) second.Untap();
        });
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(first, walker), new(second, battle)]));
        script.QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Bob)]));
        script.QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Carol)]));
        var observed = new List<int>();
        for (var i = 0; i < 3; i++)
            script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                if (observed.Count == 0)
                    game.Services.Effects.Register(ControlEffects.Gain(source, you));
                observed.Add(source.Abilities.OfType<ManaAbility>().First(a => a.IsDynamic).ManaGenerated.TotalValue);
                if (observed.Count == 3) game.Game.Leave(game.Carol, LeaveReason.Conceded);
                return PriorityAction.Pass;
            });
        var spell = PutSpell(game, you, "UU");
        script.QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            Assert.True(game.Carol.HasLost);
            return new PriorityAction.CastSpell(spell, []);
        });

        await game.RunTurnAsync(you);
        Assert.Equal(new[] { 0, 1, 2 }, observed);
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
        Assert.True(source.IsTapped);

        script.QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            observed.Add(source.Abilities.OfType<ManaAbility>().First(a => a.IsDynamic).ManaGenerated.TotalValue);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you, turn: 3);
        Assert.Equal(new[] { 0, 1, 2, 0 }, observed);
        Assert.False(source.IsTapped);
    }

    [Theory]
    [InlineData(0, "0", -1, 0, false, false)]
    [InlineData(0, "U", -1, 1, false, false)]
    [InlineData(0, "0", -1, 0, true, false)]
    [InlineData(1, "U", -1, 1, false, false)]
    [InlineData(2, "U", 0, 1, false, false)]
    [InlineData(2, "U", 1, 2, false, false)]
    [InlineData(2, "U", 1, 2, false, true)]
    public async Task FacadeActivationOffersBothOutputsOnlyWhenTheyDiffer(
        int attacked, string color, int mode, int amount, bool onlyCounted, bool concede)
    {
        var table = LiveTable.Create(new Seat(Battlefield: onlyCounted ? [] : [Beacon, "Grizzly Bears", "Grizzly Bears"]),
            new(), new(), new());
        using var facade = table.Facade;
        Permanent source;
        if (onlyCounted)
        {
            var definition = CardDefinition.Artifact("Counted mana fixture", "{0}")
                .WithAbility(new TapManaDef(default, Counted: new(new QuantityDef.OpponentsAttackedThisTurn()))).Build();
            source = (Permanent)DefinitionBuild.Build(definition, table.Alice);
            facade.Place(table.Alice, source, ZoneType.Battlefield);
        }
        else source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Beacon);
        var bears = table.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(c => c.Name == "Grizzly Bears").ToArray();
        table.AttackAnswer = p => p.PlayerId == table.Alice.Id
            ? new DeclareAttackersCommand([.. bears.Take(attacked).Select((bear, i) => new AttackerDeclarationDto(
                bear.InstanceId, facade.Seats[i + 1].Id))]) : null;
        static bool IsManaChoice(PromptDto prompt) =>
            prompt.Label?.StartsWith("Choose a mana ability", StringComparison.Ordinal) == true;

        Task? departure = null;
        table.CancelPrompt = p =>
        {
            if (!concede || departure is not null || !IsManaChoice(p)) return false;
            departure = facade.ConcedeAsync(facade.Seats[2].Id);
            return true;
        };
        var prompts = 0;
        table.ChoiceAnswer = p =>
        {
            if (!IsManaChoice(p)) return null;
            prompts++;
            var options = p.ChoiceOptions!;
            Assert.Equal(new[] { "add {U}", "add {U}{U}" }, options.Select(o => o.Label[(o.Label.LastIndexOf(", ", StringComparison.Ordinal) + 2)..]));
            Assert.True(mode >= 0);
            return new ChoiceCommand(p.ChoiceView!.Kind, [options[mode].Id]);
        };
        var sent = false;
        int? measured = null;

        await table.RunAsync(p =>
        {
            if (p.PlayerId != table.Alice.Id || facade.CurrentPhase != StepStateType.PostCombatMain) return null;
            if (sent)
            {
                measured ??= table.Alice.ManaPool.Blue;
                return null;
            }

            sent = true;
            return new ActivateManaAbilityCommand(source.InstanceId, color);
        }, maxTurns: 1);

        Assert.Empty(table.Problems);
        if (concede)
        {
            Assert.NotNull(departure);
            await departure.WaitAsync(HangGuard.Bound);
            Assert.True(facade.Seats[2].HasLost);
        }
        Assert.True(source.IsTapped);
        Assert.Equal(amount, measured);
        Assert.Equal(mode < 0 ? 0 : 1, prompts);
    }

    private static void Attack(TestGame game, Player you, int count) =>
        game.Script(you).QueueAttackers(new CombatPlan(
            [.. game.Players.Where(p => p != you).Take(count).Select(p => new AttackerDeclaration(ReadyAttacker(game, you), p))]));

    private static Permanent ReadyAttacker(TestGame game, Player you)
    {
        var attacker = (Permanent)game.Place(you, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        return attacker;
    }

    private static Permanent PutSpell(TestGame game, Player you, string mana) =>
        game.Place(you, (Permanent)DefinitionBuild.Build(CardDefinition.Artifact("Payment fixture", mana).Build(), you),
            ZoneType.Hand);

    private static bool Pays(Player player, string mana) =>
        Payment.IsPayable(TotalCost.OfMana(ManaCost.Parse(mana), ManaSpendContext.None), PaymentContext.For(player));
}
