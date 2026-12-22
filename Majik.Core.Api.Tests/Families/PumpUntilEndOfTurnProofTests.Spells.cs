using FluentAssertions;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PumpUntilEndOfTurnProofTests
{
    private const string SpellTeam = PumpUntilEndOfTurnFamily.SpellTeam;
    private const string SpellTrample = PumpUntilEndOfTurnFamily.SpellTrample;
    private const string SpellFirstStrike = PumpUntilEndOfTurnFamily.SpellFirstStrike;
    private const string SpellGrant = PumpUntilEndOfTurnFamily.SpellGrant;

    private static readonly string[] SpellPartitions = [SpellTeam, SpellTrample, SpellFirstStrike, SpellGrant];
    private static readonly string[] ExpectedTeamSpells =
    [
        "Banners Raised", "Bar the Door", "Burn Bright", "Charge", "Coordinated Charge", "Ethereal Guidance",
        "Glorious Charge", "Inspired Charge", "Path of Anger's Flame", "Righteous Charge", "Solidarity",
        "Swell of Courage", "Warrior's Honor",
    ];
    private static readonly string[] ExpectedTrampleSpells =
    [
        "Awaken the Bear", "Bestow Greatness", "Blitzball Shot", "Brute Strength", "Colossal Might", "Crash the Ramparts",
        "Fanatical Strength", "Larger Than Life", "Massive Might", "Predator's Strike", "Rush of Adrenaline",
        "Staggering Size", "Tread Upon", "Unnatural Predation",
    ];
    private static readonly string[] ExpectedFirstStrikeSpells =
    [
        "Ancestors' Aid", "Interjection", "Kindled Fury", "Precise Strike", "Rise to the Challenge", "Seize the Initiative",
        "Skillful Lunge", "Slaughter Cry", "Sudden Breakthrough", "Sure Strike", "Thunder Strike", "Zealous Strike",
    ];

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = SpellTeam)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = SpellTrample)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = SpellFirstStrike)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = SpellGrant)]
    public Task SpellsUseTheirControllerAndFollowTheChosenCreature() => SweepSpells(Variant.ControlChange);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = SpellTeam)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = SpellTrample)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = SpellFirstStrike)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = SpellGrant)]
    public Task ThirdSeatCanCastEachSpell() => SweepSpells(Variant.ThreeSeats);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = SpellTeam)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = SpellTrample)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = SpellFirstStrike)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = SpellGrant)]
    public Task CopiesChooseTheirOwnCreatures() => SweepSpells(Variant.Copy);

    private async Task SweepSpells(Variant variant)
    {
        var proof = new PumpUntilEndOfTurnProof();
        foreach (var partition in SpellPartitions)
            await proof.Sweep(partition, variant, (name, v) => PlaySpell(name, v), output,
                (name, v) => PlaySpell(name, v, omitLine: true));
    }

    private static async Task PlaySpell(string name, Variant variant, bool omitLine = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var you = table.You;
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var reading = Reading(name);
        var team = PumpUntilEndOfTurnProof.Partition(reading) == SpellTeam;
        var keyword = PumpUntilEndOfTurnProof.KeywordOf(reading);
        var (p, t) = PumpUntilEndOfTurnProof.Amounts(reading);
        var yours = (Permanent)game.Place(you, "Grizzly Bears");
        var theirs = (Permanent)game.Place(table.Foe, "Hill Giant");
        var other = (Permanent)game.Place(table.Foe, "Grizzly Bears");
        var third = table.Bystanders.Select(seat => (Permanent)game.Place(seat, "Hill Giant")).ToArray();
        if (variant == Variant.ControlChange && team)
            game.Services.Effects.Register(ControlEffects.Gain(theirs, you));
        var affected = team ? yours : theirs;
        object[] targets = team ? [] : [theirs];
        var spell = omitLine
            ? game.Place(you, PumpUntilEndOfTurnProof.FixtureSpell(you, Reader.DefineSpell(reading)!, omitLine), ZoneType.Hand)
            : game.Place(variant == Variant.ControlChange ? table.Owner : you, name,
                variant == Variant.ControlChange ? ZoneType.Exile : ZoneType.Hand);

        var face = FaceCast.Printing(row, PrintedLines.Of(row).First(line => Reader.Read(row, line) == reading));
        if (!omitLine && face.TypeLine.Contains("Sorcery", StringComparison.Ordinal)
            || omitLine && LineText.IsA(row, "Sorcery")) game.SetTurn(you);
        if (!omitLine && name == "Violent Outburst") game.Script(you).QueueYesNo(false);
        game.AddMana(you, omitLine ? "R" : SpellLines.Mana(face.ManaCost));
        // An exile permission offers an adventurer card's front only, so its inset is cast by a resolving effect.
        var byAnEffect = !omitLine && face.IsInset && variant == Variant.ControlChange;
        if (byAnEffect)
            await CastInsetByAnEffect(game, you, (Card)spell, face, targets,
                team ? null : ControlEffects.Gain(theirs, you));
        else if (!omitLine && variant == Variant.ControlChange)
        {
            ExilePlayPermission.Grant(spell, you, PermittedCastPrice.ItsManaCost);
            var way = PlayPermissions.Casts(you, game.Players, table.Active, 1).Single(w => w.Card == spell).Cost;
            game.Script(you).QueueTargets(targets);
            (await game.ActAsync(you, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue(name);
        }
        else if (!omitLine && face.IsInset)
        {
            game.Script(you).QueueTargets(targets);
            (await game.ActAsync(you, face.Cast((Card)spell))).Should().BeTrue(name);
        }
        else
            (await game.CastAsync(you, spell, targets)).Should().BeTrue(name);

        var initial = team ? 2 : 3;
        if (!byAnEffect)
        {
            Stats(affected).Should().Be((initial, initial));
            if (keyword is not null) CombatAbilities.HasKeyword(affected, keyword).Should().BeFalse();
        }
        if (variant == Variant.ControlChange && !team && !byAnEffect)
            game.Services.Effects.Register(ControlEffects.Gain(theirs, you));
        if (variant == Variant.Copy)
        {
            if (!team) game.Script(table.Foe).QueueTargets([other]);
            await SpellCopier.PushCopyOfTopSpellAsync(game.Services.Stack, game.Services.Stack.Top!,
                AgentDecisions.Of(game.Script(table.Foe)), game.Context(table.Foe), table.Foe);
        }
        await game.ResolveAsync();

        Stats(affected).Should().Be((initial + p, initial + t));
        if (keyword is not null) CombatAbilities.HasKeyword(affected, keyword).Should().BeTrue();
        Stats(other).Should().Be(variant == Variant.Copy ? (2 + p, 2 + t) : (2, 2));
        if (keyword is not null) CombatAbilities.HasKeyword(other, keyword).Should().Be(variant == Variant.Copy);
        if (team && variant is Variant.ControlChange or Variant.Copy) Stats(theirs).Should().Be((3 + p, 3 + t));
        if (team) CombatAbilities.HasKeyword(yours, "Haste").Should().BeFalse();
        foreach (var bystander in third) Stats(bystander).Should().Be((3, 3));
        await game.RunTurnAsync(you);
        Stats(affected).Should().Be((initial, initial));
        if (keyword is not null) CombatAbilities.HasKeyword(affected, keyword).Should().BeFalse();
    }

    // CR 608.2g: the inset is cast as the effect resolves, then resolves itself; the target changes hands in between.
    private static async Task CastInsetByAnEffect(TestGame game, Player you, Card card, FaceCast face, object[] targets,
        ContinuousEffect? change)
    {
        var cast = false;
        var effect = Majik.Core.Abilities.Effect.WithContext("cast the inset", async resolution =>
        {
            cast = await resolution.Game!.CastWhileResolving!(you, card, Majik.Core.Game.EffectCast.WithoutPaying(), resolution.Ct);
            if (change is not null) game.Services.Effects.Register(change);
        });
        game.Script(you).QueueMode(1); // the ways to cast it: the front, then the inset
        game.Script(you).QueueTargets(targets);
        game.PushSpell(you, game.Game.CreateCard(you, "Lightning Bolt"), effect);
        await game.ResolveAsync();
        cast.Should().BeTrue($"{face.Name} is cast");
    }

    [Theory]
    [InlineData("Awaken the Bear", SpellTrample)]
    [InlineData("Ancestors' Aid", SpellFirstStrike)]
    [InlineData("Sudden Breakthrough", SpellFirstStrike)]
    [InlineData("Mighty Leap", SpellGrant)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = SpellTrample)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = SpellFirstStrike)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = SpellGrant)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = SpellTrample)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = SpellFirstStrike)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = SpellGrant)]
    public async Task RedirectingTheTargetToExileMakesTheWholeSpellFail(string name, string partition)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var target = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Bob, "Hill Giant");
        await ScenarioKit.Cast(game, game.Alice, name, SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost), target);
        game.Leave(target, ZoneType.Graveyard);
        target.Zone.Should().Be(ZoneType.Exile);
        await game.ResolveAsync();
        Stats(other).Should().Be((3, 3));
        var reading = Reading(name);
        PumpUntilEndOfTurnProof.Partition(reading).Should().Be(partition);
        CombatAbilities.HasKeyword(other, PumpUntilEndOfTurnProof.KeywordOf(reading)!).Should().BeFalse();
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty("the following Treasure instruction also fails");
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = SpellTeam)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = SpellTeam)]
    public async Task TeamSpellUsesOnlyCreaturesThatExistWhenItResolves()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var leaving = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var stolen = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var formerAlly = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, "Glorious Charge", "1W");
        game.Leave(leaving, ZoneType.Graveyard);
        leaving.Zone.Should().Be(ZoneType.Exile);
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Alice));
        game.Services.Effects.Register(ControlEffects.Gain(formerAlly, game.Carol));
        var arrival = (Permanent)await game.EnterAsync(game.Alice, "Hill Giant");
        EffectDef.GrantKeywords.GrantTo(stolen, "Shroud");
        var land = (Permanent)game.Place(game.Alice, "Mutavault");
        TypeEffects.RegisterLandAnimation(game.Services.Effects, land,
            CardSubtype.Shapeshifter, 2, 2, grantsHaste: false);
        await game.ResolveAsync();
        Stats(stolen).Should().Be((3, 3));
        Stats(formerAlly).Should().Be((2, 2));
        Stats(arrival).Should().Be((4, 4));
        Stats(land).Should().Be((3, 3));
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Carol));
        Stats(stolen).Should().Be((3, 3));
        Stats((Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears")).Should().Be((2, 2));
    }

    [Fact]
    [Validates("Distemper of the Blood", 2)]
    public async Task MadnessCastsDistemperForOneRed()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var card = game.Place(game.Alice, "Distemper of the Blood", ZoneType.Hand);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueFromHand(card);
        await game.EnterAsync(game.Alice, "Fear of Missing Out");
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Exile);
        card.RuntimeExileCastIsMadness.Should().BeTrue();
        card.RuntimeExileCastCost!.ToBraceString().Should().Be("{R}");
        game.AddMana(game.Alice, "R");
        game.Script(game.Alice).QueueTargets([target]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new ExileCastAlternativeCost("Madness", card.RuntimeExileCastCost!)))).Should().BeTrue();
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Graveyard);
        Stats(target).Should().Be((4, 4));
        CombatAbilities.HasKeyword(target, "Trample").Should().BeTrue();
    }

    [Fact]
    [Validates("Reckless Charge", 2)]
    public async Task FlashbackCastsRecklessChargeFromTheGraveyardAndExilesIt()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var card = game.Place(game.Alice, "Reckless Charge", ZoneType.Graveyard);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "2R");
        game.Script(game.Alice).QueueTargets([target]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new FlashbackAlternativeCost(ManaCost.Parse("{2}{R}"))))).Should().BeTrue();
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Exile);
        Stats(target).Should().Be((5, 2));
        CombatAbilities.HasKeyword(target, "Haste").Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates("Violent Urge", 2)]
    public async Task ViolentUrgeChecksDeliriumAsItResolves(bool delirium)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        foreach (var card in new[] { "Forest", "Grizzly Bears", "Lightning Bolt" })
            game.Place(game.Alice, card, ZoneType.Graveyard);
        await ScenarioKit.Cast(game, game.Alice, "Violent Urge", "R", target);
        game.Place(delirium ? game.Alice : game.Bob, "Sol Ring", ZoneType.Graveyard);
        await game.ResolveAsync();
        Stats(target).Should().Be((3, 2));
        CombatAbilities.HasKeyword(target, "First strike").Should().BeTrue();
        CombatAbilities.HasKeyword(target, "Double strike").Should().Be(delirium);
    }

    [Fact]
    public async Task CascadeResolvesBeforeTheTeamPump()
    {
        using var game = Table.New(deck: ["Forest", "Grizzly Bears", "Mountain"]);
        var target = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueYesNo(true);
        await ScenarioKit.Cast(game, game.Alice, "Violent Outburst", "1RG");
        await game.ResolveAsync();
        var bear = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle(c => c.Name == "Grizzly Bears").Which;
        Stats(bear).Should().Be((3, 2));
        Stats(target).Should().Be((4, 3));
        CombatAbilities.HasKeyword(bear, "Haste").Should().BeFalse();
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#5308")]
    public Task CascadeFromAnotherPlayersCardUsesTheCastersLibrary() => PlaySpell("Violent Outburst", Variant.ControlChange);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(64)]
    public async Task TeamSpellRegistersOneBonusPerCreatureAndCleanupRemovesBoth(int size)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var army = Enumerable.Range(0, size).Select(i => game.Players[i % 3] == game.Alice
            ? (Permanent)game.Place(game.Alice, "Grizzly Bears")
            : ScenarioKit.Steal(game, game.Players[i % 3], game.Alice, "Grizzly Bears")).ToArray();
        var prior = game.Services.Effects.RegisteredEffects.Count;
        await ScenarioKit.Cast(game, game.Alice, "Glorious Charge", "1W");
        await ScenarioKit.Cast(game, game.Alice, "Glorious Charge", "1W");
        army.Select(Stats).Should().Equal(Enumerable.Repeat((2, 2), size));
        await game.ResolveAsync();
        army.Select(Stats).Should().Equal(Enumerable.Repeat((4, 4), size));
        game.Services.Effects.RegisteredEffects.Should().HaveCount(prior + 2 * size);
        await game.RunTurnAsync(game.Alice);
        army.Select(Stats).Should().Equal(Enumerable.Repeat((2, 2), size));
        game.Services.Effects.RegisteredEffects.Should().HaveCount(prior);
    }

    [Theory]
    [InlineData("Ancestors' Aid")]
    [InlineData("Sudden Breakthrough")]
    public async Task LegalPumpAlsoCreatesThePrintedTreasure(string name)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, name, "1R", target);
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
        await game.ResolveAsync();
        Stats(target).Should().Be((4, 2));
        CombatAbilities.HasKeyword(target, "First strike").Should().BeTrue();
        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle(card => card.IsToken && card.Name == "Treasure");
    }

    [Theory]
    [InlineData("Wildsize", "2G", true)]
    [InlineData("Moment of Defiance", "2B", false)]
    public async Task LosingTheTargetAlsoStopsThePrintedDraw(string name, string mana, bool blink)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, name, mana, target);
        if (blink)
        {
            game.Leave(target, ZoneType.Exile);
            game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield);
        }
        else EffectDef.GrantKeywords.GrantTo(target, "Hexproof");
        var library = game.Alice.Zones.Library.GetCards().ToArray();
        await game.ResolveAsync();
        Stats(target).Should().Be((2, 2));
        game.Alice.Zones.Library.GetCards().Should().Equal(library);
    }

    [Theory]
    [InlineData("Kindled Fury", "R", "Hill Giant", 0)]
    [InlineData("Rush of Adrenaline", "R", "Mons's Goblin Raiders", 3)]
    public async Task GrantedKeywordChangesCombat(string name, string mana, string blockerName, int excess)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blocker = (Permanent)game.Place(game.Bob, blockerName);
        attacker.ClearSummoningSickness();
        await ScenarioKit.Cast(game, game.Alice, name, mana, attacker);
        await game.ResolveAsync();
        var life = game.Bob.LifeTotal;
        await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker], (blocker, attacker));
        blocker.Zone.Should().Be(ZoneType.Graveyard);
        attacker.Zone.Should().Be(ZoneType.Battlefield);
        game.Bob.LifeTotal.Should().Be(life - excess);
    }
}

public sealed partial class PumpUntilEndOfTurnProof
{
    private static bool IsSpell(LineReading node) => Partition(node) is PumpUntilEndOfTurnFamily.SpellTeam
        or PumpUntilEndOfTurnFamily.SpellTrample or PumpUntilEndOfTurnFamily.SpellFirstStrike or PumpUntilEndOfTurnFamily.SpellGrant;

    internal static string? KeywordOf(LineReading node) => node.Parameters.Split(';').ElementAtOrDefault(3);

    internal static Card FixtureSpell(Player player, SpellDef frame, bool omitLine) =>
        (Card)DefinitionBuild.Build(CardDefinition.Instant("Pump spell fixture", "{R}").WithSpell(
            omitLine ? new SpellDef(frame.Targets, new EffectDef.Draw(new QuantityDef.Fixed(0))) : frame), player);

    private async Task PlaySpellReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you) = (scene.Game, scene.You);
        var original = (LineReading)scene.Facts["printed-spell"]!;
        if (node.Rest != original.Rest || node.Self != original.Self)
            throw new NotSupportedException("The reading must identify the printed face and subject in this game.");
        var frame = Family.DefineSpell(node)!;
        var actual = !omitLine && node == original && Exemplars.Value.TryGetValue(node, out var row)
            && Reader.PlayedCards().Contains(row.Name) ? row : null;
        var card = actual is null ? game.Place(you, FixtureSpell(you, frame, omitLine), ZoneType.Hand)
            : game.Place(you, actual.Name, ZoneType.Hand);
        game.SetTurn(you);
        var face = actual is null ? null
            : FaceCast.Printing(actual, PrintedLines.Of(actual).First(line => Family.Read(actual, line) == node));
        game.AddMana(you, face is null ? "R" : SpellLines.Mana(face.ManaCost));
        var target = (Permanent)scene.Facts["target"]!;
        object[] targets = frame.Targets.Count == 0 ? [] : [target];
        if (face is { IsInset: true })
        {
            game.Script(you).QueueTargets(targets);
            (await game.ActAsync(you, face.Cast((Card)card))).Should().BeTrue();
        }
        else
            (await game.CastAsync(you, card, targets)).Should().BeTrue();
        PumpUntilEndOfTurnProofTests.Stats(target).Should().Be((2, 2));
        await game.ResolveAsync();
    }

    private static void CheckSpellReading(Scene scene)
    {
        var original = (LineReading)scene.Facts["printed-spell"]!;
        var target = (Permanent)scene.Facts["target"]!;
        var (p, t) = Amounts(original);
        PumpUntilEndOfTurnProofTests.Stats(target).Should().Be((2 + p, 2 + t));
        if (KeywordOf(original) is { } keyword) CombatAbilities.HasKeyword(target, keyword).Should().BeTrue();
    }

    private static IEnumerable<LineReading> SpellMutations(LineReading node, int power, int toughness)
    {
        var partition = Partition(node);
        var keyword = KeywordOf(node);
        var suffix = keyword is null ? "" : $";{keyword}";
        yield return node with { Parameters = $"{partition};{power + 1};{toughness}{suffix}" };
        yield return node with { Parameters = $"{partition};{power};{toughness + 1}{suffix}" };
        yield return node with { Parameters = $"{partition};{power};{toughness};next-turn" };
        yield return node with { Self = "another creature" };
        yield return node with { Parameters = $"{PumpUntilEndOfTurnFamily.SpellTeam};{power};{toughness};{keyword ?? "Trample"}" };
        if (keyword is not null)
        {
            var other = keyword == "Flying" ? "Reach" : "Flying";
            yield return node with { Parameters = $"{PumpUntilEndOfTurnFamily.SpellGrant};{power};{toughness};{other}" };
        }
    }
}
