using System.Collections.Immutable;
using System.Diagnostics;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using Spell = Majik.Core.Spells.Spell;
using WholeCardGames = Majik.Core.Api.Tests.WholeCards.WholeCards;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("strict admission, the observed tax and the existing whole-card games at two and four seats")]
public sealed class RepeatedSpellNounDiscountGames(ITestOutputHelper output)
{
    internal const string Slinger = "Gagh Slinger";
    internal const string Worf = "Worf, Chief Tactical Officer";
    internal const string Grid = "Defense Grid";
    internal const string Familiar = "Thunderscape Familiar";
    internal const string Omen = "Whirlwing Stormbrood // Dynamic Soar";
    private const string Altar = "Phyrexian Altar";

    private static readonly string[] Cohort =
    [
        "Ballyrush Banneret", "Bosk Banneret", "Frogtosser Banneret", Slinger, "Nightscape Familiar",
        "Stonybrook Banneret", "Stormscape Familiar", "Sunscape Familiar", "Thornscape Familiar", Familiar,
    ];

    public static TheoryData<string, int> CohortAtEachTable()
    {
        var rows = new TheoryData<string, int>();
        foreach (var name in Cohort)
        {
            rows.Add(name, 2);
            rows.Add(name, 4);
        }
        return rows;
    }

    [Theory]
    [MemberData(nameof(CohortAtEachTable))]
    public async Task EveryReleasedCardCastsAndPaysBesideATax(string name, int seats)
    {
        var repo = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([name, Grid], repo, seats).Should().BeEmpty();
        var row = repo.GetByName(name)!;
        var reader = new SpellCostReductionFamily();
        var line = PrintedLines.Of(row).Single(l => reader.Read(row, l.RecordText) is not null);
        var reading = reader.Read(row, line.RecordText)!;
        var frame = SpellCostReductionProof.Frame(reading);
        var pair = (CostSpellFilter.Either)frame.Filter!;
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var you = game.Alice;
        game.Place(game.Bob, Grid);
        var source = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, KeywordLines.Mana(row.ManaCost));
        await CastAndCheck(game, you, source, row.ManaCost!);
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.Abilities.OfType<CostModifierAbility>().Should().ContainSingle().Which.Definition.Should().Be(frame);

        var builder = CardDefinition.Creature("Flash probe", "{2}{W}", 2, 2).WithKeyword("Flash");
        if (pair is { Left: CostSpellFilter.Subtype left, Right: CostSpellFilter.Subtype right })
            builder.WithSubtypes(left.Value, right.Value);
        else if (pair is { Left: CostSpellFilter.Color first, Right: CostSpellFilter.Color second })
            builder.WithColorIndicator(first.Value).WithColorIndicator(second.Value);
        else throw new InvalidOperationException($"Unexpected discount for {name}: {pair}");
        var cast = game.Place(you, DefinitionBuild.Build(builder.Build(), you), ZoneType.Hand);
        game.AddMana(you, "4W");
        Quote(game, you, cast).ManaCost.Should().Be("{1}{W}", "a dual match receives one discount");
        game.SetTurn(game.Bob);
        await CastAndCheck(game, you, cast, "{4}{W}");
        you.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
        cast.Zone.Should().Be(ZoneType.Battlefield);
        if (name == Slinger)
            game.Players.Skip(1).Select(seat => seat.LifeTotal).Should().OnlyContain(life => life == 19);

        await ExerciseOtherAbilities(game, row, (Permanent)source);
        if (seats == 4) await WholeCardGames.PlayAtFourSeats(name);
        else await WholeCardGames.Play(name);
    }

    private static async Task ExerciseOtherAbilities(TestGame game, CardEntity row, Permanent source)
    {
        var you = game.Alice;
        var foe = game.Bob;
        foreach (var keyword in row.Keywords.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (keyword.ToLowerInvariant())
            {
                case "haste":
                    CombatAbilities.HasHaste(source).Should().BeTrue();
                    break;
                case "defender":
                    BlockLegality.DefenderStopsAttack(source, game.Services.Effects).Should().BeTrue();
                    break;
                case "first strike":
                    CombatAbilities.HasFirstStrike(source).Should().BeTrue();
                    break;
                case "flying":
                case "islandwalk":
                    game.Place(foe, "Island");
                    var blocker = (Permanent)game.Place(foe, "Grizzly Bears");
                    BlockLegality.CanBlock(blocker, source, game.Services.Effects).Should().BeFalse(keyword);
                    break;
            }
        }

        if (!PrintedLines.Of(row).Any(line => new RegenerateSelfFamily().Read(row, line.RecordText) is not null)) return;
        var regenerate = source.Abilities.OfType<IActivatedAbility>().Should().ContainSingle().Subject;
        game.AddMana(you, "1B");
        (await game.ActivateAsync(you, regenerate)).Should().BeTrue();
        await game.ResolveAsync();
        var removal = game.Place(foe, "Shock", ZoneType.Hand);
        game.AddMana(foe, "R");
        (await game.CastAsync(foe, removal, source)).Should().BeTrue();
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.IsTapped.Should().BeTrue("the shield replaced destruction (CR 701.19a)");
    }

    [Theory]
    [InlineData("Warship Flight Crew", "{R}")]
    [InlineData("Oreskos Swiftclaw", "{W}")]
    [InlineData("Elvish Warrior", "{G}{G}")]
    [InlineData("Grizzly Bears", "{1}{G}")]
    [InlineData("Avian Changeling", "{1}{W}")]
    public async Task TheUnionUsesCurrentTypesAndKeepsColouredPips(string name, string price)
    {
        using var game = new TestGame();
        game.Place(game.Alice, Slinger);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "3RRGGWW");
        await CastAndCheck(game, game.Alice, spell, price);
    }

    [Fact]
    [SecondEffectCase]
    public async Task AStolenSourceAndItsCopyDiscountOnlyTheirOwnControllers()
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        var source = game.Place(you, Slinger);
        var first = game.Place(you, Worf, ZoneType.Hand);
        var opponent = game.Place(game.Bob, Worf, ZoneType.Hand);
        game.AddMana(you, "6UUUUWW");
        game.AddMana(game.Bob, "3WW");

        Quote(game, you, first).ManaCost.Should().Be("{1}{W}");
        var copySpell = game.Place(you, "Irenicus's Vile Duplication", ZoneType.Hand);
        (await game.CastAsync(you, copySpell, source)).Should().BeTrue();
        await game.ResolveAsync();
        Quote(game, you, first).ManaCost.Should().Be("{W}", "two sources reduce a dual match by one each");

        var thief = game.Enter(game.Bob, "Keiga, the Tide Star");
        game.Script(game.Bob).QueueTargets([source]);
        game.Leave(thief, ZoneType.Graveyard);
        await game.ResolveAsync();
        source.Controller.Should().BeSameAs(game.Bob);
        await CastAndCheck(game, you, first, "{1}{W}");
        await game.ResolveAsync();

        game.SetTurn(game.Bob);
        await CastAndCheck(game, game.Bob, opponent, "{1}{W}");
        await game.ResolveAsync();
        game.SetTurn(game.Carol);
        var third = game.Place(game.Carol, Worf, ZoneType.Hand);
        game.AddMana(game.Carol, "2W");
        await CastAndCheck(game, game.Carol, third, "{2}{W}");
    }

    [Fact]
    public async Task TheCostStaysLockedWhenTheReducerIsSacrificedForMana()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Slinger);
        var altar = (Permanent)game.Place(you, Altar);
        var spell = game.Place(you, Worf, ZoneType.Hand);
        game.AddMana(you, "1");
        game.Script(you).QueueManaFrom(altar);
        game.Script(you).QueueChoice(candidates => [candidates.Single(c => ReferenceEquals(c, source))]);

        await CastAndCheck(game, you, spell, "{1}{W}");
        source.Zone.Should().Be(ZoneType.Graveyard);
        you.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
        var next = game.Place(you, "Avian Changeling", ZoneType.Hand);
        game.AddMana(you, "2W");
        await CastAndCheck(game, you, next, "{2}{W}");
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ADoubleTypedEntrantTriggersOnceAgainstEachOpponent(int seats, bool teams)
    {
        var seatTeams = teams ? ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 1).Add(2, 0).Add(3, 1) : null;
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, seatTeams: seatTeams);
        var you = game.Alice;
        var source = game.Enter(you, Slinger);
        game.Services.Triggers.PendingCount.Should().Be(0, "the source is not another creature");
        var blink = game.Place(you, "Cloudshift", ZoneType.Hand);
        game.AddMana(you, "3WW");
        (await game.CastAsync(you, blink, source)).Should().BeTrue();
        await game.ResolveAsync();
        game.Players.Select(p => p.LifeTotal).Should().OnlyContain(life => life == 20, "the blinked source still excludes itself");

        var spell = game.Place(you, Worf, ZoneType.Hand);
        await CastAndCheck(game, you, spell, "{1}{W}");
        await game.ResolveAsync();
        var expected = (seats, teams) switch
        {
            (2, _) => new[] { 20, 19 },
            (4, true) => new[] { 20, 19, 20, 19 },
            _ => new[] { 20, 19, 19, 19 },
        };
        game.Players.Select(p => p.LifeTotal).Should().Equal(expected);
    }

    [Fact]
    [SecondEffectCase]
    public async Task TheColourOfTheChosenFaceDeterminesItsDiscount()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Familiar);
        var spell = (Card)game.Place(you, Omen, ZoneType.Hand);
        var target = (Permanent)game.Place(you, "Grizzly Bears");
        game.AddMana(you, "7UG");

        var choices = KeywordLines.Offer(game, you).CastOptions!.Where(o => o.CardInstanceId == spell.InstanceId).ToArray();
        choices.Select(o => o.ManaCost).Should().BeEquivalentTo(new[] { "{4}{U}", "{1}{G}" });
        var chosen = OfferedPriorityActions.For(game.Context(you)).OfType<PriorityAction.CastSpell>()
            .Single(o => o.Card == spell && o.AlternativeCost is AdventureAlternativeCost);
        game.Script(you).QueueTargets([target]);
        (await game.ActAsync(you, chosen)).Should().BeTrue();
        game.Services.Stack.Top.Should().BeOfType<Spell>().Which.TotalManaSpentThisCast.Should().Be(2);
        await game.ResolveAsync();
        target.GetEffectivePower().Should().Be(5);
    }

    [Fact]
    public async Task TheDiscountAppliesToASpellCastThroughAnExilePermission()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Slinger);
        var spell = game.Place(you, Worf, ZoneType.Library);
        var permission = game.Place(you, "Act on Impulse", ZoneType.Hand);
        game.AddMana(you, "3RW");
        (await game.CastAsync(you, permission)).Should().BeTrue();
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Exile);
        Quote(game, you, spell, "FromExile").ManaCost.Should().Be("{1}{W}");
        var fromExile = OfferedPriorityActions.For(game.Context(you)).OfType<PriorityAction.CastSpell>().Single(o => o.Card == spell);
        (await game.ActAsync(you, fromExile)).Should().BeTrue();
        game.Services.Stack.Top.Should().BeOfType<Spell>().Which.TotalManaSpentThisCast.Should().Be(2);
        you.ManaPool.Total.Should().Be(0);
    }

    [Fact]
    public async Task ASpellCopyCostsNothingAndIsNotCast()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, "Nightscape Familiar");
        var original = game.Place(you, "Searing Spear", ZoneType.Hand);
        var copier = game.Place(you, "Twincast", ZoneType.Hand);
        game.AddMana(you, "RUU");
        Quote(game, you, original).ManaCost.Should().Be("{R}");
        (await game.CastAsync(you, original, game.Bob)).Should().BeTrue();
        var target = game.Services.Stack.Top.Should().BeOfType<Spell>().Subject;
        var copies = game.Record<SpellCopiedEvent>();
        (await game.CastAsync(you, copier, target)).Should().BeTrue();
        game.Script(you).QueueTargets([game.Bob]);
        await game.ResolveAsync();

        copies.Should().ContainSingle().Which.Spell.Should().BeOfType<Spell>().Which.TotalManaSpentThisCast.Should().Be(0);
        you.SpellsCastThisTurn.Should().Be(2, "the original and its copier were cast");
        you.ManaPool.Total.Should().Be(0);
        game.Bob.LifeTotal.Should().Be(14);
    }

    [Theory(Skip = "Blocked by https://github.com/Majik-Gaming/majik/issues/5321")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AContinuousEffectOnSpellsChangesThePriceWithoutChangingItsPips(bool changesColour)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, changesColour ? "Nightscape Familiar" : Slinger);
        var effectSource = (Permanent)game.Place(game.Bob, Grid);
        var spell = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var affected = Selector.Spells(ObjectFilter.Named(spell.Name));
        var layer = changesColour ? Layer.Color : Layer.Type;
        LayerPart change = changesColour
            ? new LayerPart.Color(ColorChange.Set(ManaColor.Blue))
            : new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Klingon]));
        game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(affected, change), layer, effectSource));
        game.AddMana(you, "1G");
        await CastAndCheck(game, you, spell, "{G}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TheBotCastsWithOnlyTheDiscountedManaAvailable(int sources)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Mountain", 10).ToArray());
        using var game = new TestGame(deck);
        var you = game.Alice;
        for (var i = 0; i < sources; i++) game.Place(you, Slinger);
        for (var i = 0; i < 3 - sources; i++) game.Place(you, "Plains");
        var cast = game.Place(you, Worf, ZoneType.Hand);
        game.SetAgent(you, BotSeat.Create(you, "Default", seed: 9, "heuristic"));
        await game.BeginStepAsync(Majik.Core.StateMachine.StepStateType.PreCombatMain);
        cast.Zone.Should().Be(ZoneType.Battlefield);
        you.Zones.Battlefield.GetCards().OfType<Land>().Count(l => l.IsTapped).Should().Be(3 - sources);
    }

    [Theory]
    [InlineData(0, "{2}{W}")]
    [InlineData(10, "{W}")]
    [InlineData(50, "{W}")]
    public void ARepeatedQuoteScalesWithTheNumberOfActiveSources(int sources, string price)
    {
        using var game = new TestGame();
        var you = game.Alice;
        for (var i = 0; i < sources; i++) game.Place(you, Slinger);
        var spell = game.Place(you, Worf, ZoneType.Hand);
        game.AddMana(you, "2W");
        string OfferedPrice() => KeywordLines.Offer(game, you).CastOptions!.Single(o => o.CardInstanceId == spell.InstanceId).ManaCost;
        for (var i = 0; i < 5; i++) OfferedPrice().Should().Be(price);

        var allocated = GC.GetAllocatedBytesForCurrentThread();
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        string[] prices = new string[100];
        for (var i = 0; i < prices.Length; i++) prices[i] = OfferedPrice();
        output.WriteLine($"{sources} reducers, {prices.Length} offers: {process.TotalProcessorTime - cpu} CPU, "
            + $"{GC.GetAllocatedBytesForCurrentThread() - allocated} bytes");
        prices.Should().OnlyContain(offered => offered == price);
        you.ManaPool.Total.Should().Be(3, "offers debit nothing");
        spell.Zone.Should().Be(ZoneType.Hand);
    }

    private static CastOptionDto Quote(TestGame game, Player caster, ICard spell, string kind = "Normal") =>
        KeywordLines.Offer(game, caster).CastOptions!.Should()
            .ContainSingle(o => o.CardInstanceId == spell.InstanceId && o.Kind == kind).Subject;

    private static async Task CastAndCheck(TestGame game, Player caster, ICard spell, string price)
    {
        Quote(game, caster, spell).ManaCost.Should().Be(price);
        (await game.CastAsync(caster, spell)).Should().BeTrue();
        game.Services.Stack.Top.Should().BeOfType<Spell>().Which.TotalManaSpentThisCast
            .Should().Be(ManaCost.Parse(price).TotalValue);
    }
}
