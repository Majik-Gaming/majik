using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class CastSelfSacrificeInAGameTests
{
    private const string Sanctum = "Sanctum of Ugin";
    private const string Dreamcatcher = "Dreamcatcher";
    private const string Wasp = "Wasp of the Bitter End";

    private static TestGame Table(int seats) =>
        new(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    // CR 109.5, 601.2i, 603.2: two matching types on one cast still give one trigger.
    [Theory]
    [Validates(Dreamcatcher, 1)]
    [InlineData(2, true, false, false)]
    [InlineData(4, false, true, false)]
    [InlineData(4, true, true, false)]
    [InlineData(2, false, false, false)]
    [InlineData(4, true, false, true)]
    public async Task Dreamcatcher_PaysOnceForEitherSpellType(int seats, bool spirit, bool arcane, bool otherCaster)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var caster = otherCaster ? game.Players[^1] : you;
        game.SetTurn(caster);
        var other = game.Place(you, "Memnite");
        var source = game.Place(you, Dreamcatcher);
        Assert.NotNull(((Card)source).Definition);
        var witness = game.Place(you, "Island", ZoneType.Library);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        var matches = (spirit || arcane) && !otherCaster;
        var redirectsDeath = spirit && arcane;
        if (redirectsDeath) await ScenarioKit.PutReplacement(game, game.Bob, "Rest in Peace");
        var draws = game.Record<CardDrawnEvent>();
        if (matches) game.Script(you).QueueYesNo(true);

        // A Kindred Arcane instant can also have a creature subtype (CR 205.3, 308.1).
        var builder = CardDefinition.Instant("Fixture Cast Subject", "{U}")
            .WithSpell(new SpellDef(default, new EffectDef.GainLife(QuantityDef.Of(0))));
        if (spirit) builder.WithType(CardType.Kindred).WithSubtype(CardSubtype.Spirit);
        if (arcane) builder.WithSubtype(CardSubtype.Arcane);
        var spell = game.Place(caster, DefinitionBuild.Build(builder.Build(), caster), ZoneType.Hand);
        game.AddMana(caster, "U");
        Assert.True(await game.CastAsync(caster, spell));
        Assert.Equal(matches ? 1 : 0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        var destination = redirectsDeath ? ZoneType.Exile : ZoneType.Graveyard;
        Assert.Equal(matches ? destination : ZoneType.Battlefield, source.Zone);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
        Assert.Equal(matches ? ZoneType.Hand : ZoneType.Library, witness.Zone);
        Assert.Equal(matches ? 1 : 0, sacrifices.Count);
        Assert.Equal(matches ? 1 : 0, draws.Count);
        if (matches) Assert.Same(source, sacrifices[0].SacrificedCard);
    }

    // CR 603.3d, 608.2b: the target is chosen on stacking and losing it cancels the entire ability.
    [Theory]
    [Validates(Wasp, 1)]
    [Validates(Wasp, 2)]
    [InlineData(2, "Nicol Bolas, Planeswalker", false)]
    [InlineData(4, "Nicol Bolas, Planeswalker", false)]
    [InlineData(4, "Nicol Bolas, Planeswalker", true)]
    [InlineData(2, "Jace Beleren", false)]
    [InlineData(4, "Nicol Bolas", false)]
    public async Task Wasp_TargetsACreatureBeforeOfferingPayment(int seats, string spellName, bool removeTarget)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var log = new DecisionLog();
        log.Attach(game.Game);
        var source = (Permanent)game.Place(you, Wasp);
        Assert.NotNull(source.Definition);
        Assert.True(source.HasEffectiveKeyword("Flying"));
        var victim = game.Place(foe, "Hill Giant");
        var noncreature = game.Place(foe, "Sol Ring");
        var spell = game.Place(you, spellName, ZoneType.Hand);
        game.AddMana(you, "4UUUBBBRRR");
        var matches = spellName == "Nicol Bolas, Planeswalker";
        var redirectsDeath = seats == 4 && matches && !removeTarget;
        if (redirectsDeath) await ScenarioKit.PutReplacement(game, foe, "Rest in Peace");
        if (matches)
        {
            game.Script(you).QueueTargets([victim]);
            game.Script(you).QueueYesNo(true);
        }
        if (removeTarget)
            game.Script(you).QueuePriorityAt(Majik.Core.StateMachine.StepStateType.PreCombatMain, _ =>
            {
                Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
                game.Leave(victim, ZoneType.Exile);
                return Majik.Core.Players.Agents.PriorityAction.Pass;
            });
        Assert.True(await game.CastAsync(you, spell));
        Assert.Equal(matches ? 1 : 0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        var decisions = log.Entries.Select(e => e.Decision).ToArray();
        var targets = decisions.OfType<ChooseTargets>().ToArray();
        Assert.Equal(matches ? 1 : 0, targets.Length);
        if (matches)
        {
            Assert.Contains(victim, targets[0].Candidates());
            Assert.Contains(source, targets[0].Candidates());
            Assert.DoesNotContain(noncreature, targets[0].Candidates());
        }
        var offer = decisions.OfType<YesNo>().SingleOrDefault(q => q.Offer is not null);
        var paid = matches && !removeTarget;
        Assert.Equal(paid, offer is not null);
        if (offer is not null) Assert.True(Array.IndexOf(decisions, targets[0]) < Array.IndexOf(decisions, offer));
        var destination = redirectsDeath ? ZoneType.Exile : ZoneType.Graveyard;
        Assert.Equal(paid ? destination : ZoneType.Battlefield, source.Zone);
        Assert.Equal(removeTarget ? ZoneType.Exile : paid ? destination : ZoneType.Battlefield, victim.Zone);
    }

    // CR 702.73a: a changeling spell is a Spirit. CR 113.6: a Dreamcatcher being cast isn't on the battlefield to see itself.
    [Theory]
    [InlineData("Woodland Changeling", "1G")]
    [InlineData(Dreamcatcher, "U")]
    public async Task EachDreamcatcherInPlayTriggersOnce(string name, string mana)
    {
        using var game = Table(4);
        var you = game.Alice;
        Card[] sources = [game.Place(you, Dreamcatcher), game.Place(you, Dreamcatcher)];
        for (var i = 0; i < 3; i++) game.Place(you, "Hill Giant", ZoneType.Library);
        for (var i = 0; i < 2; i++) game.Script(you).QueueYesNo(true);
        var draws = game.Record<CardDrawnEvent>();
        var spell = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, mana);
        Assert.True(await game.CastAsync(you, spell));
        Assert.Equal(2, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        Assert.All(sources, source => Assert.Equal(ZoneType.Graveyard, source.Zone));
        Assert.Equal(2, draws.Count);
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
    }

    // CR 109.5, 118.12, 701.21a: whoever controls the Wasp pays with it, and only while it is there.
    [Theory]
    [InlineData("left", false)]
    [InlineData("declined", false)]
    [InlineData("stolen", true)]
    public async Task Wasp_DestroysNothingWithoutItsPayment(string situation, bool pays)
    {
        using var game = Table(4);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var you = game.Alice;
        var owner = situation == "stolen" ? game.Players[2] : you;
        var source = (Permanent)game.Place(owner, Wasp);
        if (owner != you) source.ChangeController(you);
        var victim = game.Place(game.Bob, "Hill Giant");
        game.Script(you).QueueTargets([victim]);
        game.Script(you).QueueYesNo(situation != "declined");
        game.AddMana(you, "4UUUBBBRRR");
        Assert.True(await game.CastAsync(you, game.Place(you, "Nicol Bolas, Planeswalker", ZoneType.Hand)));
        if (situation == "left") game.Leave(source, ZoneType.Hand);
        await game.ResolveAsync();

        Assert.Equal(situation == "left" ? 0 : 1, log.Entries.Count(entry => entry.Decision is YesNo { Offer: not null }));
        Assert.Equal(situation switch { "left" => ZoneType.Hand, "declined" => ZoneType.Battlefield, _ => ZoneType.Graveyard }, source.Zone);
        Assert.Equal(pays ? ZoneType.Graveyard : ZoneType.Battlefield, victim.Zone);
        Assert.Equal(pays, owner.Zones.Graveyard.CardsView.Contains(source));
    }

    // The bots give up the Wasp only for an opponent's creature that is worth more, never for one of their own.
    [Theory]
    [InlineData(false, null, false)]
    [InlineData(true, null, false)]
    [InlineData(false, "Memnite", false)]
    [InlineData(true, "Memnite", false)]
    [InlineData(false, "Shivan Dragon", true)]
    [InlineData(true, "Shivan Dragon", true)]
    public async Task BothBotsTradeTheWaspOnlyForABetterOpposingCreature(bool clientBot, string? opposing, bool pays)
    {
        using var game = Table(4);
        var you = game.Alice;
        foreach (var player in game.Players)
            for (var i = 0; i < 10; i++) game.Place(player, "Hill Giant", ZoneType.Library);
        var source = game.Place(you, Wasp);
        var own = game.Place(you, "Shivan Dragon");
        var foe = opposing is null ? null : game.Place(game.Bob, opposing);
        game.SetAgent(you, clientBot
            ? new BotPlayerAgent(you, new BotConfig("Burn", Strategy: "heuristic"))
            : new HeuristicBotAgent());
        game.AddMana(you, "4UBBR");
        Assert.True(await game.CastAsync(you, game.Place(you, "Nicol Bolas, Planeswalker", ZoneType.Hand)));
        await game.ResolveAsync();

        Assert.Equal(pays ? ZoneType.Graveyard : ZoneType.Battlefield, source.Zone);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
        if (foe is not null) Assert.Equal(pays ? ZoneType.Graveyard : ZoneType.Battlefield, foe.Zone);
    }

    [Theory]
    [InlineData("wrong caster")]
    [InlineData("colored spell")]
    [InlineData("graveyard")]
    [InlineData("left")]
    [InlineData("sacrificed")]
    [InlineData("blinked")]
    [InlineData("phased out")]
    [InlineData("changed control")]
    public async Task Sanctum_CannotSearchWithoutPayingWithTheOriginalLand(string situation)
    {
        using var game = Table(4);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Sanctum, situation == "graveyard" ? ZoneType.Graveyard : ZoneType.Battlefield);
        var spare = game.Place(you, "Wastes");
        var foe = game.Players[^1];
        var caster = situation == "wrong caster" ? foe : you;
        game.SetTurn(caster);
        var spell = game.Place(caster, situation == "colored spell" ? "Titanic Ultimatum" : "Eldrazi Devastator", ZoneType.Hand);
        var witness = game.Place(you, "Ornithopter", ZoneType.Library);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.AddMana(caster, situation == "colored spell" ? "RRGGGWW" : "8");
        Assert.True(await game.CastAsync(caster, spell));
        var matched = situation is "left" or "sacrificed" or "blinked" or "phased out" or "changed control";
        Assert.Equal(matched ? 1 : 0, game.Services.Triggers.PendingCount);
        switch (situation)
        {
            case "left":
                game.Leave(source, ZoneType.Exile);
                break;
            case "sacrificed":
                var orb = game.Place(you, "Zuran Orb");
                game.Script(you).QueueChoice(_ => [source]);
                Assert.True(await game.ActivateAsync(you, orb.Abilities.OfType<IActivatedAbility>().Single()));
                break;
            case "blinked":
                game.Leave(source, ZoneType.Exile);
                game.MoveOntoBattlefield(you, source);
                break;
            case "phased out":
                source.SetPhasedStatus(new(you.Id));
                break;
            case "changed control":
                source.ChangeController(foe);
                break;
        }
        await game.ResolveAsync();

        // An offer to pay is no plain yes-or-no question of the script, so the decisions themselves are read.
        Assert.DoesNotContain(log.Entries, entry => entry.Decision is YesNo);
        Assert.Empty(game.Script(you).LibraryPicksSeen);
        Assert.Equal(situation == "sacrificed" ? 1 : 0, sacrifices.Count);
        Assert.Empty(shuffles);
        Assert.Equal(ZoneType.Library, witness.Zone);
        Assert.Equal(ZoneType.Battlefield, spare.Zone);
    }

    // CR 614.6, 701.23b, 701.24a: a replacement can redirect the sacrifice and finding is optional.
    [Theory]
    [InlineData(2, false, false, false)]
    [InlineData(4, true, false, false)]
    [InlineData(2, true, true, false)]
    [InlineData(4, true, true, true)]
    public async Task Sanctum_OnlyOpensTheLibraryOnPayment_AndAlwaysShufflesAfterSearch(
        int seats, bool accept, bool eligible, bool replacement)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var source = game.Place(you, Sanctum);
        if (replacement) await ScenarioKit.PutReplacement(game, game.Bob, "Rest in Peace");
        var top = game.Place(you, eligible ? "Ornithopter" : "Hill Giant", ZoneType.Library);
        game.Place(you, "Sol Ring", ZoneType.Library);
        game.Script(you).QueueYesNo(accept);
        if (accept) game.Script(you).QueueLibraryPick(_ => null);
        var shuffles = game.Record<LibraryShuffledEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        game.AddMana(you, "8");
        Assert.True(await game.CastAsync(you, game.Place(you, "Eldrazi Devastator", ZoneType.Hand)));
        await game.ResolveAsync();

        Assert.Equal(accept ? 1 : 0, shuffles.Count);
        Assert.Equal(accept ? 1 : 0, game.Script(you).LibraryPicksSeen.Count);
        if (accept) Assert.Equal(eligible ? 1 : 0, game.Script(you).LibraryPicksSeen[0].Candidates.Count);
        Assert.Empty(reveals);
        Assert.Equal(ZoneType.Library, top.Zone);
        Assert.Equal(replacement ? ZoneType.Exile : accept ? ZoneType.Graveyard : ZoneType.Battlefield, source.Zone);
    }

    [Theory]
    [InlineData("you may sacrifice this creature. When you do, draw a card")]
    [InlineData("you may sacrifice that creature. If you do, draw a card")]
    public void TheCastReaderRequiresTheSourceAndThePaidContinuation(string words) =>
        Assert.False(TriggerProductGame.Allowed("Whenever you cast a Spirit spell", words));

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsKeepNeededLand_AndTradeSurplusLandForAChoice(bool clientBot, bool surplus)
    {
        for (var seed = 1; seed <= 10; seed++)
        {
            using var game = new TestGame(seed: seed, carol: new(), dave: new());
            var you = game.Alice;
            var land = game.Place(you, Sanctum);
            for (var i = 0; i < (surplus ? 7 : 3); i++) game.Place(you, "Wastes");
            var wanted = game.Place(you, "Darksteel Colossus", ZoneType.Library);
            game.Place(you, "Hill Giant", ZoneType.Library);
            var spell = game.Place(you, "Eldrazi Devastator", ZoneType.Hand);
            game.AddMana(you, "8");
            Assert.True(await game.CastAsync(you, spell));
            game.SetAgent(you, clientBot
                ? new BotPlayerAgent(you, new BotConfig("Burn", Strategy: "heuristic"))
                : new HeuristicBotAgent());
            var log = new DecisionLog();
            log.Attach(game.Game);
            await game.ResolveAsync();

            var decision = Assert.Single(log.Entries, entry => entry.Decision is YesNo { Offer: not null });
            var offer = Assert.IsType<YesNo>(decision.Decision).Offer!;
            Assert.Equal(BotIntent.Tutor, offer.Intent);
            Assert.Equal(0, offer.Mana.CheapestTotal);
            var price = Assert.IsType<Majik.Core.Costs.SacrificeFilteredCost>(Assert.Single(offer.OtherCosts));
            Assert.Equal(1, price.SacrificeCount);
            Assert.Same(land, price.Source);
            Assert.Equal(surplus, Assert.IsType<bool>(decision.Answer));
            Assert.Equal(surplus ? ZoneType.Graveyard : ZoneType.Battlefield, land.Zone);
            Assert.Equal(surplus ? ZoneType.Hand : ZoneType.Library, wanted.Zone);
        }
    }
}
