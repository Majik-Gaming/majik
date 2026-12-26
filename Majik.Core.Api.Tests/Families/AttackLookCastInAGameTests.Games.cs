using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.DefendingPlayerDamageInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AttackLookCastInAGameTests
{
    internal const string Dragon = "Velomachus Lorehold";

    [Theory]
    [InlineData(2, 1, false, true)]
    [InlineData(4, 1, true, true)]
    [InlineData(4, -1, false, false)]
    [InlineData(3, 0, false, false)]
    [SecondEffectCase]
    public async Task ItsPowerAtResolutionBoundsACastFromThePrivateSeven(
        int seats, int change, bool blink, bool castsSix)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var source = (Permanent)game.Enter(you, Dragon);
        var watcher = game.Place(you, "Guttersnipe");
        var six = PutSpell(game, you, "Fixture six", "{6}");
        var five = PutSpell(game, you, "Fixture five", "{5}");
        var four = game.Place(you, "Harmonize", ZoneType.Library);
        var rejects = Enumerable.Range(0, 4).Select(_ => game.Place(you, "Memnite", ZoneType.Library)).ToArray();
        var outside = PutSpell(game, you, "Outside the look", "{1}");
        var rest = you.Zones.Library.CardsView.Skip(7).ToArray();
        var casts = game.Record<SpellCastEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        var original = source.Ref;
        Assert.True(source.HasSummoningSickness);
        Assert.True(CombatAbilities.HasFlying(source));
        Assert.True(CombatAbilities.HasHaste(source));

        await Attack(game, you, source);
        Assert.False(source.IsTapped);
        Assert.Equal(original, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).SourceObject);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(source, change, 0));
        if (blink)
        {
            game.Leave(source, ZoneType.Exile);
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, you);
            Assert.NotEqual(original, source.Ref);
            Assert.Equal(5, source.CurrentCreatureBody().Power);
        }

        game.Script(you).QueueLibraryPick(options =>
        {
            Assert.Equal(castsSix ? new ICard[] { six, five, four } : change == 0 ? [five, four] : [four], options);
            Assert.IsType<TriggeredAbility>(game.Services.Stack.CurrentlyResolving);
            Assert.All(game.Players.Skip(1), viewer =>
                Assert.All(rejects.Append(six).Append(five).Append(four).Append(outside),
                    card => Assert.False(SeatCardView.Of(viewer, card).MayKnowFace)));
            return castsSix ? six : change == 0 ? five : four;
        });
        await ResolveTop(game, you);

        var cast = castsSix ? six : change == 0 ? five : four;
        Assert.Same(cast, Assert.IsType<Spell>(game.Services.Stack.Top).Card);
        Assert.Single(casts);
        Assert.Contains(game.Services.Triggers.WaitingOrDelayed, pending => pending.Source == watcher);
        Assert.Empty(reveals);
        Assert.Equal(rest, you.Zones.Library.CardsView.Take(rest.Length));
        var survivors = rejects.Append(six).Append(five).Append(four).Where(card => card != cast);
        Assert.Equal(survivors.Select(card => card.InstanceId).Order(),
            you.Zones.Library.CardsView.Skip(rest.Length).Select(card => card.InstanceId).Order());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EnteringAttackingDoesNotTrigger(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var source = (Permanent)game.Enter(you, Dragon);
        using (game.Game.EnterScope())
            game.Game.BeginCombat(you).PutAttacking(source, AttackTarget.Player(game.Bob));

        Assert.True(source.IsAttacking());
        await Announce(game, you);
        Assert.Null(game.Services.Stack.Top);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [SecondEffectCase]
    public async Task ItsCastPaysTheTaxAndARevertedCastIsBottomed(int seats, bool pay)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var spell = PutSpell(game, you, "Fixture taxed instant", "{5}");
        for (var i = 0; i < 6; i++) game.Place(you, "Memnite", ZoneType.Library);
        var outside = game.Place(you, "Plains", ZoneType.Library);
        var petal = game.Place(you, "Lotus Petal");
        game.Place(game.Players[^1], "Sphere of Resistance");
        var source = (Permanent)game.Enter(you, Dragon);
        var casts = game.Record<SpellCastEvent>();
        game.Script(you).QueueLibraryPick(options => Assert.Single(options));
        game.Script(you).QueueMana(request => pay ? request.AnswerFrom([petal]) : PaymentAnswer.Cancelled);

        await Attack(game, you, source);
        await ResolveTop(game, you);

        Assert.Same(outside, you.Zones.Library.CardsView[0]);
        if (pay)
            Assert.Equal(1, Assert.IsType<Spell>(Assert.Single(casts).Spell).ManaSpent.Total);
        else
        {
            Assert.Empty(casts);
            Assert.Contains(spell, you.Zones.Library.CardsView.Skip(1));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task ASelectedModeAndItsCopyLookAtDifferentSets(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var first = PutSpell(game, you, "First set", "{5}");
        for (var i = 0; i < 6; i++) game.Place(you, "Memnite", ZoneType.Library);
        var second = PutSpell(game, you, "Second set", "{5}");
        for (var i = 0; i < 6; i++) game.Place(you, "Forest", ZoneType.Library);

        // The existing stack copier takes announced modal abilities. Use the printed operation as one mode.
        var effect = TriggeredLineFamily.PrintedFrame(Dragon, 2).Value.Effect;
        var modes = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Look and cast", default, effect),
            new ModeDef("Gain 1 life", default, new EffectDef.GainLife(QuantityDef.Of(1)))));
        var fixture = CardDefinition.Creature("Fixture modal attacker", "", 5, 5).WithKeyword("Haste")
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.AttacksSelf("this creature"), modes)).Build();
        var source = (Permanent)game.Place(you, (Card)DefinitionBuild.Build(fixture, you));
        game.Script(you).QueueMode(0);
        await Attack(game, you, source);
        using (game.Game.EnterScope())
        {
            var entry = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, you, game.Services.EventBus);
        }

        game.Script(you).QueueLibraryPick(options =>
        {
            Assert.Same(first, Assert.Single(options));
            return first;
        });
        game.Script(you).QueueLibraryPick(options =>
        {
            Assert.Same(second, Assert.Single(options));
            return second;
        });

        await ResolveTop(game, you);
        Assert.Same(second, you.Zones.Library.CardsView[0]);
        await ResolveTop(game, you); // The spell from the copy.
        await ResolveTop(game, you);
        Assert.Same(second, Assert.IsType<Spell>(game.Services.Stack.Top).Card);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ARestrictionFromTheLastSeatLeavesAllSevenToBeBottomed(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var spell = PutSpell(game, you, "Fixture restricted spell", "{5}");
        for (var i = 0; i < 6; i++) game.Place(you, "Memnite", ZoneType.Library);
        var outside = game.Place(you, "Plains", ZoneType.Library);
        game.Place(game.Players[^1], "Drannith Magistrate");
        var source = (Permanent)game.Enter(you, Dragon);
        var casts = game.Record<SpellCastEvent>();

        await Attack(game, you, source);
        await ResolveTop(game, you);

        Assert.Empty(Assert.Single(game.Script(you).LibraryPicksSeen).Candidates);
        Assert.Empty(casts);
        Assert.Same(outside, you.Zones.Library.CardsView[0]);
        Assert.Contains(spell, you.Zones.Library.CardsView.Skip(1));
    }

    [Theory]
    [InlineData(2, false, true)]
    [InlineData(4, true, true)]
    [InlineData(2, true, false)]
    [InlineData(4, false, false)]
    public async Task ARealBotPrefersAUsefulCastAndDeclinesOnlyHarmfulTargets(int seats, bool shippedBot, bool useful)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var source = (Permanent)game.Enter(you, Dragon);
        var harm = game.Place(you, "Murder", ZoneType.Library);
        var life = useful ? PutSpell(game, you, "Fixture useful instant", "{5}") : null;
        var casts = game.Record<SpellCastEvent>();
        await Attack(game, you, source);
        game.SetAgent(you, shippedBot ? BotSeat.Create(you, BotSeat.ConfigFor("fixture", 1)) : new HeuristicBotAgent());

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(ZoneType.Library, harm.Zone);
        if (useful)
            Assert.Same(life, Assert.Single(casts).Spell.Card);
        else
            Assert.Empty(casts);
    }

    [Theory]
    [InlineData(-6, false)]
    [InlineData(-5, true)]
    public async Task AShortLookCanCastXForZeroOnlyAtNonnegativePower(int change, bool eligible)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = PutSpell(game, you, "Fixture X spell", "{X}");
        var source = (Permanent)game.Enter(you, Dragon);
        var casts = game.Record<SpellCastEvent>();
        game.Script(you).QueueLibraryPick(options =>
        {
            if (eligible) return Assert.Single(options);
            Assert.Empty(options);
            return null;
        });

        await Attack(game, you, source);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(source, change, 0));
        await ResolveTop(game, you);

        Assert.Single(game.Script(you).LibraryPicksSeen);
        if (eligible)
            Assert.Equal(0, Assert.Single(casts).AnnouncedManaValue);
        else
        {
            Assert.Empty(casts);
            Assert.Same(card, Assert.Single(you.Zones.Library.CardsView));
        }
    }

    [Fact]
    public async Task AReturnedCardAndAFreshTopCardDoNotJoinTheBottomBatch()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var selected = PutSpell(game, you, "Fixture returned spell", "{5}");
        for (var i = 0; i < 6; i++) game.Place(you, "Memnite", ZoneType.Library);
        var outside = game.Place(you, "Plains", ZoneType.Library);
        var source = (Permanent)game.Enter(you, Dragon);
        var casts = game.Record<SpellCastEvent>();
        var old = selected.Ref;
        game.Script(you).QueueLibraryPick(options =>
        {
            Assert.Same(selected, Assert.Single(options));
            game.Services.Zones.MoveCard(selected, ZoneType.Library, ZoneType.Hand);
            game.Services.Zones.MoveCard(selected, ZoneType.Hand, ZoneType.Library);
            you.Zones.Library.RemoveCard(selected);
            you.Zones.Library.InsertCardAt(0, selected);
            return selected;
        });

        await Attack(game, you, source);
        await ResolveTop(game, you);

        Assert.Empty(casts);
        Assert.NotEqual(old, selected.Ref);
        Assert.Equal(new ICard[] { selected, outside }, you.Zones.Library.CardsView.Take(2));
    }

    [Fact]
    public async Task AShuffleDuringTheSacrificePaymentDoesNotBottomTheShuffledLibrary()
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var you = game.Alice;
        var rites = game.Place(you, "Village Rites", ZoneType.Library);
        var victim = game.Place(you, "Llanowar Elves");
        for (var i = 0; i < 6; i++) game.Place(you, "Memnite", ZoneType.Library);
        game.Place(you, "Island", ZoneType.Library);
        var source = (Permanent)game.Enter(you, Dragon);
        var casts = game.Record<SpellCastEvent>();
        ICard[]? shuffled = null;
        game.Script(you).QueueLibraryPick(options => Assert.Single(options));
        game.Script(you).QueueChoice(options =>
        {
            Assert.Contains(victim, options);
            Assert.DoesNotContain(rites, you.Zones.Library.CardsView);
            LibraryShuffle.ShuffleLibrary(you, "fixture payment");
            shuffled = you.Zones.Library.CardsView.ToArray();
            return [victim];
        });

        await Attack(game, you, source);
        await ResolveTop(game, you);

        Assert.Same(rites, Assert.Single(casts).Spell.Card);
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        Assert.NotNull(shuffled);
        Assert.Equal(shuffled, you.Zones.Library.CardsView);
    }

    private static async Task Attack(TestGame game, Player you, Permanent source)
    {
        await Declare(game, you, (source, game.Players.Last(seat => seat != you)));
        await Announce(game, you);
    }

    private static async Task ResolveTop(TestGame game, Player controller)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(controller));
    }

    private static Card PutSpell(TestGame game, Player owner, string name, string cost) => game.Place(owner,
        (Card)DefinitionBuild.Build(CardDefinition.Instant(name, cost)
            .Spell(_ => { }, new EffectDef.GainLife(QuantityDef.Of(3))).Build(), owner), ZoneType.Library);
}
