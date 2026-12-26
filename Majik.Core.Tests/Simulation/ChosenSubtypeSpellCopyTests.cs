using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.MDFCs;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

[Trait("Category", "Guard")]
public sealed class ChosenSubtypeSpellCopyTests
{
    [Fact]
    public void TheCastTriggerRequiresOneCreatureTypeChoiceOnItsFace()
    {
        var trigger = new TriggeredAbilityDef(new TriggerDef.SpellCastOfChosenCreatureType(),
            new EffectDef.CopySpell(new SpellCopySubject.TriggeringCast(), SpellCopyTargetPolicy.Keep));
        Assert.Throws<ArgumentException>(() => CardDefinition.Enchantment("Missing Choice Fixture", "{0}")
            .WithAbility(trigger).Build());
        Assert.Throws<ArgumentException>(() => CardDefinition.Enchantment("Duplicate Choice Fixture", "{0}")
            .WithAbility(new AsEntersChoiceDef()).WithAbility(new AsEntersChoiceDef()).WithAbility(trigger).Build());
    }

    [Fact]
    public async Task EachSourceUsesItsOwnChoiceAndOnlyItsControllerCasts()
    {
        using var game = new TestGame(carol: new());
        var elfSource = await EnterCopier(game, "Elf");
        var goblinSource = await EnterCopier(game, "Goblin");
        game.Place(game.Alice, BuildCopier(game.Alice));
        var casts = game.Record<SpellCastEvent>();

        game.SetTurn(game.Bob);
        var opponent = Place(game, game.Bob, Creature("Opponent Fixture", CardSubtype.Elf));
        Assert.True(await game.CastAsync(game.Bob, opponent));
        Assert.Null(TopSpell(game).RetainedCopyValues);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        game.SetTurn(game.Alice);
        var elf = Place(game, game.Alice, Creature("Elf Fixture", CardSubtype.Elf));
        Assert.True(await game.CastAsync(game.Alice, elf));
        Assert.Same(elfSource, Assert.Single(game.Services.Triggers.WaitingOrDelayed).Source);
        using (var branch = new GameCopy(game))
        using (var child = branch.Fork())
        {
            Assert.True(child.Sandbox.State.IsComplete);
            var firing = Assert.IsType<TriggeredAbility>(Assert.Single(child.Services.Triggers.WaitingOrDelayed));
            Assert.Same(child.Services.Stack.Top, firing.Firing.CastSpell);
            await child.ResolveAsync();
            Assert.Single(Tokens(child.Game.Players[0], elf.Name));
        }
        await game.ResolveAsync();
        Assert.Single(Tokens(game.Alice, elf.Name));

        var changeling = Place(game, game.Alice, CardDefinition.Creature("Changeling Fixture", "{0}", 2, 2)
            .WithKeyword("Changeling").WithSubtype(CardSubtype.Shapeshifter));
        Assert.True(await game.CastAsync(game.Alice, changeling));
        Assert.Equal(new[] { elfSource, goblinSource }, game.Services.Triggers.WaitingOrDelayed.Select(t => t.Source));
        await game.ResolveAsync();
        Assert.Equal(2, Tokens(game.Alice, changeling.Name).Length);
        Assert.Equal(3, casts.Count);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
    }

    [Fact]
    public async Task ControlAndBlinkChangeFutureMatchesWhileTheOldFiringKeepsItsController()
    {
        using var game = new TestGame(carol: new());
        var source = await EnterCopier(game, "Elf");
        game.SetTurn(game.Alice);
        var aliceElf = Place(game, game.Alice, Creature("Alice Elf Fixture", CardSubtype.Elf));
        Assert.True(await game.CastAsync(game.Alice, aliceElf));
        var first = TopSpell(game);
        var oldFiring = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));

        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        Assert.Same(game.Bob, source.Controller);
        Assert.Equal("Elf", CreatureTypes.ChosenFor(source));
        Assert.Same(game.Alice, oldFiring.ControllerWhenTriggered);
        Assert.Same(first, oldFiring.Firing.CastSpell);
        await game.ResolveAsync();
        var token = Assert.Single(Tokens(game.Alice, aliceElf.Name));
        Assert.Same(game.Alice, token.Owner);

        game.SetTurn(game.Bob);
        var bobElf = Place(game, game.Alice, Creature("Borrowed Elf Fixture", CardSubtype.Elf));
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(bobElf, ZoneType.Hand, ZoneType.Exile);
            ExilePlayPermission.Grant(bobElf, game.Bob, PermittedCastPrice.ItsManaCost);
        }
        var way = Assert.Single(PlayPermissions.Casts(game.Bob, game.Players, game.Bob, game.Context().TurnNumber),
            permission => ReferenceEquals(permission.Card, bobElf));
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(bobElf, [], AlternativeCost: way.Cost)));
        var bobFiring = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Same(game.Bob, bobFiring.ControllerWhenTriggered);
        var oldSource = source.Ref;
        game.Leave(source, ZoneType.Exile);
        ChooseType(game.Script(game.Alice), "Goblin");
        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardAsync(source, ZoneType.Exile, ZoneType.Battlefield,
                ResolutionContext.For(game.Alice, null, game.Context(), chosenTargets: null), game.Alice);
        Assert.NotEqual(oldSource, source.Ref);
        Assert.Equal("Goblin", CreatureTypes.ChosenFor(source));
        await game.ResolveAsync();
        Assert.Same(game.Alice, bobElf.Owner);
        Assert.Same(game.Bob, bobElf.Controller);
        Assert.Same(game.Bob, Assert.Single(Tokens(game.Bob, bobElf.Name)).Owner);

        game.SetTurn(game.Alice);
        Assert.True(await game.CastAsync(game.Alice, Place(game, game.Alice, Creature("Another Elf Fixture", CardSubtype.Elf))));
        Assert.Null(TopSpell(game).RetainedCopyValues);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();
        var goblin = Place(game, game.Alice, Creature("Goblin Fixture", CardSubtype.Goblin));
        Assert.True(await game.CastAsync(game.Alice, goblin));
        await game.ResolveAsync();
        Assert.Single(Tokens(game.Alice, goblin.Name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingAndStackedFiringsFollowTheAnnouncedFaceAndModeAcrossRecastAndForks(bool stacked)
    {
        using var game = new TestGame(carol: new());
        await EnterCopier(game, "Elf");
        game.SetTurn(game.Alice);
        var target = game.Place(game.Bob, "Grizzly Bears");
        var other = game.Place(game.Bob, "Hill Giant");
        var front = CardDefinition.Instant("Front Fixture", "{U}").WithType(CardType.Kindred).WithSubtype(CardSubtype.Elf)
            .Spell(static _ => { }, new EffectDef.Modal(1, 1, Seq.Of(
                new ModeDef("Gain 5 life.", default, new EffectDef.GainLife(QuantityDef.Of(5))),
                new ModeDef("Destroy target creature.", Seq.Of(TargetSpec.Creature()),
                    new EffectDef.Destroy(new Affected.Target(0)))))).Build();
        var card = Place(game, game.Alice, front);
        card.MdfcState = new MdfcState("Front Fixture", "Back Fixture", MdfcFace.Spell("Back Fixture", "{U}",
            [CardType.Instant], static _ => new Instant("Back Fixture", "{U}"),
            static (_, _, _, _) => SpellDefinition.Vanilla(static _ => [])));
        game.AddMana(game.Alice, "UU");
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueTargets([target]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], MdfcBackFace: false)));
        var first = TopSpell(game);
        Assert.Equal("Front Fixture", first.Card.Name);
        Assert.True(CurrentCharacteristics.HasSubtype(first.Card, CardSubtype.Elf));
        var occurrence = first.SourceObject;
        var originalFiring = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));

        if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        using (game.Game.EnterScope())
            Assert.True(OracleSpellBinder.CounterSpell(game.Services.Stack, first, ZoneType.Hand));
        if (!stacked)
        {
            using var waiting = new GameCopy(game, withStack: false);
            using var nested = waiting.Fork();
            await CheckFork(nested, waiting, recast: null);
            await CheckFork(waiting, null, recast: null);
        }
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], MdfcBackFace: true)));
        var later = TopSpell(game);
        Assert.Equal("Back Fixture", later.Card.Name);
        Assert.NotEqual(occurrence, later.SourceObject);
        Assert.Null(later.RetainedCopyValues);

        using var parent = new GameCopy(game);
        using (var child = parent.Fork())
            await CheckFork(child, parent, later);
        await CheckFork(parent, null, later);
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
        await game.ResolveAsync();
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);

        async Task CheckFork(GameCopy branch, GameCopy? precursor, Spell? recast)
        {
            Assert.True(branch.Sandbox.State.IsComplete);
            var firing = recast is not null
                ? Assert.Single(branch.Services.Stack.GetAll().OfType<TriggeredAbility>())
                : Assert.IsType<TriggeredAbility>(Assert.Single(branch.Services.Triggers.WaitingOrDelayed));
            var retained = Assert.IsType<Spell>(firing.Firing.CastSpell);
            var localCard = branch.Of(precursor is null ? card : precursor.Of(card));
            var localTarget = branch.Of(precursor is null ? target : precursor.Of(target));
            var localOther = branch.Of(precursor is null ? other : precursor.Of(other));
            Assert.Equal((originalFiring.Id, originalFiring.ReplayTriggerSlot), (firing.Id, firing.ReplayTriggerSlot));
            Assert.Equal((first.Id, occurrence), (retained.Id, retained.SourceObject));
            Assert.Same(localCard.BackFaceOf ?? localCard, ((Card)retained.Card).BackFaceOf ?? retained.Card);
            Assert.Equal(recast?.Id, branch.Services.Stack.Top?.Id);
            Assert.DoesNotContain(retained, branch.Services.Stack.GetAll());
            var copies = new List<Spell>();
            branch.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
            {
                if (e.StackObject is Spell { IsCopy: true } copy) copies.Add(copy);
            });
            await branch.ResolveAsync();
            var copy = Assert.Single(copies);
            Assert.Equal("Front Fixture", copy.Card.Name);
            Assert.True(CurrentCharacteristics.HasSubtype(copy.Card, CardSubtype.Elf));
            Assert.NotEqual(retained.Id, copy.Id);
            Assert.NotSame(retained.Card, copy.Card);
            Assert.Equal(new[] { 1 }, copy.Program!.Modes);
            Assert.Same(localTarget, Assert.Single(copy.ChosenTargets));
            Assert.Empty(branch.Script(precursor?.Of(game.Alice) ?? game.Alice).TargetRequestsSeen);
            Assert.Equal(20, branch.Game.Players[0].LifeTotal);
            Assert.Equal(ZoneType.Graveyard, localTarget.Zone);
            Assert.Equal(ZoneType.Battlefield, localOther.Zone);
        }
    }

    [Fact]
    public async Task ADepartedPermanentCopyReadsItsOwnForksCapturedPowerAndToughness()
    {
        using var game = new TestGame(carol: new());
        var marker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await EnterCopier(game, "Elf");
        game.SetTurn(game.Alice);
        var card = (Permanent)Place(game, game.Alice, Creature("Variable Size Fixture", CardSubtype.Elf));
        card.DefinePowerToughness(new CharacteristicPowerToughness(
            Power: _ => 2 + marker.Counters.Count(CounterType.PlusOnePlusOne)));
        Assert.True(await game.CastAsync(game.Alice, card));
        using (game.Game.EnterScope())
            Assert.True(OracleSpellBinder.CounterSpell(game.Services.Stack, TopSpell(game)));

        using var parent = new GameCopy(game);
        using (var child = parent.Fork())
            await CheckFork(child, parent.Of(marker), 1);
        using (var sibling = parent.Fork())
            await CheckFork(sibling, parent.Of(marker), 2);
        await CheckFork(parent, marker, 0);

        await game.ResolveAsync();
        Assert.Equal(2, Assert.Single(Tokens(game.Alice, card.Name)).GetEffectivePower());

        async Task CheckFork(GameCopy branch, Permanent sourceMarker, int counters)
        {
            Assert.True(branch.Sandbox.State.IsComplete);
            if (counters > 0) branch.Of(sourceMarker).Counters.Add(CounterType.PlusOnePlusOne, counters);
            await branch.ResolveAsync();
            Assert.Equal(2 + counters, Assert.Single(Tokens(branch.Game.Players[0], card.Name)).GetEffectivePower());
            Assert.Equal(0, marker.Counters.Count(CounterType.PlusOnePlusOne));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartedGiftSpellCopiesThePaidFlagAndDeliversToTheAnnouncedSeat(bool promised)
    {
        using var game = new TestGame(bob: new(Deck: ["Forest", "Island"]), carol: new());
        await EnterCopier(game, "Elf");
        game.SetTurn(game.Alice);
        var card = Place(game, game.Alice, Creature("Gift Fixture", CardSubtype.Elf).WithAbility(new PermanentCardGiftDef()));
        if (promised) game.Script(game.Alice).QueueGiftRecipient(game.Bob);
        Assert.True(await game.CastAsync(game.Alice, card));
        Assert.Same(promised ? game.Bob : null, TopSpell(game).GiftRecipient);
        using (game.Game.EnterScope())
            Assert.True(OracleSpellBinder.CounterSpell(game.Services.Stack, TopSpell(game)));
        Assert.False(card.HasGiftPromised);

        using var branch = new GameCopy(game);
        using (var child = branch.Fork())
            await CheckGift(child);
        await CheckGift(branch);

        async Task CheckGift(GameCopy fork)
        {
            var bob = fork.Game.Players[1];
            var cardsBefore = bob.Zones.Hand.Count;
            Spell? made = null;
            bool? giftFlag = null;
            fork.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
            {
                if (e.StackObject is not Spell { IsCopy: true } copy) return;
                made = copy;
                giftFlag = ((Card)copy.Card).HasGiftPromised;
            });
            await fork.ResolveAsync();
            Assert.NotNull(made);
            Assert.Equal(promised, giftFlag);
            Assert.Same(promised ? bob : null, made.GiftRecipient);
            Assert.Equal(cardsBefore + (promised ? 1 : 0), bob.Zones.Hand.Count);
            Assert.Single(Tokens(fork.Game.Players[0], card.Name));
        }
    }

    private static Permanent BuildCopier(Player player) =>
        (Permanent)DefinitionBuild.Build(CardDefinition.Enchantment("Copy Trigger Fixture", "")
            .WithAbility(new AsEntersChoiceDef())
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.SpellCastOfChosenCreatureType(),
                new EffectDef.CopySpell(new SpellCopySubject.TriggeringCast(), SpellCopyTargetPolicy.Keep))), player);

    internal static void ChooseType(ScriptedAgent agent, string type) =>
        agent.QueueChoice(options => [Assert.Single(options.OfType<CreatureTypeOption>(), option => option.Name == type)]);

    internal static async Task<Permanent> EnterCopier(TestGame game, string type)
    {
        var source = BuildCopier(game.Alice);
        ChooseType(game.Script(game.Alice), type);
        return await game.EnterAsync(game.Alice, source);
    }

    private static CardDefinitionBuilder Creature(string name, CardSubtype type) =>
        CardDefinition.Creature(name, "{0}", 2, 2).WithSubtype(type);

    private static Card Place(TestGame game, Player owner, CardDefinition definition) =>
        game.Place(owner, (Card)DefinitionBuild.Build(definition, owner), ZoneType.Hand);

    private static Spell TopSpell(TestGame game) => Assert.IsType<Spell>(game.Services.Stack.Top);

    private static Permanent[] Tokens(Player controller, string name) =>
        controller.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken && p.Name == name).ToArray();
}
