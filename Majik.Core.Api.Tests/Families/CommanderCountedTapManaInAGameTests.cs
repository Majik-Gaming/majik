using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CommanderCountedTapManaInAGameTests
{
    internal const string Chair = "Command Chair";
    internal const string CountWords = "the greatest mana value among commanders you control";
    private const string Colors = "WUBRG";

    [Fact]
    public Task AControlledCommanderFundsThePrintedCountedMode() => PlaysCountedLine(Chair, Variant.Plain);

    internal static async Task PlaysCountedLine(string name, Variant variant)
    {
        foreach (var color in Colors)
        {
            using var game = Table.New(variant);
            var table = Table.Of(game);
            var source = table.Put(name);
            Commander(game, table.You, "Hill Giant");
            var expected = ManaCost.Parse(new string(color, 4));
            var modes = Counted(source).ToArray();
            Assert.Equal(Colors.Select(c => ManaCost.Parse(new string(c, 4))), modes.Select(a => a.ManaGenerated));

            Assert.True(await game.ActAsync(table.You,
                new PriorityAction.ActivateManaAbility(source, modes.Single(a => a.ManaGenerated == expected))));

            Assert.Equal(ManaCounts.Of(expected), table.You.ManaPool.Counts);
            Assert.All(game.Players.Where(p => p != table.You), p => Assert.True(p.ManaPool.IsEmpty));
            Assert.True(source.IsTapped);
            Assert.True(game.Services.Stack.IsEmpty);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task TheChairEntersTappedAndEachModePaysForASpell(int seats, bool counted)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Chair, ZoneType.Hand);
        Assert.Equal("{6}", ManaCost.Parse(source.ManaCost).ToBraceString());
        Assert.True(source.CardTypes.Contains(CardType.Artifact));
        game.AddMana(you, "6");
        Assert.True(await game.CastAsync(you, source));
        await game.ResolveAsync();
        Assert.True(source.IsPresentOnBattlefield);
        Assert.True(source.IsTapped);

        var spell = game.Place(you, counted ? "Air Elemental" : "Wind Drake", ZoneType.Hand);
        Assert.False(Pays(you, spell.ManaCost));
        source.Untap();
        Commander(game, you, counted ? "Serra Angel" : "Grizzly Bears");
        var before = Fingerprint(game);
        var request = new PaymentRequest(TotalCost.OfMana(ManaCost.Parse(spell.ManaCost), ManaSpendContext.None),
            PaymentContext.For(you), null);
        var colors = new[] { ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green };
        var offers = request.Abilities.Where(a => a.Source == source).Select(a =>
            (a.Makes.Count, Assert.Single(a.Makes.Select(u => u.Color).Distinct())));
        Assert.Equal(new[] { 3, counted ? 5 : 2 }.SelectMany(amount => colors.Select(color => (amount, color))).Order(),
            offers.Order());
        Assert.False(Pays(you, "{W}{U}"));
        Assert.False(Pays(you, "{C}"));
        Assert.True(Pays(you, spell.ManaCost));
        Assert.Equal(before, Fingerprint(game));

        var made = new List<ManaCost>();
        game.Services.EventBus.Subscribe<ManaAbilityActivatedEvent>(e =>
        {
            if (e.Ability.Source == source) made.Add(e.ManaGenerated);
        });
        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();
        Assert.Equal(ManaCost.Parse(counted ? "UUUUU" : "UUU"), Assert.Single(made));
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
        Assert.True(source.IsTapped);
        Assert.True(you.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ZeroTapsWithoutManaAndIsAbsentFromPaymentOffers(int seats)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var source = Table.Of(game).Put(Chair);
        Commander(game, you, "Hill Giant", ZoneType.Command);
        Commander(game, you, "Serra Angel", ZoneType.Exile);
        game.Script(you).QueueYesNo(false);
        Commander(game, game.Bob, "Grizzly Bears");
        var request = new PaymentRequest(TotalCost.OfMana(ManaCost.Parse("U"), ManaSpendContext.None),
            PaymentContext.For(you), null);
        var offers = request.Abilities.Where(a => a.Source == source).ToArray();
        Assert.Equal(5, offers.Length);
        Assert.All(offers, a => Assert.Equal(3, a.Makes.Count));
        Assert.False(Pays(you, "UUUU"));
        var modes = Counted(source).ToArray();
        Assert.Equal(5, modes.Length);
        Assert.All(modes, a => Assert.True(a.ManaGenerated.IsZero));

        Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, modes[0])));

        Assert.True(source.IsTapped);
        Assert.True(you.ManaPool.IsEmpty);
        Assert.True(game.Services.Stack.IsEmpty);
    }

    [Theory]
    [InlineData(2, "borrowed", 5)]
    [InlineData(4, "borrowed", 5)]
    [InlineData(2, "ties", 5)]
    [InlineData(4, "ties", 5)]
    [InlineData(2, "copied", 6)]
    [InlineData(4, "copied", 6)]
    [InlineData(2, "face down", 2)]
    [InlineData(4, "face down", 2)]
    [SecondEffectCase]
    public async Task CurrentControllerDesignationAndManaValueDetermineTheMaximum(int seats, string form, int expected)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var source = Table.Of(game).Put(Chair);
        var foe = game.Players[^1];
        var borrowed = Commander(game, foe, "Serra Angel");
        var lent = Commander(game, you, "Colossal Dreadmaw");
        var lesser = Commander(game, you, "Grizzly Bears");
        var donor = (Permanent)game.Place(you, "Craw Wurm");
        var ordinaryCopy = (Permanent)game.Place(you, "Hill Giant");
        game.Services.Effects.Register(ControlEffects.Gain(lent, foe));
        game.Services.Effects.Register(ControlEffects.GainWhile(borrowed, you, lesser,
            new DurationDef.Conditional(Seq.Of(new DurationCondition(DurationObject.Source, DurationState.ControlledByYou)))));
        CopyEffects.RegisterCopy(game.Services.Effects, ordinaryCopy, lent);
        if (form == "ties") CopyEffects.RegisterCopy(game.Services.Effects, lesser, borrowed);
        if (form == "copied") CopyEffects.RegisterCopy(game.Services.Effects, borrowed, donor);
        if (form == "face down") borrowed.MarkFaceDown();

        var green = ManaCost.Parse(new string('G', expected));
        var selected = Assert.Single(Counted(source), a => a.ManaGenerated == green);
        Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, selected)));
        Assert.Equal(ManaCounts.Of(green), you.ManaPool.Counts);
        Assert.True(foe.ManaPool.IsEmpty);
        Assert.True(game.Services.Stack.IsEmpty);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task PaymentReadsTheMaximumAfterAnyEarlierSacrifice(int seats, bool returnsCommander)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var source = Table.Of(game).Put(Chair);
        var tower = game.Place(you, "Phyrexian Tower");
        var commander = Commander(game, you, "Hill Giant");
        Commander(game, you, "Grizzly Bears");
        var victim = commander;
        if (returnsCommander)
        {
            victim = (Permanent)game.Place(you, "Elvish Mystic");
            game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(commander, game.Bob, victim));
        }
        var spell = game.Place(you, new Artifact("Payment fixture", "{R}{R}{R}{R}{B}{B}"), ZoneType.Hand);
        Assert.True(Pays(you, spell.ManaCost));
        var countedRed = ManaAbilityUse.Of(source, Colors.Length + Colors.IndexOf('R'));
        var sacrifice = ManaAbilityUse.Of(tower, 1) with { CostObjects = [victim] };
        game.Script(you).QueueChoice(candidates => [Assert.Single(candidates, c => ReferenceEquals(c, victim))]);
        if (!returnsCommander) game.Script(you).QueueYesNo(false);
        game.Script(you).QueueMana(request =>
        {
            Assert.NotNull(request.Check(PaymentAnswer.Of(request.PlanWith(returnsCommander
                ? [countedRed, sacrifice] : [sacrifice, countedRed]))));
            var valid = PaymentAnswer.Of(request.PlanWith(returnsCommander
                ? [sacrifice, countedRed] : [countedRed, sacrifice]));
            Assert.Null(request.Check(valid));
            return valid;
        });

        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        Assert.True(source.IsTapped);
        Assert.True(you.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FailedPaymentTakesBackTheCountedTap(int seats)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var source = Table.Of(game).Put(Chair);
        Commander(game, you, "Hill Giant");
        var legacy = game.Place(you, new Land("Legacy mana fixture"));
        legacy.AddAbility(new ManaAbility(legacy, you, () => ManaCost.Parse("G"), printedManaGenerated: ManaCost.Parse("R")));
        var spell = game.Place(you, new Artifact("Failed payment fixture", "{U}{U}{U}{U}{R}"), ZoneType.Hand);
        var before = Fingerprint(game);
        var produced = new List<ManaCost>();
        game.Services.EventBus.Subscribe<ManaAbilityActivatedEvent>(e =>
        {
            if (e.Ability.Source == source) produced.Add(e.ManaGenerated);
        });
        game.Script(you).QueueManaFrom(source, legacy);

        Assert.False(await game.CastAsync(you, spell));

        Assert.Equal(ManaCost.Parse("UUUU"), Assert.Single(produced));
        Assert.Equal(before, Fingerprint(game));
        Assert.False(source.IsTapped);
        Assert.Equal(ZoneType.Hand, spell.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task BothBotsPayWithTheCountedMode(int seats, bool shipped)
    {
        using var game = Table.New(deck: ["Island", "Island", "Island", "Island"], atLeast: seats);
        var you = game.Alice;
        var source = Table.Of(game).Put(Chair);
        Commander(game, you, "Serra Angel");
        var spell = game.Place(you, "Air Elemental", ZoneType.Hand);
        game.SetAgent(you, shipped ? BotSeat.Create(you, BotSeat.ConfigFor("fixture", 49)) : new HeuristicBotAgent());

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Battlefield, spell.Zone);
        Assert.True(source.IsTapped);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task TheLiveMaximumFollowsACommanderThroughExileAndReturn(int others)
    {
        using var game = Table.New(atLeast: 4);
        var you = game.Alice;
        var source = Table.Of(game).Put(Chair);
        for (var i = 0; i < others; i++)
            game.Place(you, new Artifact("Other permanent fixture", "{10}"));
        var commander = Commander(game, you, "Serra Angel");
        var red = Assert.Single(Counted(source), a => a.ManaGenerated == ManaCost.Parse("RRRRR"));
        var first = commander.Ref;

        game.Leave(commander, ZoneType.Exile);
        Assert.True(red.ManaGenerated.IsZero);
        Assert.False(Pays(you, "RRRRR"));
        game.MoveOntoBattlefield(you, commander);

        Assert.NotEqual(first, commander.Ref);
        Assert.Equal(ManaCost.Parse("RRRRR"), red.ManaGenerated);
        Assert.True(Pays(you, "RRRRR"));
        Assert.False(Pays(you, "RRRRRR"));
        Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, red)));
        Assert.Equal(5, you.ManaPool.Red);
    }

    private static IEnumerable<ManaAbility> Counted(Permanent source) =>
        source.Abilities.OfType<ManaAbility>().Where(a => a.IsDynamic);

    private static Permanent Commander(TestGame game, Player player, string name, ZoneType zone = ZoneType.Battlefield)
    {
        var commander = (Permanent)game.Place(player, name, zone);
        game.Game.Commanders.Designate(commander, player, cards: null);
        return commander;
    }

    private static string Fingerprint(TestGame game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

    private static bool Pays(Player player, string symbols) =>
        Payment.IsPayable(TotalCost.OfMana(ManaCost.Parse(symbols), ManaSpendContext.None), PaymentContext.For(player));
}
