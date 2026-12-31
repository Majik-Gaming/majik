using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"You may exert this creature as it attacks. When you do, ..." (CR 508.1g, 603.12, 701.43): every card the
/// family reads attacks, is exerted and does what its linked ability says; declining does nothing.</summary>
[PlaysFamily(ExertAsItAttacksFamily.FamilyName)]
[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "plays each card with the exert-as-it-attacks line")]
public sealed class ExertAsItAttacksInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    private static readonly TestSeat Seat = new(Deck: Enumerable.Repeat("Island", 20).ToArray());

    // The whole card's game of the line: it attacks exerted, and it attacks without the exert.
    public static IPlaysLine LineGame => CardLineGame.OfCard(async name =>
    {
        await Attack(name, 2, exert: true);
        await Attack(name, 2, exert: false);
    });

    public static TheoryData<string, int> Cards()
    {
        var data = new TheoryData<string, int>();
        foreach (string card in new ExertAsItAttacksFamily().Cards())
        foreach (var seats in new[] { 2, 4 })
            data.Add(card, seats);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public Task TheExertedAttackerDoesWhatItsLinkedAbilitySays(string name, int seats) => Attack(name, seats, exert: true);

    [Theory]
    [MemberData(nameof(Cards))]
    public Task DecliningTheExertDoesNothing(string name, int seats) => Attack(name, seats, exert: false);

    // Attacks the last opponent with the card and looks once its linked ability has resolved.
    private static async Task Attack(string name, int seats, bool exert)
    {
        using var game = new TestGame(Seat, Seat, seats > 2 ? Seat : null, dave: seats > 3 ? Seat : null);
        NodePilot.Table.Count();
        var you = game.Alice;
        var foe = game.Players.Last(player => player != you);
        var source = (Creature)game.Place(you, name);
        source.ClearSummoningSickness();
        var mine = (Creature)TriggerEventGame.Creature(game, you);
        var theirs = (Creature)TriggerEventGame.Creature(game, foe);
        mine.Tap();
        var inHand = name == "Champion of Rhonas" ? game.Place(you, "Grizzly Bears", ZoneType.Hand) : null;
        var dead = name == "Devoted Crop-Mate" ? game.Place(you, "Grizzly Bears", ZoneType.Graveyard) : null;

        game.SetTurn(you);
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, foe)]));
        game.Script(you).QueueYesNo(exert);
        if (exert)
        {
            if (name == "Glorybringer" || name == "Ahn-Crop Crasher") game.Script(you).QueueTargets([theirs]);
            if (dead is not null) game.Script(you).QueueTargets([dead]);
            if (inHand is not null) game.Script(you).QueueFromHand((Card)inHand);
        }

        var actions = game.Record<KeywordActionEvent>();
        var declared = false;
        var resolved = false;
        var hand = 0;
        var combats = 0;
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            hand = you.Zones.Hand.GetCards().Count();
            combats = Combats(game);
            Assert.Equal(exert, source.ExertedThisTurn);
            if (!exert && name == "Clockwork Droid")
                Assert.True(BlockLegality.CanBlock(theirs, source, game.Services.Effects));
            // Without the exert no linked ability goes on the stack (CR 603.12).
            Assert.Equal(exert ? 1 : 0, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count());
            declared = true;
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Expect(name);
            resolved = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.True(declared, "the attacker has priority once attacks are declared");
        // Without the exert there is nothing to resolve, so no second priority need come.
        Assert.True(resolved || !exert, "priority comes back once the linked ability has resolved");
        if (!exert && name == "Clockwork Droid") Assert.Empty(actions);

        void Expect(string card)
        {
            switch (card)
            {
                case "Ahn-Crop Champion":
                    Assert.False(mine.IsTapped);
                    Assert.True(source.IsTapped);
                    break;
                case "Ahn-Crop Crasher":
                    Assert.False(BlockLegality.CanBlock(theirs, source, game.Services.Effects));
                    break;
                case "Bitterblade Warrior": Grown(3, 2, "Deathtouch"); break;
                case "Champion of Rhonas": Assert.Equal(ZoneType.Battlefield, inHand!.Zone); break;
                case "Clockwork Droid":
                    Assert.False(BlockLegality.CanBlock(theirs, source, game.Services.Effects));
                    var scry = Assert.Single(actions, action => action.Action == KeywordActionFamilies.Scry);
                    Assert.Same(you, scry.Player);
                    Assert.Equal(1, scry.Amount);
                    break;
                case "Combat Celebrant":
                    Assert.False(mine.IsTapped);
                    Assert.True(source.IsTapped);
                    Assert.Equal(combats + 1, Combats(game));
                    break;
                case "Devoted Crop-Mate": Assert.Equal(ZoneType.Battlefield, dead!.Zone); break;
                case "Emberhorn Minotaur": Grown(5, 4, "Menace"); break;
                case "Glory-Bound Initiate": Grown(4, 4, "Lifelink"); break;
                case "Glorybringer": Assert.Equal(ZoneType.Graveyard, theirs.Zone); break;
                case "Gust Walker": Grown(3, 3, "Flying"); break;
                case "Hooded Brawler": Grown(5, 4, null); break;
                case "Khenra Scrapper": Grown(4, 3, null); break;
                case "Nef-Crop Entangler": Grown(3, 3, null); break;
                case "Oketra's Avenger":
                    Assert.Equal(exert ? 0 : 1, DamageFunnel.Deal(source, 1, theirs, combat: true));
                    Assert.Equal(1, DamageFunnel.Deal(foe, 1, source, combat: true));
                    break;
                case "Rhet-Crop Spearmaster": Grown(4, 1, "First strike"); break;
                case "Tah-Crop Elite":
                    Assert.Equal((2, 5), (mine.GetPower(), mine.GetToughness()));
                    Assert.Equal((1, 4), (theirs.GetPower(), theirs.GetToughness()));
                    Grown(3, 3, null);
                    break;
                case "Watchful Naga": Assert.Equal(hand + 1, you.Zones.Hand.GetCards().Count()); break;
                default: Assert.Fail($"{card}: no expectation is written for its linked ability."); break;
            }
        }

        void Grown(int power, int toughness, string? keyword)
        {
            Assert.Equal((power, toughness), (source.GetPower(), source.GetToughness()));
            if (keyword is not null) Assert.True(CombatAbilities.HasKeyword(source, keyword), keyword);
        }
    }

    private static int Combats(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        return AdditionalCombatRegistryProvider.Current.Pending;
    }
}
