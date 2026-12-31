using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Game.Offering;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Target price and Aura attachment")]
public sealed partial class TargetPriceReleaseGames
{
    private sealed record Case(string Matching, string Other, string Priced, string Printed, ZoneType Destination,
        string State = "", int Power = 0, int Toughness = 0, int Life = 0, int Draw = 0);

    private static readonly Dictionary<string, Case> Spells = new(StringComparer.Ordinal)
    {
        ["Bury in Books"] = new("Hill Giant", "Hill Giant", "2U", "4U", ZoneType.Library, "attack"),
        ["Dark Endurance"] = new("Hill Giant", "Hill Giant", "B", "1B", ZoneType.Battlefield, "block", Power: 2),
        ["Depower"] = new("Hill Giant", "Hill Giant", "U", "2U", ZoneType.Battlefield, "attack", Power: -4, Draw: 1),
        ["Dragon's Prey"] = new("Shivan Dragon", "Hill Giant", "4B", "2B", ZoneType.Graveyard),
        ["Ephara's Dispersal"] = new("Hill Giant", "Hill Giant", "U", "2U", ZoneType.Hand, "attack"),
        ["Fantastic Bounce"] = new("Hill Giant", "Hill Giant", "1U", "3U", ZoneType.Hand, "tap", Draw: 1),
        ["Fate of the Sun-Cryst"] = new("Hill Giant", "Hill Giant", "2W", "4W", ZoneType.Graveyard, "tap"),
        ["Grow Extra Arms"] = new("Giant Spider", "Hill Giant", "G", "1G", ZoneType.Battlefield, Power: 4, Toughness: 4),
        ["Hawkeye's Shot"] = new("Hill Giant", "Hill Giant", "2W", "4W", ZoneType.Exile, "tap"),
        ["Knockout Blow"] = new("Hill Giant", "Grizzly Bears", "W", "2W", ZoneType.Graveyard, "both attack", Life: 2),
        ["Magnificent End"] = new("Hill Giant", "Hill Giant", "1W", "4W", ZoneType.Graveyard, "tap"),
        ["Mascot Interception"] = new("Hill Giant", "Hill Giant", "R", "3R", ZoneType.Battlefield, "token", Power: 2),
        ["No One Left Behind"] = new("Grizzly Bears", "Hill Giant", "1B", "4B", ZoneType.Battlefield, "graveyard"),
        ["Price of Fame"] = new("Isamaru, Hound of Konda", "Grizzly Bears", "1B", "3B", ZoneType.Graveyard),
        ["Revoke Demise"] = new("Grizzly Bears", "Hill Giant", "2B", "4B", ZoneType.Battlefield, "graveyard", Life: 2),
        ["Ride's End"] = new("Hill Giant", "Hill Giant", "1W", "4W", ZoneType.Exile, "tap"),
        ["Run Over"] = new("Fortune, Loyal Steed", "Hill Giant", "G", "1G", ZoneType.Battlefield, "damage"),
        ["Swampsnare Trap"] = new("Air Elemental", "Craw Wurm", "1B", "2B", ZoneType.Battlefield, Power: -5, Toughness: -3),
        ["Titanic Brawl"] = new("Hill Giant", "Hill Giant", "G", "1G", ZoneType.Battlefield, "fight"),
        ["Vanish into Eternity"] = new("Hill Giant", "Sol Ring", "5W", "2W", ZoneType.Exile),
        ["Whack"] = new("Elite Vanguard", "Grizzly Bears", "B", "3B", ZoneType.Graveyard),
    };

    public static TheoryData<string> SpellCards() => [.. Spells.Keys, "Brush Off", "Consign to Dust", "Torch Breath"];

    internal static bool Covers(string name) => Spells.ContainsKey(name) || name is "Brush Off" or "Consign to Dust" or "Torch Breath";

    [Theory]
    [InlineData("{R}{W}", true)]
    [InlineData("{R/W}", false)]
    [InlineData("{R/P}", false)]
    [InlineData("{G/W}", false)]
    [InlineData("{2/G}", false)]
    [InlineData("{C}", false)]
    [InlineData("{S}", false)]
    public void TargetPricesAcceptOnlyThePrintedPlainPips(string price, bool supported)
    {
        Assert.Equal(supported, OwnSpellCostFamily.One($"Strive — This spell costs {price} more to cast for each target beyond the first.") is not null);
        Assert.Equal(supported, CostModifierFamily.ReadBattlefieldPrice($"Spells you cast that target a creature cost {price} less to cast.") is not null);
    }

    /// <summary>Two taxes and up to 100 other creatures: each distinct total is worked out once for the offer and once for
    /// all the questions of the prompt, however many candidates each slot has.</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(100, 1)]
    [InlineData(1, 2)]
    [InlineData(100, 2)]
    public void EachPossiblePriceIsWorkedOutOnce(int others, int slots)
    {
        using var game = Table.New();
        var spell = game.Place(game.Alice, "Murder", ZoneType.Hand);
        Card[] pool = [game.Place(game.Bob, "Boreal Elemental"), game.Place(game.Bob, "Sphinx of New Prahv"),
            .. Enumerable.Range(0, others).Select(_ => game.Place(game.Bob, "Grizzly Bears"))];
        var request = new TargetRequest("target creature", 1, 1, pool) { Filter = Selector.Objects(pool) };
        var requests = Enumerable.Repeat<TargetRequest?>(request, slots).ToArray();
        var proposal = new CastProposal { Caster = game.Alice, Card = spell, Definition = SpellDefinition.Of() };
        var quotes = 0;
        var prices = TargetPricedCost.For(proposal, game.Context(), requests, () =>
        {
            quotes++;
            return TotalCost.OfMana(ManaCost.Zero, ManaSpendContext.None);
        }, _ => true);

        Assert.Equal(pool.Length, prices!.Offered([], request, pool).Count);
        if (slots == 2) Assert.Equal(pool.Length, prices.Offered([[pool[0]]], request, pool).Count);

        // Untaxed, one tax, the other, and with two slots both.
        Assert.Equal((others > 0 ? 3 : 2) + (slots == 2 ? 1 : 0), quotes);
    }

    /// <summary>CR 601.2c, 601.2f. A cast is offered when some legal choice can be paid, also when each slot has to pass over
    /// its first candidate: the Mount for the discount, the creature without the tax.</summary>
    [Fact]
    public async Task TheOfferFindsTheOnlyPayableTargetsOfTwoSlots()
    {
        using var game = Table.New(atLeast: 4);
        game.Place(game.Alice, "Grizzly Bears");
        var mount = game.Place(game.Alice, "Fortune, Loyal Steed");
        game.Place(game.Bob, "Boreal Elemental");
        var giant = game.Place(game.Bob, "Hill Giant");
        await Pay(game, game.Alice, game.Place(game.Alice, "Run Over", ZoneType.Hand), "G", mount, giant);
    }

    [Fact]
    public async Task TwoTargetsOfOneSlotCanPassOverATaxedCreature()
    {
        using var game = Table.New(atLeast: 4);
        var taxed = game.Place(game.Bob, "Boreal Elemental");
        object[] others = [game.Place(game.Bob, "Hill Giant"), game.Place(game.Carol, "Grizzly Bears")];
        var spell = game.Place(game.Alice, "Sick and Tired", ZoneType.Hand);
        await Fund(game, game.Alice, spell, "2B", () =>
        {
            game.Script(game.Alice).QueueTargetChoice(request =>
            {
                Assert.DoesNotContain(taxed, request.LegalCandidates);
                return others;
            });
            return game.CastAsync(game.Alice, spell);
        });
    }

    /// <summary>A target that costs too much alone is offered beside one that brings the discount.</summary>
    [Fact]
    public async Task ATargetIsOfferedBesideOneThatLowersTheTotal()
    {
        using var game = Table.New(atLeast: 4);
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var other = game.Place(game.Bob, "Hill Giant");
        var spell = game.Place(game.Alice, "This Town Ain't Big Enough", ZoneType.Hand);
        await Fund(game, game.Alice, spell, "1U", () =>
        {
            game.Script(game.Alice).QueueTargetChoice(request =>
            {
                Assert.Contains(other, request.LegalCandidates);
                return [other, mine];
            });
            return game.CastAsync(game.Alice, spell);
        }, shortCheck: false);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, other.Zone);
    }

    /// <summary>With a tax on one of them the prompt still names the most targets that can be paid, and both bots stay within
    /// their mana instead of losing the cast to an answer that can't be paid.</summary>
    [Theory]
    [InlineData(true, "RR", 2)]
    [InlineData(false, "RR", 2)]
    [InlineData(true, "RRR", 3)]
    [InlineData(false, "RRR", 3)]
    public async Task ABotAimsAsManyTargetsAsItCanPayBesideATax(bool client, string mana, int most)
    {
        using var game = Table.New(atLeast: 4);
        game.Place(game.Bob, "Boreal Elemental");
        for (var i = 0; i < 4; i++) game.Place(game.Bob, "Hill Giant");
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Craw Wurm");
        var spell = game.Place(game.Alice, "Blinding Flare", ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueTargetChoice(request =>
        {
            Assert.Equal(most, request.MaxTargets);
            throw new CastCancelledException();
        });
        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(game.Alice, spell));

        game.SetAgent(game.Alice, client
            ? new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("Default", RandomSeed: 3, PrioritySearchEnabled: false))
            : new HeuristicBotAgent());
        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.NotEmpty(Assert.Single(game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>()).ChosenTargets);
    }

    [Fact]
    public async Task ADiscountInTheLinkedSlotCanChangeTheEarlierControllerChoice()
    {
        using var game = Table.New(atLeast: 4);
        game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Carol, "Grizzly Bears");
        var tapped = (Permanent)game.Place(game.Carol, "Hill Giant");
        tapped.Tap();
        var damage = new EffectDef.DealDamageTogether(new(new Affected.Target(0), QuantityDef.Of(1)),
            new(new Affected.Target(1), QuantityDef.Of(1)));
        var spell = CardDefinition.Instant("Fixture Linked Price", "{1}{U}")
            .WithAbility(new CostModifierDef(ModifierLifetime.ThisSpell, AffectedCaster.Controller,
                CostCondition.Always, CostOperation.Reduce, 1)
            {
                Targets = new CostTargetPrice(new TargetSpec(Selector.Permanents(ObjectFilter.Tapped), 1, 1, TargetRules.None)),
            })
            .WithSpell(new SpellDef(Seq.Of(TargetSpec.Player(), TargetSpec.Creature().ControlledByPickOf(0)), damage)).Build();
        var card = game.Place(game.Alice, (Card)DefinitionBuild.Build(spell, game.Alice), ZoneType.Hand);
        await Pay(game, game.Alice, card, "U", game.Carol, tapped);
        await game.ResolveAsync();
        Assert.Equal(1, tapped.MarkedDamage);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(SpellCards))]
    [Validates("Swampsnare Trap", 1)]
    [Validates("Swampsnare Trap", 2)]
    [Validates("Swampsnare Trap", 3)]
    public async Task EachTargetPaysItsPrintedPriceAndTheSpellResolves(string name)
    {
        foreach (var seats in new[] { 2, 4 })
            await Play(name, seats);
    }

    internal static async Task Play(string name, int seats)
    {
        foreach (var matching in new[] { true, false })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var caster = game.Alice;
            var foe = game.Players[^1];
            var spell = game.Place(caster, name, ZoneType.Hand);
            if (name == "Brush Off")
            {
                var aimed = game.Place(foe, matching ? "Divination" : "Grizzly Bears", ZoneType.Hand);
                game.PushSpell(foe, aimed);
                await Pay(game, caster, spell, matching ? "1U" : "2UU", game.Services.Stack.Top!);
                await game.ResolveAsync();
                Assert.Equal(ZoneType.Graveyard, aimed.Zone);
                continue;
            }
            if (name == "Consign to Dust")
            {
                var objects = new[] { game.Place(foe, "Sol Ring"), game.Place(foe, "Glorious Anthem") };
                var picks = objects.Take(matching ? 2 : 1).Cast<object>().ToArray();
                await Fund(game, caster, spell, matching ? "4GG" : "2G", () =>
                {
                    game.Script(caster).QueueTargets(picks);
                    return game.CastAsync(caster, spell);
                }, shortCheck: !matching);
                await game.ResolveAsync();
                Assert.Equal(ZoneType.Graveyard, objects[0].Zone);
                Assert.Equal(matching ? ZoneType.Graveyard : ZoneType.Battlefield, objects[1].Zone);
                continue;
            }
            if (name == "Torch Breath")
            {
                var creature = (Permanent)game.Place(foe, matching ? "Air Elemental" : "Craw Wurm");
                game.Script(caster).QueueX(3);
                game.AddMana(caster, matching ? "1R" : "3R");
                Assert.True(await game.CastAsync(caster, spell, creature), string.Join(", ", game.Script(caster).ActionsReversed));
                Assert.True(caster.ManaPool.IsEmpty);
                await game.ResolveAsync();
                Assert.Equal(3, creature.MarkedDamage);
                continue;
            }

            var row = Spells[name];
            if (row.Destination == ZoneType.Library) game.Place(foe, "Island", ZoneType.Library);
            var zone = row.State == "graveyard" ? ZoneType.Graveyard : ZoneType.Battlefield;
            var friendly = row.State is "graveyard" or "fight" or "damage";
            var target = game.Place(friendly ? caster : foe, matching ? row.Matching : row.Other, zone);
            if (row.State == "token")
            {
                if (matching) target = (Card)TokenFactory.CreateCopies((Permanent)target, foe, 1, game.Services.Zones).Single();
                ((Permanent)target).Tap();
            }
            if (matching && row.State == "tap") ((Permanent)target).Tap();
            if (row.State == "both attack" || matching && row.State == "attack")
                LiveAttack.Declare(foe, caster, (Permanent)target);
            if (matching && row.State == "block")
            {
                var attacker = (Permanent)game.Place(caster, "Grizzly Bears");
                LiveAttack.Declare(caster, foe, attacker);
                LiveAttack.Block((Permanent)target, attacker);
            }
            if (matching && row.State == "fight") ((Permanent)target).Counters.Add(CounterType.PlusOnePlusOne, 1);
            var other = row.State is "fight" or "damage" ? (Permanent)game.Place(foe, "Wall of Stone") : null;
            var permanent = target as Permanent;
            var power = permanent?.GetEffectivePower() ?? 0;
            var toughness = permanent?.GetEffectiveToughness() ?? 0;
            var life = caster.LifeTotal;
            var hand = caster.Zones.Hand.CardsView.Count;
            var surveilled = name is "Ephara's Dispersal" or "Price of Fame"
                ? caster.Zones.Library.GetCards().Take(2).ToArray() : [];
            if (surveilled.Length != 0) game.Script(caster).QueueSurveilDecision(new(surveilled, []));
            await Pay(game, caster, spell, matching ? row.Priced : row.Printed, other is null ? [target] : [target, other]);
            await game.ResolveAsync();
            Assert.Equal(row.Destination, target.Zone);
            if (row.Destination == ZoneType.Library) Assert.Same(target, foe.Zones.Library.GetCards().Skip(1).First());
            Assert.All(surveilled, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
            if (row.Power != 0) Assert.Equal(power + row.Power, permanent!.GetEffectivePower());
            if (row.Toughness != 0) Assert.Equal(toughness + row.Toughness, permanent!.GetEffectiveToughness());
            if (row.Life != 0) Assert.Equal(life + row.Life, caster.LifeTotal);
            if (row.Draw != 0) Assert.Equal(hand - 1 + row.Draw, caster.Zones.Hand.CardsView.Count);
            if (other is not null) Assert.Equal(power, other.MarkedDamage);
            if (row.State == "block") Assert.True(permanent!.HasEffectiveKeyword("Indestructible"));
            if (row.State == "token")
            {
                Assert.Same(caster, permanent!.Controller);
                Assert.False(permanent.IsTapped);
                Assert.True(permanent.HasEffectiveKeyword("Haste"));
            }
            if (name == "Swampsnare Trap") Assert.Same(target, ((Permanent)spell).AttachedTo);
        }
    }

    private static Task Pay(TestGame game, Player caster, Card spell, string amount, params object[] targets) =>
        Fund(game, caster, spell, amount, () => game.CastAsync(caster, spell, targets));

    private static async Task Fund(TestGame game, Player caster, Card spell, string amount, Func<Task<bool>> cast, bool shortCheck = true)
    {
        var mana = ManaCost.Parse(amount);
        var printed = mana.ToBraceString();
        if (shortCheck)
        {
            game.AddMana(caster, mana.Generic == 0 ? printed[..^3] : mana.WithGeneric(mana.Generic - 1).ToBraceString());
            Assert.NotNull(new OfferDryRun(game.Context(caster), game.Services.Effects).WhyNotCast(spell, null, null));
            game.AddMana(caster, mana.Generic == 0 ? printed[^3..] : "{1}");
        }
        else game.AddMana(caster, amount);
        Assert.True(await cast(), $"{spell.Name}: {amount}; {string.Join(", ", game.Script(caster).ActionsReversed)}");
        Assert.True(caster.ManaPool.IsEmpty);
    }
}
