using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5994 — the family of lines that are wholly "this object is every creature type" (CR 702.73a), the keyword
/// Changeling and the same ability in words. Every card whose line the family reads is every creature type in its
/// owner's library, graveyard, exile and hand, where Gilt-Leaf Palace reveals it as an Elf card (CR 604.3), and then
/// on the battlefield, where Elvish Archdruid pumps it, or on the stack as a Kindred spell.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(ChangelingFamily))]
[PlaysFamily("changeling")]
public sealed class ChangelingInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Plays(name, Variant.Plain));

    /// <summary>Cards whose line does not hold yet in these games, sorted by
    /// name, each value starting with its open item. They are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("changeling");

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryChangelingLine_MakesItsCardEveryCreatureType(string name) => Plays(name, Variant.Plain);

    /// <summary>The card's game under a generated scenario.</summary>
    internal static async Task Plays(string name, Variant variant)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var owner = table.Owner;

        // Off the battlefield and the stack a card is its owner's (CR 108.3).
        foreach (var zone in new[] { ZoneType.Library, ZoneType.Graveyard, ZoneType.Exile })
            IsEveryCreatureType(game.Place(owner, name, zone), $"{name} in {zone} (CR 604.3)");

        IsEveryCreatureType(game.Place(owner, name, ZoneType.Hand), $"{name} in a hand (CR 604.3)");
        game.SetTurn(owner);
        var palace = (Permanent)game.Place(owner, "Gilt-Leaf Palace", ZoneType.Hand);
        game.Script(owner).QueueYesNo(true);
        (await game.ActAsync(owner, new PriorityAction.PlayLand(palace))).Should().BeTrue();
        palace.IsTapped.Should().BeFalse($"{name} is revealed from the hand as an Elf card (CR 604.3)");
        game.SetTurn(table.Active);

        if (LineText.IsA(row, "Instant") || LineText.IsA(row, "Sorcery")) await OnTheStack(game, table, name);
        else OnTheBattlefield(game, table, name);
    }

    private static void OnTheBattlefield(TestGame game, Table table, string name)
    {
        var card = table.Put(name);
        IsEveryCreatureType(card, $"{name} on the battlefield (CR 613.3)");
        if (card is not Creature body) return;

        var before = (body.Power, body.Toughness);
        game.Place(table.You, "Elvish Archdruid");
        (body.Power, body.Toughness).Should().Be((before.Power + 1, before.Toughness + 1),
            $"{name} is another Elf its controller's Archdruid pumps (CR 702.73a)");
        if (ReferenceEquals(table.Owner, table.You)) return;
        game.Place(table.Owner, "Elvish Archdruid");
        (body.Power, body.Toughness).Should().Be((before.Power + 1, before.Toughness + 1),
            $"{name} is not an Elf its owner controls (CR 109.5)");
    }

    // CR 601.2a, 707.10 — a Kindred instant or sorcery is every creature type as a spell, and so is a copy of it.
    private static async Task OnTheStack(TestGame game, Table table, string name)
    {
        var you = table.You;
        var card = game.Place(table.Owner, name, ZoneType.Hand);
        var copy = table.Variant == Variant.Copy;
        var spell = game.PushSpell(copy ? table.Owner : you, card);
        IsEveryCreatureType(spell.Card, $"{name} as a spell");
        if (!copy) return;

        var copies = new List<(Player Controller, bool Every)>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is Majik.Core.Spells.Spell { IsCopy: true } added)
                copies.Add((added.Controller!, Missing(added.Card).Count == 0));
        });
        var reverberate = game.Place(you, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(you, "RR");
        (await game.CastAsync(you, reverberate, spell)).Should().BeTrue();
        await game.ResolveAsync();
        copies.Should().ContainSingle("Reverberate copies the spell").Which.Should().Be((you, true),
            $"the copy of {name} is every creature type (CR 707.2)");
    }

    private static List<CardSubtype> Missing(ICard card) =>
        [.. CreatureTypes.AllSubtypes.Where(type => !CurrentCharacteristics.HasSubtype(card, type))];

    internal static void IsEveryCreatureType(ICard card, string because) =>
        Missing(card).Should().BeEmpty($"{because}: it is every creature type");

    // ── The reader ──────────────────────────────────────────────────────

    [Theory]
    [InlineData("Creature — Shapeshifter", "Woodland Changeling", "Changeling (This card is every creature type.)", "changeling")]
    [InlineData("Kindred Instant — Shapeshifter", "Nameless Inversion", "Changeling", "changeling")]
    [InlineData("Kindred Artifact — Shapeshifter", "Firdoch Core", "Changeling", "changeling")]
    [InlineData("Legendary Creature — Illusion", "Mistform Ultimus",
        "Mistform Ultimus is every creature type (even if this card isn't on the battlefield).", "every-type")]
    public void TheReader_TakesTheCharacteristicDefiningLine_AndRendersItBack(
        string typeLine, string name, string line, string parameters)
    {
        var card = new CardEntity { Name = name, TypeLine = typeLine, OracleText = line };
        var printed = PrintedLines.Of(card).Single(l => l.Number == 1);
        var reading = Family.Read(card, printed);

        reading!.Parameters.Should().Be(parameters);
        var rendered = Family.TryRender(reading)!;
        rendered.Should().Be(printed.RecordText);
        Family.Read(card, rendered).Should().Be(reading);
        Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
    }

    // CR 604.3a — a grant, a token's ability and a copy's exception are not the card's own characteristic-defining ability.
    [Theory]
    [InlineData("Creature — Shapeshifter", "Create a 1/1 colorless Shapeshifter creature token with changeling.")]
    [InlineData("Creature — Shapeshifter", "You may have this creature enter as a copy of any creature, except it has changeling.")]
    [InlineData("Creature — Shapeshifter", "Changeling, flying")]
    [InlineData("Creature — Shapeshifter", "Creatures you control gain all creature types until end of turn.")]
    [InlineData("Enchantment — Aura", "Enchanted creature is every creature type.")]
    [InlineData("Artifact — Equipment", "Equipped creature gets +1/+0 and is every creature type.")]
    public void TheReader_RefusesEveryOtherWording(string typeLine, string line) =>
        Family.Read(new CardEntity { Name = "Changeling Creature", TypeLine = typeLine }, line).Should().BeNull();

    [Fact]
    public void TheReader_RefusesACardOfTwoFaces_AndALineInASection()
    {
        Family.Read(new CardEntity { Name = "A // B", TypeLine = "Creature — Elf // Instant" }, "Changeling").Should().BeNull();
        Family.Read(new CardEntity
        {
            Name = "Level Changeling",
            TypeLine = "Creature — Shapeshifter",
            OracleText = "Level up {1}\nLEVEL 1+\n3/3\nChangeling",
        }, "Changeling").Should().BeNull("a level band's line is conditional (CR 711.2)");
    }

    // ── Every zone (CR 604.3) ───────────────────────────────────────────

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.Characteristic, "Woodland Changeling", "Changeling")]
    public async Task AChangeling_IsFoundByEveryReader_InEveryZone()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Woodland Changeling", .. ScenarioKit.Library]));
        var alice = game.Alice;

        // Hand: Secluded Glen reveals a Faerie card.
        game.Place(alice, "Woodland Changeling", ZoneType.Hand);
        var glen = (Permanent)game.Place(alice, "Secluded Glen", ZoneType.Hand);
        game.Script(alice).QueueYesNo(true);
        (await game.ActAsync(alice, new PriorityAction.PlayLand(glen))).Should().BeTrue();
        glen.IsTapped.Should().BeFalse();

        // Library: Goblin Matron searches for a Goblin card.
        var searched = alice.Zones.Library.GetCards().Single(c => c.Name == "Woodland Changeling");
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueLibraryPick(cards => cards.Single(c => ReferenceEquals(c, searched)));
        await game.EnterAsync(alice, "Goblin Matron");
        await game.ResolveAsync();
        searched.Zone.Should().Be(ZoneType.Hand, "the Matron finds it as a Goblin card");

        // Battlefield: two tribes' lords pump the one object.
        var bearer = (Creature)game.Place(alice, "Woodland Changeling");
        game.Place(alice, "Elvish Archdruid");
        game.Place(alice, "Goblin King");
        (bearer.Power, bearer.Toughness).Should().Be((4, 4));
        bearer.HasEffectiveKeyword("Mountainwalk").Should().BeTrue("Goblin King gives other Goblins mountainwalk");
    }

    // CR 601.2f — Goblin Warchief makes a Goblin spell cost {1} less, whatever its card types.
    [Theory]
    [InlineData("Woodland Changeling", "G")]
    [InlineData("Nameless Inversion", "B")]
    public async Task AChangelingSpell_IsAGoblinSpell(string name, string mana)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.Place(alice, "Goblin Warchief");
        var target = game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(alice, name, ZoneType.Hand);
        game.AddMana(alice, mana);

        (await game.CastAsync(alice, spell, name == "Nameless Inversion" ? [target] : [])).Should().BeTrue("it costs {1} less");
        IsEveryCreatureType(spell, $"{name} on the stack");
        await game.ResolveAsync();
        alice.ManaPool.Counts.Total.Should().Be(0);
    }

    // CR 702.73a, 601.2 — the mana of Cavern of Souls naming Elf casts it, and it cannot be countered.
    [Fact]
    public async Task CavernOfSouls_NamingElf_CastsAChangelingThatCannotBeCountered()
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.Script(alice).QueueChoice(options => [options.Single(o => o.ToString() == "Elf")]);
        var cavern = (Permanent)await game.EnterAsync(alice, "Cavern of Souls");
        var changeling = game.Place(alice, "Woodland Changeling", ZoneType.Hand);
        var counter = game.Place(bob, "Counterspell", ZoneType.Hand);
        game.AddMana(alice, "C");
        var restricted = cavern.Abilities.OfType<ManaAbility>().Last();
        (await game.ActAsync(alice, new PriorityAction.ActivateManaAbility(cavern, restricted))).Should().BeTrue();

        (await game.CastAsync(alice, changeling)).Should().BeTrue("a changeling creature spell is an Elf creature spell");
        game.AddMana(bob, "UU");
        (await game.CastAsync(bob, counter, game.Services.Stack.Top!)).Should().BeTrue();
        await game.ResolveAsync();

        changeling.Zone.Should().Be(ZoneType.Battlefield, "it was not countered");
    }

    // ── Layers (CR 613.3, 613.7, 613.1d, 613.1f) ────────────────────────

    [Fact]
    public async Task ALaterTypeLosingEffect_AppliesOverTheCharacteristic_UntilItEnds()
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library));
        var alice = game.Alice;
        var changeling = (Creature)game.Place(alice, "Woodland Changeling");
        var other = (Creature)game.Place(alice, "Woodland Changeling");
        game.Place(alice, "Elvish Archdruid");
        var growth = game.Place(alice, "Giant Growth", ZoneType.Hand);
        var inversion = game.Place(alice, "Nameless Inversion", ZoneType.Hand);
        game.SetTurn(alice);
        game.AddMana(alice, "GGB");
        (await game.CastAsync(alice, growth, changeling)).Should().BeTrue();
        await game.ResolveAsync();
        (await game.CastAsync(alice, inversion, changeling)).Should().BeTrue();
        await game.ResolveAsync();

        CurrentCharacteristics.HasSubtype(changeling, CardSubtype.Elf).Should().BeFalse();
        CurrentCharacteristics.Subtypes(changeling).Where(CreatureTypes.IsCreatureType).Should().BeEmpty();
        // 2/2, +3/+3 and +3/-3, and no Archdruid bonus.
        (changeling.Power, changeling.Toughness).Should().Be((8, 2));
        (other.Power, other.Toughness).Should().Be((3, 3), "the other changeling is untouched");

        await game.RunTurnAsync(alice);

        IsEveryCreatureType(changeling, "after the effect ends in cleanup (CR 514.2)");
        (changeling.Power, changeling.Toughness).Should().Be((3, 3));
    }

    [Fact]
    public void ASetType_WinsOverTheCharacteristic()
    {
        using var game = new TestGame();
        var changeling = (Permanent)game.Place(game.Alice, "Woodland Changeling");
        using (game.Game.EnterScope())
        {
            game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(changeling));
            game.Services.Effects.Register(TypeEffects.AddSubtype(changeling, CardSubtype.Frog));
        }

        CurrentCharacteristics.Subtypes(changeling).Should().Equal(CardSubtype.Frog);
    }

    [Fact]
    public async Task LosingAllAbilities_DoesNotUndoTheCharacteristic()
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        var alice = game.Alice;
        var changeling = (Creature)game.Place(alice, "Woodland Changeling");
        await game.EnterAsync(alice, "Dress Down");
        await game.ResolveAsync();

        IsEveryCreatureType(changeling, "layer 4 applies before abilities are lost in layer 6 (CR 613.1d, 613.1f)");

        // A spell that asks for a Goblin still finds one.
        var grenade = game.Place(alice, "Goblin Grenade", ZoneType.Hand);
        game.AddMana(alice, "R");
        (await game.CastAsync(alice, grenade, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();
        changeling.Zone.Should().Be(ZoneType.Graveyard, "it was sacrificed as a Goblin");
        game.Bob.LifeTotal.Should().Be(15);
    }

    // ── "Choose a creature type" ────────────────────────────────────────

    [Theory]
    [InlineData("Adaptive Automaton")]
    [InlineData("Metallic Mimic")]
    public async Task AChosenType_IsOneOfTheChangelings(string chooser)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var there = (Creature)game.Place(alice, "Woodland Changeling");
        game.Script(alice).QueueChoice(options => [options.Single(o => o.ToString() == "Merfolk")]);
        await game.EnterAsync(alice, chooser);
        await game.ResolveAsync();
        var entered = (Creature)game.Place(alice, "Woodland Changeling", ZoneType.Hand);
        game.SetTurn(alice);
        game.AddMana(alice, "1G");
        (await game.CastAsync(alice, entered)).Should().BeTrue();
        await game.ResolveAsync();

        if (chooser == "Adaptive Automaton")
        {
            (there.Power, there.Toughness).Should().Be((3, 3));
            (entered.Power, entered.Toughness).Should().Be((3, 3));
        }
        else
        {
            entered.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1, "it entered as a Merfolk");
            there.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        }
    }

    // CR 614.12 — what reads the types of a permanent as it enters sees them all, with no effect changing a type yet:
    // Grumgully's counter is for a creature that is no Human. One card of each way a changeling is built: its
    // definition, its card data, and a factory.
    [Theory]
    [InlineData("Woodland Changeling")]
    [InlineData("Skeletal Changeling")]
    [InlineData("Mutable Explorer")]
    public async Task AsItEnters_AChangelingIsAHuman(string name)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.Place(alice, "Grumgully, the Generous");
        var bears = (Creature)await game.EnterAsync(alice, "Grizzly Bears");
        var changeling = (Creature)await game.EnterAsync(alice, name);

        bears.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        changeling.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0, "it enters as a Human (CR 702.73a)");
    }

    // The bot takes the first type offered: the chooser's commonest, where each changeling counts for every type.
    [Fact]
    public async Task TheTypesOffered_CountAChangelingForEveryType()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.Place(alice, "Woodland Changeling");
        game.Place(alice, "Woodland Changeling");
        game.Place(alice, "Mons's Goblin Raiders");
        game.Place(alice, "Mons's Goblin Raiders");
        IReadOnlyList<string> offered = [];
        game.Script(alice).QueueChoice(options =>
        {
            offered = [.. options.Select(o => o.ToString()!)];
            return [options[0]];
        });
        var automaton = await game.EnterAsync(alice, "Adaptive Automaton");

        // Goblin: two changelings and two Goblins. Construct: two changelings and the Automaton. Any other type: two.
        CreatureTypes.ChosenFor(automaton).Should().Be("Goblin", "four of its controller's creatures are Goblins");
        CreatureTypes.Ranked(alice, game.Players, againstOpponents: false).Take(3).Should().Equal("Goblin", "Construct", "Advisor");
        offered[0].Should().Be("Goblin");
    }

    // A land chooses with no creature of its own to count: two changelings and a Goblin make Goblin the commonest type.
    [Fact]
    public async Task CavernOfSouls_IsOfferedTheTypeAChangelingAndAGoblinShare_First()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.Place(alice, "Woodland Changeling");
        game.Place(alice, "Woodland Changeling", ZoneType.Hand);
        game.Place(alice, "Mons's Goblin Raiders");
        game.Script(alice).QueueChoice(options => [options[0]]);

        var cavern = await game.EnterAsync(alice, "Cavern of Souls");

        CreatureTypes.ChosenFor(cavern).Should().Be("Goblin");
    }

    // ── Copies (CR 707.2) ───────────────────────────────────────────────

    [Fact]
    public async Task ACopyOfAChangeling_IsEveryCreatureType_EvenOnceTheOriginalIsGone()
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var original = (Permanent)game.Place(alice, "Woodland Changeling");
        var token = TokenFactory.CreateCopies(original, bob, 1, game.Services.Zones).Single();
        game.Script(bob).QueueYesNo(true);
        game.Script(bob).QueueChoice(options => [options.Single(o => ReferenceEquals(o, original))]);
        var image = (Permanent)await game.EnterAsync(bob, "Phantasmal Image");

        IsEveryCreatureType(image, "Phantasmal Image copying a changeling");
        CurrentCharacteristics.HasSubtype(image, CardSubtype.Illusion).Should().BeTrue();
        var snapshot = StateSnapshotter.SnapshotCard(image, bob);
        snapshot.Subtypes.Should().HaveCount(CreatureTypes.AllSubtypes.Count);
        snapshot.FaceStatus!.SelectionSource.Faces!.Single().TypeLine.Split(' ').Should()
            .BeEquivalentTo("Creature", "—", "Shapeshifter", "Illusion");
        snapshot.Keywords.Should().Contain(Changeling.Keyword);
        snapshot.UnprovenKeywords.Should().NotContain(Changeling.Keyword);
        game.Leave(original, ZoneType.Exile);
        IsEveryCreatureType(token, "the token copy");
        IsEveryCreatureType(image, "the Image, once the original has left");
    }

    [Fact]
    public async Task AChangelingThatBecomesACopyOfABear_IsOnlyABear_UntilTheEffectEnds()
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library));
        var alice = game.Alice;
        var changeling = (Permanent)game.Place(alice, "Woodland Changeling");
        var bear = (Permanent)game.Place(alice, "Grizzly Bears");
        game.SetTurn(alice);
        using (game.Game.EnterScope())
            CopyEffects.RegisterCopy(game.Services.Effects, changeling, bear, expiresAtEndOfTurn: true);

        CurrentCharacteristics.Subtypes(changeling).Should().Equal(CardSubtype.Bear);
        await game.RunTurnAsync(alice);
        IsEveryCreatureType(changeling, "once the copy effect ends");
    }

    // CR 707.2 — a type-losing effect is not a copiable value.
    [Fact]
    public async Task ACopyOfAChangelingThatLostItsTypes_HasThemAll()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var changeling = (Permanent)game.Place(alice, "Woodland Changeling");
        using (game.Game.EnterScope())
            game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(changeling));
        CurrentCharacteristics.HasSubtype(changeling, CardSubtype.Elf).Should().BeFalse();

        var token = TokenFactory.CreateCopies(changeling, alice, 1, game.Services.Zones).Single();

        IsEveryCreatureType(token, "the copy takes the printed ability");
        await game.ResolveAsync();
    }

    // ── Face down, moves and control (CR 708.2a, 400.7, 110.2) ──────────

    [Fact]
    public async Task AFaceDownChangeling_HasNoCreatureType_UntilItIsTurnedUp()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Woodland Changeling", .. ScenarioKit.Library]));
        var alice = game.Alice;
        var bears = game.Place(alice, "Grizzly Bears");
        var shift = game.Place(alice, "Reality Shift", ZoneType.Hand);
        game.AddMana(alice, "1U");
        (await game.CastAsync(alice, shift, bears)).Should().BeTrue("its controller manifests the top card");
        await game.ResolveAsync();
        var manifested = alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsFaceDown);

        CurrentCharacteristics.Subtypes(manifested).Should().BeEmpty("a face-down permanent has no subtypes (CR 708.2a)");
        game.AddMana(alice, "1G");
        (await game.ActAsync(alice, new PriorityAction.TurnFaceUp(manifested))).Should().BeTrue("CR 116.2b: a special action");
        var up = (Permanent)alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Woodland Changeling");
        IsEveryCreatureType(up, "face up again");
    }

    [Fact]
    public async Task BouncedAndRecast_UnderAnotherPlayersControl_ItIsStillEveryType()
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var changeling = (Creature)game.Place(alice, "Woodland Changeling");
        var unsummon = game.Place(alice, "Unsummon", ZoneType.Hand);
        game.AddMana(alice, "U");
        (await game.CastAsync(alice, unsummon, changeling)).Should().BeTrue();
        await game.ResolveAsync();
        IsEveryCreatureType(changeling, "bounced to its owner's hand (CR 400.7)");
        game.AddMana(alice, "1G");
        (await game.CastAsync(alice, changeling)).Should().BeTrue();
        await game.ResolveAsync();
        IsEveryCreatureType(changeling, "cast again");

        game.Place(alice, "Elvish Archdruid");
        game.Place(bob, "Elvish Archdruid");
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(changeling, bob));
        (changeling.Power, changeling.Toughness).Should().Be((3, 3), "only its controller's Archdruid pumps it");
    }

    [Fact]
    public async Task TwoChangelingsMovedAtOnce_WithAReplacement_KeepTheirTypesInExile()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var first = game.Place(alice, "Woodland Changeling");
        var second = game.Place(alice, "Avian Changeling");
        game.SetTurn(alice);
        var wrath = game.Place(alice, "Day of Judgment", ZoneType.Hand);
        game.AddMana(alice, "2WW");
        (await game.CastAsync(alice, wrath)).Should().BeTrue();
        await game.ResolveAsync();

        foreach (var card in new[] { first, second })
        {
            card.Zone.Should().Be(ZoneType.Exile, "Rest in Peace (CR 614.1a)");
            IsEveryCreatureType(card, $"{card.Name} in exile");
        }
    }

    [Fact]
    public async Task ThreeSeats_NamelessInversionOnAThirdPlayersChangeling_TakesEveryType()
    {
        using var game = new TestGame(carol: new());
        var (alice, carol) = (game.Alice, game.Carol);
        var theirs = (Creature)game.Place(carol, "Woodland Changeling");
        var others = (Creature)game.Place(game.Bob, "Woodland Changeling");
        game.Place(carol, "Elvish Archdruid");
        game.Place(game.Bob, "Elvish Archdruid");
        game.Place(alice, "Goblin King");
        var inversion = game.Place(alice, "Nameless Inversion", ZoneType.Hand);
        game.SetTurn(alice);
        game.AddMana(alice, "1B");
        (await game.CastAsync(alice, inversion, theirs)).Should().BeTrue();
        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Graveyard, "2/2 with no lord left to it gets +3/-3");
        IsEveryCreatureType(theirs, "a new object in its owner's graveyard (CR 400.7)");
        (others.Power, others.Toughness).Should().Be((4, 4), "both other lords still find it");
    }

    // The printed-structure guard takes every type only from a card whose own line gives them.
    [Fact]
    public void TheStructureGuard_StillFailsOnATypeNoLineGives()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Grizzly Bears")!;
        using var game = new TestGame();
        var bears = (Card)game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        PrintedStructure.Compare(row, bears, game.Alice).IsProved.Should().BeTrue();

        bears.AddSubtypes([CardSubtype.Goblin]);

        PrintedStructure.Compare(row, bears, game.Alice).Differences.Should().ContainSingle()
            .Which.Should().Contain("subtypes").And.Contain("Goblin");
    }

    // ── Tokens (CR 111.4) ───────────────────────────────────────────────

    [Fact]
    public void ATokenWithChangeling_IsEveryCreatureType_AndSoIsACopyOfIt()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        using var scope = game.Game.EnterScope();
        var token = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(
            1, 1, [CardSubtype.Shapeshifter], [Majik.Core.Cards.Changeling.Keyword], []), alice, game.Services.Zones);
        var copy = TokenFactory.CreateCopies(token, alice, 1, game.Services.Zones).Single();

        IsEveryCreatureType(token, "the token");
        IsEveryCreatureType(copy, "its copy");
    }

    // ── Forks and replay ────────────────────────────────────────────────

    [Fact]
    public void AForkOfAGame_HasTheSameTypes_AndWhatHappensInItStaysThere()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var changeling = (Creature)game.Place(alice, "Woodland Changeling");
        game.Place(alice, "Elvish Archdruid");
        var buried = game.Place(alice, "Woodland Changeling", ZoneType.Graveyard);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var copied = (Creature)fork.State.CardMap[changeling.InstanceId];

        IsEveryCreatureType(copied, "the fork's changeling");
        IsEveryCreatureType(fork.State.CardMap[buried.InstanceId], "the card in the fork's graveyard");
        (copied.Power, copied.Toughness).Should().Be((3, 3));
        using (fork.Game.EnterScope())
            fork.Game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(copied));
        CurrentCharacteristics.HasSubtype(copied, CardSubtype.Elf).Should().BeFalse();
        IsEveryCreatureType(changeling, "the live game is not the fork");
        (changeling.Power, changeling.Toughness).Should().Be((3, 3));
    }

    [Fact]
    public async Task ASavedGame_ComesBackWithEveryType()
    {
        GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: ["Woodland Changeling", "Elvish Archdruid", "Goblin King"], Graveyard: ["Woodland Changeling"]),
            new Seat()).Facade;
        static (int, int, bool) Lords(GameFacade facade)
        {
            var changeling = facade.Seats[0].Zones.Battlefield.GetCards().OfType<Creature>().Single(c => c.Name == "Woodland Changeling");
            return (changeling.Power, changeling.Toughness, changeling.HasEffectiveKeyword("Mountainwalk"));
        }
        static List<CardSubtype> TypesIn(GameFacade facade, ZoneType zone) =>
            [.. CurrentCharacteristics.Subtypes(facade.Seats[0].Zones.GetZone(zone).GetCards().Single(c => c.Name == "Woodland Changeling")).Order()];

        // A replayed game mints new ids, which the fingerprint prints after each name.
        static string Fingerprint(GameFacade facade) =>
            Regex.Replace(StateFingerprint.Of(facade.Seats, facade.LiveStack, 0), "#[0-9a-f]{6}", "");

        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(19)).WaitAsync(HangGuard.Bound);
        for (var asked = 0; asked < 6; asked++)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            GameCommand answer = prompt.ExpectedKinds.Contains(nameof(MulliganCommand)) ? new MulliganCommand(true) : new PassPriorityCommand();
            await game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;
        using var restored = await GameFacade.FromSnapshot(saved, Position).WaitAsync(HangGuard.Bound);

        Lords(restored).Should().Be((4, 4, true)).And.Be(Lords(game));
        Fingerprint(restored).Should().Be(Fingerprint(game));
        foreach (var zone in new[] { ZoneType.Battlefield, ZoneType.Graveyard })
            TypesIn(restored, zone).Should().HaveCountGreaterThan(200).And.Equal(TypesIn(game, zone));
    }

    // ── Three seats and concession (CR 800.4a) ──────────────────────────

    [Fact]
    public async Task ThreeSeats_AnOpponentsLordPumpsEveryChangeling_UntilThatPlayerConcedes()
    {
        using var game = new TestGame(carol: new());
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        var mine = (Creature)game.Place(alice, "Woodland Changeling");
        var theirs = (Creature)game.Place(bob, "Woodland Changeling");
        game.Place(carol, "Lord of Atlantis");

        foreach (var changeling in new[] { mine, theirs })
        {
            (changeling.Power, changeling.Toughness).Should().Be((3, 3), "it is a Merfolk (CR 702.73a)");
            changeling.HasEffectiveKeyword("Islandwalk").Should().BeTrue();
        }

        Task? concession = null;
        game.SetTurn(carol);
        game.Script(carol).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            concession = game.Game.ConcedeWhenNextChecked(carol);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        await Assert.IsAssignableFrom<Task>(concession).WaitAsync(HangGuard.Bound);

        foreach (var changeling in new[] { mine, theirs })
        {
            (changeling.Power, changeling.Toughness).Should().Be((2, 2), "the Lord left with its owner (CR 800.4a)");
            changeling.HasEffectiveKeyword("Islandwalk").Should().BeFalse();
        }
    }
}
