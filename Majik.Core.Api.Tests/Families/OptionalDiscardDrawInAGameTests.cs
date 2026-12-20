using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(SacrificeForCreatureHasteFamily.FamilyName)]
public sealed partial class OptionalDiscardDrawInAGameTests
{
    internal const string Monument = "Hazoret's Monument";
    internal const string Reunion = "Bitter Reunion";
    internal const string TriggerFamily = "line." + TriggeredLineFamily.FamilyName;
    internal const string Partition = OptionalDiscardDrawPartition.Name;
    internal const string HasteFamily = "line." + SacrificeForCreatureHasteFamily.FamilyName;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Plays(CardEntity card, PrintedLine line) => card.Name == Reunion && line.Number == 2;

    private static async Task Baseline(TestGame game, bool reunion, TriggeredAbilityDef? ability)
    {
        var definition = reunion ? CardDefinition.Enchantment("Discard fixture", "")
            : CardDefinition.Artifact("Discard fixture", "");
        if (ability is not null) definition.WithAbility(ability);
        var card = (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice);
        var source = reunion ? game.Enter(game.Alice, card) : game.Place(game.Alice, card);
        await PlayCard(game, game.Alice, source, reunion);
    }

    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.Baseline, Partition = Partition)]
    public async Task BothPrintedReadingsRequirePaymentBeforeDrawing()
    {
        var familyProof = new TriggeredLineProof();
        var proof = ProofRunner.For(familyProof);
        var cases = proof.Cases.Cast<LineReading>().Where(node => familyProof.PartitionOf(node) == Partition).ToArray();
        cases.Should().HaveCount(2);
        foreach (var reading in cases)
        {
            var entry = IsEntry(reading);
            using (var game = NewFixture())
                await Baseline(game, entry, TriggeredLineFamily.Frame(reading));

            // An omitted frame carries no trigger kind. Exercise removal in the original fixture for both readings.
            using (var game = NewFixture())
                await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => Baseline(game, entry, null));

            var other = cases.Single(candidate => IsEntry(candidate) != entry);
            using (var game = NewFixture())
                await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() =>
                    Baseline(game, entry, TriggeredLineFamily.Frame(other)));

            (await proof.KillsLineRemoval(reading)).Should().BeTrue();
            foreach (var mutant in proof.Mutations(reading).Cast<LineReading>())
                (await proof.Kills(reading, mutant)).Should().BeTrue(mutant.Parameters);
        }

        static TestGame NewFixture() => new(new(Deck: ["Island", "Forest", "Mountain"]));
    }

    private static bool IsEntry(LineReading reading) =>
        TriggeredLineProof.Line(reading).StartsWith("When ~ enters", StringComparison.Ordinal);

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame) =>
            Baseline(game, frame?.When is TriggerDef.EntersSelf, frame);

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            var line = new TriggeredLineFamily().LinesOf(card)
                .Single(line => line.Parameters.StartsWith(Partition + ";", StringComparison.Ordinal));
            var entry = IsEntry(line.Reading);
            var source = entry ? TriggeredLineProofTests.Entry(game, table, card) : table.Put(card);
            return OptionalDiscardDrawInAGameTests.PlayCard(game, table.You, source, entry);
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("discard a card", "discard two cards", StringComparison.Ordinal);
            yield return line.Replace("you may discard", "discard", StringComparison.Ordinal);
            yield return line.Replace(". If you do^ draw", "^ then draw", StringComparison.Ordinal);
            yield return line.Contains("draw a card", StringComparison.Ordinal)
                ? line.Replace("draw a card", "draw two cards", StringComparison.Ordinal)
                : line.Replace("draw two cards", "draw a card", StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task OnlyTheMonumentsControllersCreatureCastOffersTheDiscardPayment()
    {
        using var game = new TestGame(new(Deck: ["Island", "Forest"]));
        var you = game.Alice;
        var monument = game.Place(you, Monument);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        var top = you.Zones.Library.CardsView.ToArray();

        await Cast(game, you, "Bonesplitter", "1");
        await game.ResolveAsync();
        await Cast(game, game.Bob, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        game.Enter(you, "Grizzly Bears");
        await game.ResolveAsync();
        firings.Should().BeEmpty();
        you.Zones.Library.CardsView.Should().Equal(top);

        await Cast(game, you, "Grizzly Bears", "1G");
        await PayAndCheck(game, you, monument, 1);
        firings.Should().ContainSingle().Which.Ability.Source.Should().BeSameAs(monument);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePrintedFiringPaysWithTheCardChosenBeforeDrawing(bool reunion)
    {
        using var game = new TestGame(new(Deck: ["Island", "Mountain", "Forest"]));
        var you = game.Alice;
        var source = game.Place(you, reunion ? Reunion : Monument, reunion ? ZoneType.Hand : ZoneType.Battlefield);
        var spell = reunion ? source : game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var kept = game.Place(you, "Plains", ZoneType.Hand);
        var discarded = game.Place(you, "Swamp", ZoneType.Hand);
        var draws = you.Zones.Library.CardsView.Take(reunion ? 2 : 1).ToArray();
        ChooseDiscard(game, you, discarded);
        var trace = new List<ICard>();
        var discards = game.Record<DiscardedEvent>();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Services.EventBus.Subscribe<DiscardedEvent>(discard => trace.Add(discard.Card));
        game.Services.EventBus.Subscribe<CardDrawnEvent>(draw => trace.Add(draw.Card));
        game.AddMana(you, reunion ? "1R" : "1G");

        (await game.CastAsync(you, spell)).Should().BeTrue();
        source.Abilities.OfType<ITriggeredAbility>().Should().ContainSingle();
        await game.ResolveAsync();

        discarded.Zone.Should().Be(ZoneType.Graveyard);
        firings.Should().ContainSingle();
        discards.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Source = source, WasCost = true });
        trace.Should().Equal(draws.Prepend(discarded));
        you.Zones.Hand.CardsView.Should().BeEquivalentTo(draws.Prepend(kept));
        spell.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ReunionSacrificesItselfToGrantHasteToCreaturesYouControl()
    {
        using var game = new TestGame(new(Deck: ["Island"]));
        var source = (Permanent)game.Place(game.Alice, Reunion);
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var opposing = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var activation = source.Abilities.OfType<IActivatedAbility>().Should().ContainSingle().Which;
        game.AddMana(game.Alice, "1");

        (await game.ActivateAsync(game.Alice, activation)).Should().BeTrue();
        source.Zone.Should().Be(ZoneType.Graveyard);
        creature.HasEffectiveKeyword("Haste").Should().BeFalse();
        await game.ResolveAsync();

        creature.HasEffectiveKeyword("Haste").Should().BeTrue();
        opposing.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AnEmptyHandOrADecisionToDeclineLeavesTheLibraryAlone(bool reunion, bool hasCard)
    {
        using var game = new TestGame(new(Deck: ["Island", "Mountain"]));
        var you = game.Alice;
        var hand = hasCard ? game.Place(you, "Forest", ZoneType.Hand) : null;
        if (hasCard) game.Script(you).QueueYesNo(false);
        var top = you.Zones.Library.CardsView.ToArray();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        var source = await Fire(game, you, reunion);
        await game.ResolveAsync();
        firings.Should().ContainSingle(firing => ReferenceEquals(firing.Ability.Source, source));
        you.Zones.Library.CardsView.Should().Equal(top);
        you.Zones.Hand.CardsView.Should().Equal(hand is null ? [] : [hand]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(TriggerFamily, Scenario.ThreeSeats, Partition = Partition)]
    [ProvesFamily(TriggerFamily, Scenario.ControlChange, Partition = Partition)]
    public async Task TheThirdSeatKeepsItsFiringAfterControlOfThePermanentChanges(bool reunion)
    {
        using var game = new TestGame(new(Deck: ["Mountain"]), new(Deck: ["Swamp"]), new(Deck: ["Island", "Forest"]));
        var you = game.Carol;
        Permanent source;
        if (reunion)
        {
            source = (Permanent)game.Place(game.Alice, Reunion, ZoneType.Hand);
            game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, you);
        }
        else
        {
            source = (Permanent)game.Place(game.Alice, Monument);
            game.Services.Effects.Register(ControlEffects.Gain(source, you));
            await Cast(game, you, "Grizzly Bears", "1G");
        }
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));

        await PayAndCheck(game, you, source, reunion ? 2 : 1);
        game.Alice.Zones.Library.CardsView.Should().ContainSingle().Which.Name.Should().Be("Mountain");
        game.Bob.Zones.Library.CardsView.Should().ContainSingle().Which.Name.Should().Be("Swamp");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(TriggerFamily, Scenario.Copy, Partition = Partition)]
    public async Task ACopyUsesItsOwnControllersDiscardAndDraw(bool reunion)
    {
        using var game = new TestGame(new(Deck: ["Mountain"]), carol: new(Deck: ["Island", "Forest"]));
        var original = (Permanent)game.Place(game.Alice, reunion ? Reunion : Monument);
        var copy = TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones).Should().ContainSingle().Which;
        if (!reunion) await Cast(game, game.Carol, "Grizzly Bears", "1G");

        await PayAndCheck(game, game.Carol, copy, reunion ? 2 : 1);
        game.Alice.Zones.Library.CardsView.Should().ContainSingle().Which.Name.Should().Be("Mountain");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(TriggerFamily, Scenario.Replacement, Partition = Partition)]
    public async Task TheDiscardIsPaidBeforeTheFirstDrawReplacementAndEachDrawIsSeparate(bool reunion)
    {
        using var game = new TestGame(new(Deck: ["Island", "Mountain", "Forest"]));
        var you = game.Alice;
        var top = you.Zones.Library.CardsView.ToArray();
        var discarded = game.Place(you, "Swamp", ZoneType.Hand);
        ChooseDiscard(game, you, discarded);
        var attempts = 0;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (draw, _) => draw.Player == you && ++attempts == 1,
            (_, _) =>
            {
                discarded.Zone.Should().Be(ZoneType.Graveyard);
                return null;
            }, oneShot: false));
        var source = await Fire(game, you, reunion);
        var events = game.Record<DiscardedEvent>();
        await game.ResolveAsync();

        events.Should().ContainSingle().Which.Source.Should().BeSameAs(source);
        attempts.Should().Be(reunion ? 2 : 1);
        you.Zones.Hand.CardsView.Should().Equal(reunion ? [top[0]] : []);
        you.Zones.Library.CardsView.Should().Equal(top.Skip(reunion ? 1 : 0));
    }

    private static async Task<Permanent> Fire(TestGame game, Player actor, bool reunion)
    {
        if (reunion) return (Permanent)game.Enter(actor, Reunion);
        var source = (Permanent)game.Place(actor, Monument);
        await Cast(game, actor, "Grizzly Bears", "1G");
        return source;
    }

    private static async Task Cast(TestGame game, Player actor, string name, string mana)
    {
        game.SetTurn(actor);
        var spell = game.Place(actor, name, ZoneType.Hand);
        game.AddMana(actor, mana);
        (await game.CastAsync(actor, spell)).Should().BeTrue();
    }

    internal static async Task PlayCard(TestGame game, Player actor, ICard source, bool reunion)
    {
        if (!reunion) await Cast(game, actor, "Grizzly Bears", "1G");
        await PayAndCheck(game, actor, source, reunion ? 2 : 1);
    }

    private static void ChooseDiscard(TestGame game, Player player, ICard card)
    {
        var script = game.Script(player);
        script.QueueYesNo(true);
        if (player.Zones.Hand.Count > 1)
            script.QueueChoice(options => [options.Single(option => ReferenceEquals(option, card))]);
    }

    private static async Task PayAndCheck(TestGame game, Player actor, ICard source, int count)
    {
        var discard = game.Place(actor, "Swamp", ZoneType.Hand);
        var draws = actor.Zones.Library.CardsView.Take(count).ToArray();
        draws.Should().HaveCount(count);
        ChooseDiscard(game, actor, discard);
        var events = game.Record<DiscardedEvent>();
        await game.ResolveAsync();
        events.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Card = discard, Source = source, Player = actor, WasCost = true });
        actor.Zones.Hand.CardsView.Should().Equal(draws);
    }
}
