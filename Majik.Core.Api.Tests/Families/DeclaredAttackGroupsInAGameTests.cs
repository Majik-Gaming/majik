using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("Declared attackers and their actual defenders determine the printed reward at two and four seats.")]
public sealed class DeclaredAttackGroupsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ReleasedCardsPassStrictAdmission(int seats)
    {
        var cards = Ratchet.Rows(Ratchet.Working.Read(
            "Majik.Core.Api.Tests/Definitions/released-cards/attacking-alone-and-groups.txt"))
            .Select(row => row[0]).ToArray();
        Assert.NotEmpty(cards);
        var refused = CardPlayability.RefusedIn(cards, EmbeddedCardRepository.Shared, seats: seats);
        Assert.Empty(refused);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Agent 13, Sharon Carter")]
    [InlineData("Agents of S.H.I.E.L.D.")]
    [InlineData("Angelic Benediction")]
    [InlineData("Angelic Exaltation")]
    [InlineData("Battlegrace Angel")]
    [InlineData("Black Panther, Claws of Bast")]
    [InlineData("Black Widow, Double Agent")]
    [InlineData("Eiganjo Exemplar")]
    [InlineData("HYDRA Infiltration")]
    [InlineData("Imperial Subduer")]
    [InlineData("Peggy Carter, Secret Agent")]
    [InlineData("Rafiq of the Many")]
    [InlineData("Reaper's Talisman")]
    [InlineData("Selfless Samurai")]
    [InlineData("Sigil of Valor")]
    [InlineData("Squall, SeeD Mercenary")]
    public async Task PrintedLoneAttackerReward(string card)
    {
        var oracle = EmbeddedCardRepository.Shared.GetByName(card)!.OracleText!;
        var printed = Assert.Single(oracle.Split('\n'), line => line.Contains("attacks alone,", StringComparison.Ordinal)
            && !line.StartsWith("Exalted (", StringComparison.Ordinal));
        var comma = printed.IndexOf(", ", printed.IndexOf("attacks alone", StringComparison.Ordinal), StringComparison.Ordinal);
        var words = printed[(comma + 2)..];
        foreach (var seats in new[] { 2, 4 })
        foreach (var misses in new[] { false, true })
        {
            using var game = Seats(seats);
            game.Services.Triggers.AddAbilitySuppression(card, ability => ability is TriggeredAbility
                { Source: ICard { Name: var name }, Definition.When: not TriggerDef.AttacksAlone } && name == card);
            var you = game.Alice;
            var foe = game.Bob;
            var source = (Permanent)game.Place(you, card);
            var attacker = WatchedCreatureFixtures.For(printed[..comma]).First(w => w.Fits).Body.Place(game, you);
            var other = Bear(game, you);
            var target = Bear(game, foe);
            if (source.HasSubtype(CardSubtype.Equipment)) source.AttachTo(attacker);
            var yourLife = you.LifeTotal;
            var enemyLife = foe.LifeTotal;
            var power = attacker.GetEffectivePower();
            var count = you.Zones.Battlefield.CardsView.Creatures().Count();
            var focus = TurnChangeWords.Of(words);
            // Exalted is a separate keyword, so allow for its independent change to the body.
            var exalted = card is "Rafiq of the Many" or "Battlegrace Angel" or "Angelic Benediction";
            var counters = attacker.Counters.Count(CounterType.PlusOnePlusOne);
            var clues = Tokens(you, CardSubtype.Clue);
            game.Script(you).OtherTargets = request => request.LegalCandidates
                .Where(candidate => ReferenceEquals(candidate, target) || ReferenceEquals(candidate, foe)).Take(1).ToArray();
            game.Script(you).QueueYesNo(true);

            if (misses) await Declare(game, you, (attacker, foe), (other, game.Players[^1]));
            else await Declare(game, you, (attacker, foe));

            Assert.Equal(misses ? 0 : 1, game.Services.Stack.GetAll().OfType<TriggeredAbility>()
                .Count(ability => ability.Source == source && ability.Definition?.When is TriggerDef.AttacksAlone));
            if (card == "Angelic Exaltation" && !misses) Bear(game, you);
            await game.ResolveAsync();
            var fired = misses ? 0 : 1;
            if (words.Contains(" tap ", StringComparison.Ordinal) || words.StartsWith("tap ", StringComparison.Ordinal))
                Assert.Equal(!misses, target.IsTapped);
            else if (card is "Reaper's Talisman" or "HYDRA Infiltration")
            {
                var delta = card == "Reaper's Talisman" ? 2 : 1;
                Assert.Equal(yourLife + delta * fired, you.LifeTotal);
                Assert.Equal(enemyLife - delta * fired, foe.LifeTotal);
            }
            else if (words == "investigate.")
                Assert.Equal(clues + fired, Tokens(you, CardSubtype.Clue));
            else if (words.Contains(" counter ", StringComparison.Ordinal))
                Assert.Equal(counters + fired, attacker.Counters.Count(CounterType.PlusOnePlusOne));
            else
            {
                var bonus = card switch
                {
                    "Angelic Exaltation" => count + 1,
                    "Sigil of Valor" => count - 1,
                    _ => focus.Power,
                };
                Assert.Equal(power + (bonus + (exalted ? 1 : 0)) * fired, attacker.GetEffectivePower());
                Assert.All(focus.Keywords, keyword => Assert.Equal(!misses, attacker.HasEffectiveKeyword(keyword)));
            }
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Attuma, Atlantean Warlord", CardSubtype.Merfolk)]
    [InlineData("Meriadoc Brandybuck", CardSubtype.Halfling)]
    public async Task QualifyingCreaturesFireOnceForEachDirectlyAttackedPlayer(string card, CardSubtype kind)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var source = (Permanent)game.Place(you, card);
            var witness = new WatchedCreatureFixtures.Creature(Type: kind);
            var attacks = new List<(Permanent, object)>
            {
                (witness.Place(game, you), game.Bob),
                (witness.Place(game, you), game.Bob),
                (witness.Place(game, you), Walker(game, game.Bob)),
            };
            if (seats == 4)
            {
                attacks.Add((witness.Place(game, you), game.Carol));
                attacks.Add((Bear(game, you), game.Players[^1]));
            }
            var hand = you.Zones.Hand.Count;
            var food = Tokens(you, CardSubtype.Food);
            await Declare(game, you, [.. attacks]);
            Assert.Equal(seats == 4 ? 2 : 1, game.Services.Stack.GetAll().OfType<TriggeredAbility>()
                .Count(ability => ability.Source == source));
            await game.ResolveAsync();
            var times = seats == 4 ? 2 : 1;
            Assert.Equal(hand + (kind == CardSubtype.Merfolk ? times : 0), you.Zones.Hand.Count);
            Assert.Equal(food + (kind == CardSubtype.Halfling ? times : 0), Tokens(you, CardSubtype.Food));
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Angelic Guardian")]
    public async Task TheDeclaredCreaturesKeepTheirOwnReward(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Seats(seats);
            var source = (Permanent)game.Place(game.Alice, name);
            var leaves = Bear(game, game.Alice);
            var stays = Bear(game, game.Alice);
            var joins = Bear(game, game.Alice);
            await Declare(game, game.Alice, (leaves, game.Bob), (stays, game.Players[^1]));
            Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>(), ability => ability.Source == source);
            game.Leave(leaves, ZoneType.Exile);
            await game.Services.Zones.MoveCardAsync(leaves, ZoneType.Exile, ZoneType.Battlefield,
                new ResolutionContext(game.Alice, null, game.Context(game.Alice), []), game.Alice);
            game.Game.Combat!.PutAttacking(joins, AttackTarget.Player(game.Bob));
            await game.ResolveAsync();
            Assert.True(stays.HasEffectiveKeyword("Indestructible"));
            Assert.False(joins.HasEffectiveKeyword("Indestructible"));
            Assert.False(leaves.HasEffectiveKeyword("Indestructible"));
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Everett K. Ross, Hapless Attaché")]
    [InlineData("Oath of Kaya")]
    public async Task AttackedPlayerAndAttackedPlaneswalkersKeepSeparateCounts(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var twoDirect in new[] { false, true })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var opponent = game.Bob;
            var watcher = (Permanent)game.Place(you, name);
            await game.ResolveAsync();
            var walker = Walker(game, you);
            var second = Walker(game, you);
            var hand = you.Zones.Hand.Count;
            var life = you.LifeTotal;
            var enemyLife = opponent.LifeTotal;
            await Declare(game, opponent, (Bear(game, opponent), you),
                (Bear(game, opponent), twoDirect ? you : walker),
                (Bear(game, opponent), walker), (Bear(game, opponent), second));
            var oath = name == "Oath of Kaya";
            var times = oath ? 2 : twoDirect ? 1 : 0;
            Assert.Equal(times, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count(ability => ability.Source == watcher));
            await game.ResolveAsync();
            Assert.Equal(hand + (oath ? 0 : times), you.Zones.Hand.Count);
            Assert.Equal(life + (oath ? 4 : 0), you.LifeTotal);
            Assert.Equal(enemyLife - (oath ? 4 : 0), opponent.LifeTotal);
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Glimmer Lens")]
    public async Task TheEquippedAttackerNeedsASecondDeclaredAttacker(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var accompanied in new[] { false, true })
        {
            using var game = Seats(seats);
            var lens = (Permanent)game.Place(game.Alice, name);
            await game.ResolveAsync();
            var host = Bear(game, game.Alice);
            lens.AttachTo(host);
            var other = Bear(game, game.Alice);
            var hand = game.Alice.Zones.Hand.Count;
            if (accompanied) await Declare(game, game.Alice, (host, game.Bob), (other, game.Players[^1]));
            else await Declare(game, game.Alice, (host, game.Bob));
            await game.ResolveAsync();
            Assert.Equal(hand + (accompanied ? 1 : 0), game.Alice.Zones.Hand.Count);
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Curse of Vitality", false)]
    [InlineData("Curse of Verbosity", true)]
    [Validates("Curse of Vitality", 1)]
    [Validates("Curse of Verbosity", 1)]
    public async Task AuraControllerAndAttackingOpponentsEachGetOneReward(string name, bool draws)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var foe = game.Bob;
            var attack = seats == 4 ? game.Carol : you;
            var aura = (Permanent)game.Place(you, name, ZoneType.Hand);
            game.AddMana(you, "CCWU");
            game.Script(you).QueueTargets([foe]);
            Assert.True(await game.CastAsync(you, aura), CastRefusals(game));
            await game.ResolveAsync();
            Assert.Same(foe, aura.Enchanted);
            var before = game.Players.ToDictionary(p => p, p => (p.LifeTotal, p.Zones.Hand.Count));
            await Declare(game, attack, (Bear(game, attack), foe), (Bear(game, attack), foe),
                (Bear(game, attack), Walker(game, foe)));
            Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>(), ability => ability.Source == aura);
            await game.ResolveAsync();
            foreach (var seat in game.Players)
            {
                var rewarded = seat == you || seat == attack;
                Assert.Equal(before[seat].Count + (rewarded && draws ? 1 : 0), seat.Zones.Hand.Count);
                Assert.Equal(before[seat].LifeTotal + (rewarded && !draws ? 2 : 0), seat.LifeTotal);
            }
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Ancestor Dragon", false)]
    [InlineData("Orim's Prayer", true)]
    public async Task TheLifeGainCountsCurrentAttackersOnResolution(string name, bool onDefense)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var actor = onDefense ? game.Bob : you;
            var defender = onDefense ? you : game.Bob;
            game.Place(you, name);
            var steady = Bear(game, actor);
            var leaves = Bear(game, actor);
            var join = Bear(game, actor);
            var anotherJoin = Bear(game, actor);
            var before = you.LifeTotal;

            await Declare(game, actor, (steady, defender), (leaves, Walker(game, defender)));
            game.Leave(leaves, ZoneType.Exile);
            game.Game.Combat!.PutAttacking(join, AttackTarget.Player(defender));
            game.Game.Combat!.PutAttacking(anotherJoin, AttackTarget.Player(defender));
            await game.ResolveAsync();

            Assert.Equal(before + 3, you.LifeTotal);
        }
    }

    private static int Tokens(Player owner, CardSubtype kind) =>
        owner.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken && card.HasSubtype(kind));

    private static Permanent Walker(TestGame game, Player owner) => game.Place(owner, (Permanent)DefinitionBuild.Build(
        CardDefinition.Planeswalker("Fixture Walker", "", 8).Build(), owner));
}
