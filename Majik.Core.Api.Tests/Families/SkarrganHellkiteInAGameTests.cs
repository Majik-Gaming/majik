using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(RiotFamily.FamilyName, CounterGatedDividedDamageFamily.FamilyName)]
public sealed partial class SkarrganHellkiteInAGameTests
{
    private const string Hellkite = "Skarrgan Hellkite";
    private const string Arynx = "Frenzied Arynx";
    private const string Beast = "Wrecking Beast";
    private const string Wrecker = "Ghor-Clan Wrecker";
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => card.Name is Hellkite or Arynx or Beast or Wrecker;

    [Theory]
    [InlineData(Hellkite, "3RR", 4, "Flying", true)]
    [InlineData(Hellkite, "3RR", 4, "Flying", false)]
    [InlineData(Arynx, "2RG", 3, "Trample", true)]
    [InlineData(Arynx, "2RG", 3, "Trample", false)]
    [InlineData(Beast, "5GG", 6, "Trample", true)]
    [InlineData(Beast, "5GG", 6, "Trample", false)]
    [InlineData(Wrecker, "3R", 2, "Menace", true)]
    [InlineData(Wrecker, "3R", 2, "Menace", false)]
    public async Task RiotChangesTheSizeOrLetsTheNewCreatureAttack(string name, string mana, int size, string keyword, bool counter)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var creature = (Permanent)game.Place(you, name, ZoneType.Hand);
        var enters = new List<(int Counters, bool Haste)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (ReferenceEquals(move.Card, creature) && move.ToZone == ZoneType.Battlefield)
                enters.Add((creature.Counters.Count(CounterType.PlusOnePlusOne), CombatAbilities.HasHaste(creature)));
        });
        game.AddMana(you, mana);
        game.Script(you).QueueYesNo(counter);
        Assert.True(await game.CastAsync(you, creature));
        await game.ResolveAsync();

        Assert.Equal((counter ? 1 : 0, !counter), Assert.Single(enters));
        Assert.Equal(counter ? size + 1 : size, creature.GetEffectivePower());
        Assert.Equal(counter ? size + 1 : size, creature.GetEffectiveToughness());
        Assert.True(creature.HasEffectiveKeyword(keyword));
        Assert.Equal(!counter, BlockLegality.CanAttack(creature, out _));
    }

    [Fact]
    public async Task AnOptInTestDefaultOnlyAnswersUnscriptedRiotChoices()
    {
        using var game = new TestGame();
        game.UseRiotCounterForUnscriptedEntry();
        var defaulted = (Permanent)await game.EnterAsync(game.Alice, Hellkite);
        var scripted = await Enter(game, game.Alice, counter: false);
        Assert.Equal(1, defaulted.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.False(CombatAbilities.HasHaste(defaulted));
        Assert.Equal(0, scripted.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(CombatAbilities.HasHaste(scripted));
        await Assert.ThrowsAsync<InvalidOperationException>(() => game.EnterAsync(game.Alice, "Hallowed Fountain"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntryCounterReplacementsDoubleTheCounterOrForceHaste(bool prohibited)
    {
        using var game = new TestGame();
        if (prohibited) game.Enter(game.Bob, "Solemnity");
        else game.Enter(game.Alice, "Hardened Scales");

        var questions = 0;
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision is Majik.Core.Decisions.YesNo choice && choice.Context.Prompt.StartsWith("Riot:", StringComparison.Ordinal))
                questions++;
        };
        var hellkite = await Enter(game, game.Alice, counter: true);

        Assert.Equal(prohibited ? 0 : 1, questions);
        Assert.Equal(prohibited ? 0 : 2, hellkite.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(prohibited, CombatAbilities.HasHaste(hellkite));
    }

    [Fact]
    public async Task RiotChecksCounterProhibitionAgainstTheTypesThePermanentWillEnterWith()
    {
        using var game = new TestGame();
        game.Enter(game.Bob, "Solemnity");
        var source = game.Place(game.Alice, new Enchantment("Artifact planeswalkers", ""));
        var planeswalkers = Selector.Permanents(ObjectFilter.Is(CardType.Planeswalker));
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(planeswalkers, new LayerPart.Type(TypeChange.Add(types: [CardType.Artifact]))),
            Layer.Type, source));
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(planeswalkers, new LayerPart.Abilities(AbilityChange.AddKeywords(["Riot"]))),
            Layer.Abilities, source));
        var offered = false;
        game.Services.Decisions.Decided += answer => offered |= answer.Decision is Majik.Core.Decisions.YesNo choice
            && choice.Context.Prompt.StartsWith("Riot:", StringComparison.Ordinal);

        game.Script(game.Alice).QueueYesNo(true);
        var walker = (Permanent)await game.EnterAsync(game.Alice, "Jace Beleren");

        Assert.True(CurrentCharacteristics.HasType(walker, CardType.Artifact));
        Assert.False(offered);
        Assert.Equal(0, walker.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, walker.Counters.Count(CounterType.Loyalty));
        Assert.True(CombatAbilities.HasHaste(walker));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGrantedRiotAndThePrintedRiotEachOfferAChoice(bool takeCounter)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var source = game.Place(you, new Enchantment("Riot grant", ""));
        var creatures = Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl);
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(creatures, new LayerPart.Abilities(AbilityChange.AddKeywords(["Riot"]))), Layer.Abilities, source));
        var answered = new List<bool>();
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision is Majik.Core.Decisions.YesNo choice && choice.Context.Prompt.StartsWith("Riot:", StringComparison.Ordinal))
                answered.Add(Assert.IsType<bool>(answer.Answer));
        };
        game.Script(you).QueueYesNo(takeCounter);
        var hellkite = await Enter(game, you, counter: false);

        Assert.Equal([takeCounter, false], answered);
        Assert.Equal(takeCounter ? 1 : 0, hellkite.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(CombatAbilities.HasHaste(hellkite));
        Assert.Single(game.Services.Effects.RegisteredEffects.OfType<DefinedEffect>(),
            effect => Equals(effect.Def, RiotReplacement.Haste));
    }

    [Fact]
    public async Task AStackGrantGivesAFaceDownCastOneRiotChoice()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var definition = CardDefinition.Creature("Creature with Riot and Morph", "{1}{G}", 3, 3)
            .WithAbility(new AbilityDef.Keyword("Riot"))
            .WithAbility(new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{1}{G}"))).Build();
        var creature = (Permanent)game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
        var asMorph = CastOptions.Candidates(you, game.Context(you))
            .Single(option => ReferenceEquals(option.Card, creature) && option.Alternative is FaceDownCastCost);
        game.AddMana(you, "3");
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(creature, [], AlternativeCost: asMorph.Alternative)));
        Assert.Equal(ZoneType.Stack, creature.Zone);
        Assert.False(creature.HasEffectiveKeyword("Riot"));
        game.Services.Effects.Register(AbilityEffects.Gains(creature, GrantedAbility.Keyword("Riot")));
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();

        Assert.True(creature.IsFaceDown);
        Assert.Equal(1, creature.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.False(CombatAbilities.HasHaste(creature));
        Assert.True(creature.HasEffectiveKeyword("Riot"));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.False(creature.HasEffectiveKeyword("Riot"));
        Assert.Equal(1, creature.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(Hellkite, "3RR", true, true, false)]
    [InlineData(Hellkite, "3RR", true, false, false)]
    [InlineData(Hellkite, "3RR", false, true, false)]
    [InlineData("Grizzly Bears", "1G", true, null, false)]
    [InlineData("Grizzly Bears", "1G", false, null, false)]
    [InlineData(Hellkite, "3RR", true, false, true)]
    [InlineData("Grizzly Bears", "1G", true, null, true)]
    public async Task AStackGrantOfRiotFollowsTheResolvingSpell(string name, string mana, bool first, bool? second, bool committed)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var creature = (Permanent)game.Place(you, name, ZoneType.Hand);
        var answers = new List<bool>();
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision is Majik.Core.Decisions.YesNo choice && choice.Context.Prompt.StartsWith("Riot:", StringComparison.Ordinal))
                answers.Add(Assert.IsType<bool>(answer.Answer));
        };
        game.AddMana(you, mana);
        Assert.True(await game.CastAsync(you, creature));
        Assert.Equal(ZoneType.Stack, creature.Zone);
        game.Services.Effects.Register(committed
            ? AbilityEffects.GrantUntilEndOfTurn(creature, "Riot", ObjectTracking.CommittedSpell)
            : AbilityEffects.Gains(creature, GrantedAbility.Keyword("Riot"), untilEndOfTurn: false));
        Assert.True(creature.HasEffectiveKeyword("Riot"));
        bool[] choices = second is bool value ? [first, value] : [first];
        foreach (var choice in choices)
            game.Script(you).QueueYesNo(choice);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Equal(choices, answers);
        Assert.Equal(choices.Count(choice => choice), creature.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(choices.Contains(false), CombatAbilities.HasHaste(creature));
        Assert.True(creature.HasEffectiveKeyword("Riot"));

        var hasPrintedRiot = name == Hellkite;
        bool[] copyChoices = hasPrintedRiot ? [true] : [];
        answers.Clear();
        game.Script(game.Bob).QueueFromPile(creature);
        if (hasPrintedRiot)
            game.Script(game.Bob).QueueYesNo(true);
        var copy = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        Assert.Equal(name, copy.GetEffectiveName());
        Assert.Equal(copyChoices, answers);
        Assert.Equal(hasPrintedRiot, copy.HasEffectiveKeyword("Riot"));

        answers.Clear();
        var entered = creature.Ref;
        game.Leave(creature, ZoneType.Exile);
        if (hasPrintedRiot)
            game.Script(you).QueueYesNo(true);
        await game.EnterAsync(you, creature);
        Assert.NotEqual(entered, creature.Ref);
        Assert.Equal(copyChoices, answers);
        Assert.Equal(hasPrintedRiot, creature.HasEffectiveKeyword("Riot"));
        Assert.False(CombatAbilities.HasHaste(creature));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GrantedRiotIsVisibleBesideOrbHasteOnTheStackAndAppliesOnEntry(bool committed)
    {
        using var game = new TestGame(playersGame: true);
        var you = game.Alice;
        var orb = (Permanent)game.Place(you, "Carnelian Orb of Dragonkind");
        await CarnelianOrbInAGameTests.Tap(game, you, orb);
        var creature = (Permanent)game.Place(you, "Universal Automaton", ZoneType.Hand);
        Assert.True(await game.CastAsync(you, creature));
        var spell = Assert.Single(game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>());
        Assert.Contains(spell.ManaSpent.Units, unit => unit.Source == orb.Ref);
        Assert.False(creature.HasEffectiveKeyword("Riot"));
        if (committed)
            EffectDef.GrantKeywords.GrantToCommittedSpell(game.Services.Effects, creature, "Riot");
        else
            game.Services.Effects.Register(AbilityEffects.Gains(creature, GrantedAbility.Keyword("Riot"), untilEndOfTurn: false));

        var keywords = StateSnapshotter.SnapshotStackObjectCore(spell, game.Bob).Card!.KeywordDetails!;
        Assert.Contains(keywords, keyword => keyword.Name == "Haste");
        Assert.Contains(keywords, keyword => keyword.Name == "Riot");
        Assert.True(creature.HasEffectiveKeyword("Riot"));
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Equal(1, creature.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(CombatAbilities.HasHaste(creature));
    }

    [Theory]
    [InlineData(Hellkite, true)]
    [InlineData(Hellkite, false)]
    [InlineData("Grizzly Bears", true)]
    [InlineData("Grizzly Bears", false)]
    public async Task CopyExceptionAddsIndependentRiot(string name, bool token)
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Alice, name);
        var script = game.Script(game.Bob);
        var answers = new List<bool>();
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision is Majik.Core.Decisions.YesNo choice && choice.Context.Prompt.StartsWith("Riot:", StringComparison.Ordinal))
                answers.Add(Assert.IsType<bool>(answer.Answer));
        };
        bool[] choices = name == Hellkite ? [true, token] : [true];
        foreach (var choice in choices)
            script.QueueYesNo(choice);

        Permanent copy;
        if (token)
        {
            var context = ResolutionContext.For(game.Bob, script, game.Context(game.Bob), chosenTargets: null);
            copy = Assert.Single(await Majik.Core.Tokens.TokenFactory.CreateCopiesAsync(original, game.Bob, context,
                except: new CopyExceptions(AddKeywords: ["Riot"])));
        }
        else
        {
            const string fixture = "Riot copy";
            var definition = CardDefinition.Creature(fixture, "{1}", 1, 1)
                .WithAbility(new TemporaryCreatureEntryCopyDef(fixture, new AbilityDef.Keyword("Riot"))).Build();
            script.QueueFromPile(original);
            copy = await game.EnterAsync(game.Bob, (Permanent)DefinitionBuild.Build(definition, game.Bob));
        }

        Assert.Equal(name, copy.GetEffectiveName());
        Assert.Equal(choices, answers);
        Assert.Equal(choices.Count(choice => choice), copy.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(choices.Contains(false), CombatAbilities.HasHaste(copy));
    }

    [Fact]
    public async Task LosingAbilitiesOnEntrySuppressesBothPrintedAndStackGrantedRiot()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var hellkite = (Permanent)game.Place(you, Hellkite, ZoneType.Hand);
        game.AddMana(you, "3RR");
        Assert.True(await game.CastAsync(you, hellkite));
        game.Services.Effects.Register(AbilityEffects.Gains(hellkite, GrantedAbility.Keyword("Riot")));
        var source = game.Place(game.Bob, new Enchantment("Ability removal", ""));
        game.Services.Effects.Register(AbilityEffects.PermanentsLoseAll(source, ObjectFilter.Is(CardType.Creature)));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, hellkite.Zone);
        Assert.False(hellkite.HasEffectiveKeyword("Riot"));
        Assert.False(hellkite.HasEffectiveKeyword("Flying"));
        Assert.False(CombatAbilities.HasHaste(hellkite));
        Assert.Equal(0, hellkite.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task RiotHasteStaysWithItsIncarnationAcrossControlAndFaceDownButIsNotCopied()
    {
        using var game = new TestGame();
        var dragon = await Enter(game, game.Alice, counter: false);
        game.Services.Effects.Register(ControlEffects.Gain(dragon, game.Bob));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(game.Bob, dragon.Controller);
        Assert.True(CombatAbilities.HasHaste(dragon));
        dragon.MarkFaceDown();
        Assert.False(dragon.HasEffectiveKeyword("Riot"));
        Assert.False(dragon.HasEffectiveKeyword("Flying"));
        Assert.True(CombatAbilities.HasHaste(dragon));
        dragon.TurnFaceUp();
        Assert.True(CombatAbilities.HasHaste(dragon));

        game.Script(game.Bob).QueueFromPile(dragon);
        game.Script(game.Bob).QueueYesNo(true);
        var copy = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        Assert.Equal(Hellkite, copy.GetEffectiveName());
        Assert.Equal(1, copy.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.False(CombatAbilities.HasHaste(copy));
        Assert.Same(copy, Ability(copy).Source);

        var old = dragon.Ref;
        game.Leave(dragon, ZoneType.Exile);
        Assert.DoesNotContain(game.Services.Effects.RegisteredEffects.OfType<DefinedEffect>(),
            effect => Equals(effect.Def, RiotReplacement.Haste));
        game.Script(game.Alice).QueueYesNo(true);
        await game.EnterAsync(game.Alice, dragon);
        Assert.NotEqual(old, dragon.Ref);
        Assert.False(CombatAbilities.HasHaste(dragon));
        Assert.Equal(1, dragon.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ThePaidActivationKeepsTheAnnouncedDamageWhenTheCounterOrATargetIsLost(int seats, bool split)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var recipient = game.Players[^1];
        game.SetTurn(recipient);
        var hellkite = await Enter(game, you, counter: true);
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var ability = Ability(hellkite);
        Assert.Equal(2, ability.DamageDivision!.TotalDamage);
        Assert.False(await game.ActivateAsync(you, ability));
        game.AddMana(you, "3R");
        game.Script(you).QueueTargets(split ? [other, recipient] : [recipient]);
        if (split) game.Script(you).QueueDamageDivision(1, 1);
        Assert.True(await game.ActivateAsync(you, ability));
        Assert.Empty(you.ManaPool.Units);
        var stacked = Assert.IsType<StackActivation>(game.Services.Stack.Top);
        Assert.Equal(split ? [1, 1] : new[] { 2 }, stacked.ChosenDamageDivision!.Select(share => share.Amount));

        CountersService.Remove(hellkite, CounterType.PlusOnePlusOne);
        Assert.Equal(4, hellkite.GetEffectivePower());
        if (split)
        {
            var old = other.Ref;
            game.Leave(other, ZoneType.Exile);
            await game.EnterAsync(game.Bob, other);
            Assert.NotEqual(old, other.Ref);
        }
        var hits = game.Record<DamageDealtEvent>();
        await game.ResolveAsync();

        var hit = Assert.Single(hits);
        Assert.Same(hellkite, hit.SourceCard);
        Assert.Same(recipient, hit.TargetPlayer);
        Assert.Equal(split ? 1 : 2, hit.Amount);
        Assert.Equal(0, other.MarkedDamage);
    }

    [Fact]
    public async Task AChargeCounterDoesNotMakeTheActivationLegal()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var hellkite = await Enter(game, you, counter: false);
        var ability = Ability(hellkite);
        game.AddMana(you, "3R");
        CountersService.Add(hellkite, CounterType.Charge);
        Assert.False(await game.ActivateAsync(you, ability));
        Assert.Equal(4, you.ManaPool.Total);
        Assert.Empty(game.Script(you).TargetRequestsSeen);
        CountersService.Add(hellkite, CounterType.PlusOnePlusOne);
        Assert.True(await game.ActivateAsync(you, ability, game.Bob));
        Assert.Equal(1, hellkite.Counters.Count(CounterType.PlusOnePlusOne));
        await game.ResolveAsync();
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task APostEntryForkCanActivateItsOwnDragonAndDealBothShares()
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        var hellkite = await Enter(game, you, counter: true);
        game.AddMana(you, "3R");
        var agent = new ScriptedAgent { PlainAnswers = true };
        var fork = SandboxGame.From(game.Players, new GameRandom(749),
            seat => seat.Id == you.Id ? agent : new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.Empty(fork.State.StackCopyIssues);
        var player = fork.Game.Players[0];
        var cloned = Assert.IsAssignableFrom<Permanent>(player.Zones.Battlefield.CardsView.Single(c => c.Name == Hellkite));
        Assert.NotSame(hellkite, cloned);
        Assert.Equal(hellkite.Ref, cloned.Ref);
        Assert.Equal(1, cloned.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Same(cloned, Ability(cloned).Source);
        agent.QueueTargets([fork.Game.Players[1], fork.Game.Players[2]]);
        agent.QueueDamageDivision(1, 1);
        using (fork.Driver.Open())
        {
            Assert.True(await fork.Driver.ActAsync(player, new PriorityAction.ActivateAbility(Ability(cloned), [])));
            await fork.Driver.PriorityRoundAsync();
        }
        Assert.Equal(19, fork.Game.Players[1].LifeTotal);
        Assert.Equal(19, fork.Game.Players[2].LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(20, game.Carol.LifeTotal);
        Assert.Equal(4, you.ManaPool.Total);
    }

    [Fact]
    public void BothFamiliesRoundTripTheirOwnedPrintedOccurrences()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Hellkite)!;
        WholeLineFamily[] families = [new RiotFamily(), new CounterGatedDividedDamageFamily()];
        foreach (var family in families)
        {
            var line = Assert.Single(PrintedLines.Of(card), line => family.Read(card, line) is not null);
            var reading = Assert.IsType<LineReading>(family.Read(card, line));
            Assert.Equal(reading, family.Uncite(family.Cite(reading), card));
            Assert.Equal(LineText.Bare(line.RecordText), family.TryRender(reading));
        }
    }

    [Theory]
    [InlineData("deals 3 damage")]
    [InlineData("among one or two creatures")]
    [InlineData("if this creature has a charge counter")]
    [InlineData("at the beginning of your upkeep")]
    public void TheReaderRefusesChangedDamageRecipientsCountersAndTiming(string change)
    {
        const string line = "{3}{R}: This creature deals 2 damage divided as you choose among one or two targets."
            + " Activate only if this creature has a +1/+1 counter on it.";
        var mutated = change switch
        {
            "deals 3 damage" => line.Replace("deals 2 damage", change, StringComparison.Ordinal),
            "among one or two creatures" => line.Replace("among one or two targets", change, StringComparison.Ordinal),
            "if this creature has a charge counter" => line.Replace("if this creature has a +1/+1 counter", change, StringComparison.Ordinal),
            _ => line + " " + change,
        };
        var card = new CardEntity { Name = Hellkite, TypeLine = "Creature — Dragon", OracleText = mutated };
        var family = new CounterGatedDividedDamageFamily();
        Assert.Null(family.Read(card, Assert.Single(PrintedLines.Of(card), p => p.Number > 0)));
    }

    [Fact]
    public void TheWriterOnlyClaimsTheExactCounterGatedDividedFrame()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Hellkite)!;
        var family = new CounterGatedDividedDamageFamily();
        var line = Assert.Single(PrintedLines.Of(card).Select(line => family.Read(card, line)).OfType<LineReading>());
        var ability = Assert.IsType<ActivatedAbilityDef>(Assert.Single(family.Define(line)!));
        var writer = (IAbilitySourceWriter)family;
        Assert.NotNull(writer.TryWriteAbility(ability, card.Name));
        Assert.Null(writer.TryWriteAbility(new ActivatedAbilityDef(ability.Costs, ability.Targets,
            new EffectDef.DivideDamage(0, new QuantityDef.Fixed(3)), ability.Timing), card.Name));
        Assert.Null(writer.TryWriteAbility(new ActivatedAbilityDef(ability.Costs, Seq.Of(TargetSpec.AnyTarget()),
            ability.Effect, ability.Timing), card.Name));
        var timing = TimingDef.Of(ActivationWindow.AnyTime, ActivationLimit.None,
            new ConditionDef.SelfHasCounters(CounterType.Charge, 1));
        Assert.Null(writer.TryWriteAbility(new ActivatedAbilityDef(ability.Costs, ability.Targets, ability.Effect, timing), card.Name));
    }

    [Fact]
    public async Task TheInstalledActivationComparisonRequiresTheDeclaredDivision()
    {
        using var game = new TestGame();
        var dragon = await Enter(game, game.Alice, counter: true);
        var live = Ability(dragon);
        var expected = Assert.IsType<ActivatedAbilityDef>(live.Definition);
        Assert.Null(InstalledActivation.Difference(expected, live));

        foreach (var wrong in new DamageDivisionSpec?[] { null, new(3), new(2, TargetSlotIndex: 1) })
        {
            var changed = new ActivatedAbility(dragon, game.Alice, costs: live.Costs, effects: live.Effects,
                targetRequests: live.TargetRequests, canActivateCheckCtx: live.CanActivateCheckCtx, damageDivision: wrong)
            {
                Definition = expected,
            };
            Assert.Equal("the damage allocation differs", InstalledActivation.Difference(expected, changed));
        }
    }

    private static ActivatedAbility Ability(Permanent hellkite) => Assert.Single(hellkite.Abilities.OfType<ActivatedAbility>());

    private static async Task<Permanent> Enter(TestGame game, Player controller, bool counter)
    {
        game.Script(controller).QueueYesNo(counter);
        return (Permanent)await game.EnterAsync(controller, Hellkite);
    }
}
