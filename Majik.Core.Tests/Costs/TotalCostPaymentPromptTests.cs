using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #5985 step 1 — what the prompt for a part of the total cost carries
/// (delve CR 702.66a, improvise CR 702.126a, convoke CR 702.51a): every object
/// that alone can pay for one mana, the most that can pay together, and the
/// judgement of an answer (CR 601.2h): each object chosen must pay for one
/// mana, an answer that does not is refused and not trimmed. Real casts through
/// <see cref="TestGame"/>, the request read as the agent receives it and judged
/// by the same <see cref="DeclarativeChoice"/> every answer goes through.
/// </summary>
public sealed class TotalCostPaymentPromptTests
{
    /// <summary>Answers the prompts of a cast: what the test says for a
    /// part-payment prompt, the script's own for the rest.</summary>
    private sealed class Seeing(ScriptedAgent inner) : StubAgent, IPlayerAgent
    {
        public List<ChoiceRequest> Requests { get; } = [];
        public Func<ChoiceRequest, IReadOnlyList<object>> Answer { get; set; } = req => req.PaysPartOfTotal!.Recommended.Cast<object>().ToList();

        public Task<IReadOnlyList<object>> ChooseAsync(GameContext ctx, ChoiceRequest req, CancellationToken ct = default)
        {
            Requests.Add(req);
            return req.PaysPartOfTotal is null ? inner.ChooseAsync(ctx, req, ct) : Task.FromResult(Answer(req));
        }

        public Task<PaymentAnswer> ChoosePaymentAsync(GameContext ctx, PaymentRequest request, CancellationToken ct = default) =>
            inner.ChoosePaymentAsync(ctx, request, ct);

        public Task<IReadOnlyList<object>> ChooseTargetsAsync(GameContext ctx, TargetRequest request, CancellationToken ct = default) =>
            inner.ChooseTargetsAsync(ctx, request, ct);
    }

    private static Seeing Watch(TestGame game, Player player) => (Seeing)Set(game, player, new Seeing(game.Script(player)));

    private static IPlayerAgent Set(TestGame game, Player player, IPlayerAgent agent)
    {
        game.SetAgent(player, agent);
        return agent;
    }

    private static DecisionCheck Check(Player chooser, ChoiceRequest request, params ICard[] answer) =>
        DeclarativeChoice.Of(chooser, null, request).Check(answer.Cast<object>().ToList());

    private static Permanent Creature(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    // ── The menu and what may be chosen ─────────────────────────────────

    // CR 601.2f-h: of {1}{G} only the {1} admits a white creature,
    // artifact or graveyard card. A green creature raises the convoke
    // maximum to two, but the two white creatures still cannot pay together.
    [Theory]
    [InlineData("Convoke", "Savannah Lions", false)]
    [InlineData("Convoke", "Savannah Lions", true)]
    [InlineData("Improvise", "Ornithopter", false)]
    [InlineData("Delve", "Opt", false)]
    public async Task OneGenericMana_EitherObjectCanPayIt_ButNeverBoth(string keyword, string name, bool withGreen)
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var spell = game.Place(caster, "Grizzly Bears", ZoneType.Hand);
        spell.AddAbility(new KeywordAbility(keyword, spell, caster));
        var zone = keyword == "Delve" ? ZoneType.Graveyard : ZoneType.Battlefield;
        var first = game.Place(caster, name, zone);
        var second = game.Place(caster, name, zone);
        var theirs = game.Place(game.Bob, name, zone);
        var green = withGreen ? Creature(game, caster, "Grizzly Bears") : null;
        game.AddMana(caster, "{G}");
        var seeing = Watch(game, caster);
        seeing.Answer = request =>
        {
            request.Candidates.Should().BeEquivalentTo(green is null
                ? new object[] { first, second } : new object[] { first, second, green });
            request.Max.Should().Be(withGreen ? 2 : 1);
            Check(caster, request).IsLegal.Should().BeTrue();
            Check(caster, request, first).IsLegal.Should().BeTrue();
            Check(caster, request, second).IsLegal.Should().BeTrue();
            Check(caster, request, theirs).IsLegal.Should().BeFalse();
            Check(caster, request, first, first).IsLegal.Should().BeFalse();
            var refusal = Check(caster, request, first, second);
            refusal.IsLegal.Should().BeFalse();
            if (withGreen) refusal.Problem.Should().Contain("only 1 of the 2");
            return [second];
        };

        (await game.CastAsync(caster, spell)).Should().BeTrue();
        seeing.Requests.Should().ContainSingle(r => r.PaysPartOfTotal != null);
        if (zone == ZoneType.Graveyard)
            (first.Zone, second.Zone).Should().Be((ZoneType.Graveyard, ZoneType.Exile));
        else
            (((Permanent)first).IsTapped, ((Permanent)second).IsTapped).Should().Be((false, true));
        if (green != null) green.IsTapped.Should().BeFalse();
    }

    // CR 601.2g-h, 702.51a: the Pilgrim can pay {1} by convoking, but
    // only its mana ability can pay {W}. It cannot do both.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Convoke_TheOnlyWhiteSource_CanPayGenericButLeavesNoWhiteMana(bool convokeWithPilgrim)
    {
        using var game = new TestGame();
        var guardian = game.Place(game.Alice, "Ledev Guardian", ZoneType.Hand);
        var bears = Enumerable.Range(0, 3).Select(_ => Creature(game, game.Alice, "Grizzly Bears")).ToList();
        var pilgrim = Creature(game, game.Alice, "Avacyn's Pilgrim");
        var seeing = Watch(game, game.Alice);
        seeing.Answer = _ => [bears[0], bears[1], convokeWithPilgrim ? pilgrim : bears[2]];

        var cast = await game.CastAsync(game.Alice, guardian);

        var request = seeing.Requests.Single(r => r.PaysPartOfTotal != null);
        request.Candidates.Should().HaveCount(4).And.Contain(pilgrim);
        request.Max.Should().Be(3);
        request.PaysPartOfTotal!.Recommended.Should().Equal(bears);
        cast.Should().Be(!convokeWithPilgrim);
        guardian.Zone.Should().Be(cast ? ZoneType.Stack : ZoneType.Hand);
        bears.Append(pilgrim).Should().OnlyContain(c => c.IsTapped == cast);
    }

    /// <summary>Stoke the Flames {2}{R}{R}: three Savannah Lions (only {1}), a
    /// Raging Goblin ({R}). Every creature is on the menu; three can pay
    /// together, and the answers are judged by whether each pays.</summary>
    [Fact]
    public async Task Convoke_EveryCreatureThatCanPayIsOnTheMenu_AndEachAnswerIsJudged()
    {
        using var game = new TestGame();
        var stoke = game.Place(game.Alice, "Stoke the Flames", ZoneType.Hand);
        var lions = Enumerable.Range(0, 3).Select(_ => Creature(game, game.Alice, "Savannah Lions")).ToList();
        var goblin = Creature(game, game.Alice, "Raging Goblin");
        game.AddMana(game.Alice, "{R}{R}{C}{C}");
        var seeing = Watch(game, game.Alice);

        (await game.CastAsync(game.Alice, stoke, game.Bob)).Should().BeTrue();

        var request = seeing.Requests.Should().ContainSingle(r => r.PaysPartOfTotal != null).Subject;
        request.Candidates.Should().BeEquivalentTo(new object[] { lions[0], lions[1], lions[2], goblin }, "each pays for {1} alone");
        (request.Min, request.Max).Should().Be((0, 3), "two Lions and the Goblin: a third Lion could pay for nothing");
        var hint = request.PaysPartOfTotal!;
        (hint.Kind.Keyword, hint.Rest.ToBraceString()).Should().Be(("Convoke", "{2}{R}{R}"));

        Check(game.Alice, request).IsLegal.Should().BeTrue("choosing nothing is allowed");
        Check(game.Alice, request, lions[0], lions[1], goblin).IsLegal.Should().BeTrue();
        Check(game.Alice, request, lions[2], goblin).IsLegal.Should().BeTrue("any two Lions will do: which one stays is the player's");
        Check(game.Alice, request, lions[0], lions[1], lions[2]).Problem.Should().Contain("only 2 of the 3")
            .And.Contain("{2}{R}{R}", "a third Lion pays for nothing: refused, not left out");
        Check(game.Alice, request, lions[0], lions[1], lions[2], goblin).IsLegal.Should().BeFalse("four is more than three");
        Check(game.Alice, request, lions[0], lions[0]).IsLegal.Should().BeFalse("the same permanent twice");
        Check(game.Alice, request, game.Place(game.Bob, "Savannah Lions")).IsLegal.Should().BeFalse("an opponent's creature is not offered");
        Check(game.Alice, request, [.. hint.Recommended]).IsLegal.Should().BeTrue("what a bot gives is always an answer");
    }

    /// <summary>The bot's answer does not change: the objects its mana does not
    /// pay for, in the order they were given before, whatever the menu.</summary>
    [Fact]
    public async Task TheBotsRecommendation_IsTheFewestItsManaNeeds_InTheOrderTheyAreGivenUp()
    {
        using var game = new TestGame();
        var stoke = game.Place(game.Alice, "Stoke the Flames", ZoneType.Hand);
        var lions = Enumerable.Range(0, 3).Select(_ => Creature(game, game.Alice, "Savannah Lions")).ToList();
        Creature(game, game.Alice, "Raging Goblin");
        game.AddMana(game.Alice, "{R}{R}");
        var seeing = Watch(game, game.Alice);

        (await game.CastAsync(game.Alice, stoke, game.Bob)).Should().BeTrue("two Lions pay {2}, the mana pays {R}{R}");

        var request = seeing.Requests.Single(r => r.PaysPartOfTotal != null);
        request.PaysPartOfTotal!.Recommended.Should().Equal(lions[0], lions[1]);
        lions.Select(l => l.IsTapped).Should().Equal(true, true, false);
    }

    /// <summary>CR 702.51a, 702.66a: a spell with both keywords (Stoke the Flames
    /// {2}{R}{R} with delve granted) asks delve first. What it pays is gone from
    /// the rest, so the convoke menu is of what can pay <i>that</i>: after two
    /// cards pay {2}, a Savannah Lion can pay for nothing and is not offered.</summary>
    [Fact]
    public async Task TwoKinds_EachKindsPromptHasItsOwnMenu_OfWhatIsLeftToPay()
    {
        using var game = new TestGame();
        var stoke = game.Place(game.Alice, "Stoke the Flames", ZoneType.Hand);
        stoke.AddAbility(new KeywordAbility("Delve", stoke, game.Alice));
        var lions = Enumerable.Range(0, 2).Select(_ => Creature(game, game.Alice, "Savannah Lions")).ToList();
        var goblin = Creature(game, game.Alice, "Raging Goblin");
        foreach (var name in new[] { "Opt", "Shock", "Forest" }) game.Place(game.Alice, name, ZoneType.Graveyard);
        game.AddMana(game.Alice, "{R}");
        var seeing = Watch(game, game.Alice);
        seeing.Answer = req => req.Candidates.Take(req.Max).ToList();

        (await game.CastAsync(game.Alice, stoke, game.Bob)).Should().BeTrue();

        var prompts = seeing.Requests.Where(r => r.PaysPartOfTotal != null).ToList();
        prompts.Select(r => r.PaysPartOfTotal!.Kind.Keyword).Should().Equal("Delve", "Convoke");
        (prompts[0].Candidates.Count, prompts[0].Max).Should().Be((3, 2), "{2} of generic mana: two of the three cards");
        prompts[1].PaysPartOfTotal!.Rest.ToBraceString().Should().Be("{R}{R}");
        prompts[1].Candidates.Should().Equal(goblin);
        prompts[1].Max.Should().Be(1);
        game.Alice.Zones.Exile.GetCards().Should().HaveCount(2);
        (goblin.IsTapped, lions.Any(l => l.IsTapped)).Should().Be((true, false));
    }

    // ── Escape keeps cards back (CR 702.138a) ───────────────────────────

    private static PriorityAction.CastSpell Escape(ICard card) =>
        new(card, [], AlternativeCost: PrintedCastCosts.Escapes(card).Single().Item2);

    /// <summary>Phoenix of Ash {2}{R}{R}, escape "exile three other cards", with
    /// delve granted: four other cards leave one that may delve. Every card is
    /// on the menu and the most is one, so which three the escape exiles is
    /// left to the player.</summary>
    [Fact]
    public async Task EscapeWithDelve_TheMostLeavesWhatEscapeExiles_AndAnyCardMayBeTheOneKept()
    {
        using var game = new TestGame();
        var phoenix = game.Place(game.Alice, "Phoenix of Ash", ZoneType.Graveyard);
        phoenix.AddAbility(new KeywordAbility("Delve", phoenix, game.Alice));
        var others = new[] { "Opt", "Shock", "Grizzly Bears", "Forest" }.Select(n => (ICard)game.Place(game.Alice, n, ZoneType.Graveyard)).ToList();
        game.AddMana(game.Alice, "{1}{R}{R}");
        var seeing = Watch(game, game.Alice);
        seeing.Answer = req => [req.Candidates[2]];

        (await game.ActAsync(game.Alice, Escape(phoenix))).Should().BeTrue();

        var request = seeing.Requests.Single(r => r.PaysPartOfTotal != null);
        request.Candidates.Should().BeEquivalentTo(others, "the Phoenix is not one of its own other cards");
        request.Max.Should().Be(1, "four other cards, three of them for the escape cost");
        foreach (var card in others) Check(game.Alice, request, card).IsLegal.Should().BeTrue($"{card.Name} may be the one that delves");
        Check(game.Alice, request, others[0], others[1]).IsLegal.Should().BeFalse("two would leave too few for the escape cost");
        game.Alice.Zones.Graveyard.GetCards().Should().BeEmpty("one delved and three were exiled for escape");
        game.Alice.Zones.Exile.GetCards().Should().HaveCount(4);
    }

    // ── Delve: no mana of a colour, only generic (CR 702.66a) ───────────

    [Fact]
    public async Task Delve_TheMostIsTheGenericManaOfWhatIsLeft_EvenWithMoreCardsThanThat()
    {
        using var game = new TestGame();
        var angler = game.Place(game.Alice, "Gurmag Angler", ZoneType.Hand);
        foreach (var name in new[] { "Opt", "Opt", "Shock", "Shock", "Forest", "Craw Wurm", "Grizzly Bears", "Llanowar Elves" })
            game.Place(game.Alice, name, ZoneType.Graveyard);
        game.AddMana(game.Alice, "{1}{B}");
        var seeing = Watch(game, game.Alice);
        seeing.Answer = req => req.Candidates.Take(req.Max).ToList();

        (await game.CastAsync(game.Alice, angler)).Should().BeTrue();

        var request = seeing.Requests.Single(r => r.PaysPartOfTotal != null);
        (request.Candidates.Count, request.Max).Should().Be((8, 6));
        Check(game.Alice, request, request.Candidates.Cast<ICard>().Take(7).ToArray()).IsLegal.Should().BeFalse();
    }
}
