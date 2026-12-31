using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What saves a creature, beside damage that is prevented anyway (CR 615.1, 701.19a): both bots keep their mana,
/// their Aura and their spell while nothing would die.</summary>
public sealed class SavedAnywayBotTests
{
    private static readonly (bool Client, int Seats)[] Tables = [(false, 2), (true, 2), (false, 4), (true, 4)];

    public static TheoryData<bool, int, string, string, string, bool> Combats()
    {
        var rows = new TheoryData<bool, int, string, string, string, bool>();
        foreach (var (client, seats) in Tables)
            foreach (var aura in new[] { "Serpent Skin", "Carapace" })
            {
                rows.Add(client, seats, aura, "Grizzly Bears", "", true);
                rows.Add(client, seats, aura, "Grizzly Bears", "Mark of Asylum", true);
                rows.Add(client, seats, aura, "Grizzly Bears", "Ethereal Haze", false);
                rows.Add(client, seats, aura, "Cho-Manno, Revolutionary", "", false);
            }
        return rows;
    }

    [Theory]
    [MemberData(nameof(Combats))]
    public async Task ABlockerIsRegeneratedOnlyWhereTheAttackWouldKillIt(bool client, int seats, string name, string body, string beside, bool uses)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var (host, aura) = Enchanted(game, name, body);
        var attacker = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        if (beside == "Mark of Asylum") game.Place(game.Alice, beside);
        var bot = Bot(game, client);
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Bob, game.Alice, attacker);
        LiveAttack.Block(host, attacker);
        if (beside == "Ethereal Haze") await WithOwnShield(game, bot, host, aura, beside, []);

        await Expect(game, bot, aura, uses);
    }

    public static TheoryData<bool, int, string, string, string, bool> Burns()
    {
        var rows = new TheoryData<bool, int, string, string, string, bool>();
        foreach (var (client, seats) in Tables)
            foreach (var aura in new[] { "Serpent Skin", "Phantom Wings" })
            {
                rows.Add(client, seats, aura, "Grizzly Bears", "", true);
                rows.Add(client, seats, aura, "Grizzly Bears", "Mark of Asylum", false);
                rows.Add(client, seats, aura, "Grizzly Bears", "Shielded Passage", false);
                rows.Add(client, seats, aura, "Cho-Manno, Revolutionary", "", false);
            }
        return rows;
    }

    [Theory]
    [MemberData(nameof(Burns))]
    public async Task ABurntCreatureIsSavedOnlyWhereTheSpellWouldKillIt(bool client, int seats, string name, string body, string beside, bool uses)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var (host, aura) = Enchanted(game, name, body);
        if (beside == "Mark of Asylum") game.Place(game.Alice, beside);
        var bot = Bot(game, client);
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", host);
        if (beside == "Shielded Passage") await WithOwnShield(game, bot, host, aura, beside, [host]);

        await Expect(game, bot, aura, uses);
    }

    [Theory]
    [InlineData(false, 2, false), InlineData(true, 2, false), InlineData(false, 4, false), InlineData(true, 4, false)]
    [InlineData(false, 2, true), InlineData(true, 2, true), InlineData(false, 4, true), InlineData(true, 4, true)]
    public async Task AFogIsKeptWhileTheBlockerHasAShield(bool client, int seats, bool shielded)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var blocker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
        var fog = game.Place(game.Alice, "Ethereal Haze", ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        var bot = Bot(game, client);
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Bob, game.Alice, attacker);
        LiveAttack.Block(blocker, attacker);
        if (shielded) blocker.AddRegenerationShield();

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));

        if (shielded) Assert.IsType<PriorityAction.PassAction>(action);
        else Assert.Same(fog, Assert.IsType<PriorityAction.CastSpell>(action).Card);
    }

    [Theory]
    [InlineData(false, 2), InlineData(true, 2), InlineData(false, 4), InlineData(true, 4)]
    public async Task NoLifeOrCreatureIsSpentBeforeOurPreventionResolves(bool client, int seats)
    {
        foreach (var name in new[] { "Ethereal Champion", "Martyrs' Tomb", "Sigarda's Imprisonment" })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            var source = (Permanent)game.Place(you, name);
            var host = name == "Ethereal Champion" ? source : (Permanent)game.Place(you, "Hill Giant");
            if (name == "Sigarda's Imprisonment")
            {
                source.AttachTo(host);
                game.AddMana(you, "4W");
            }
            host.MarkDamage(host.GetEffectiveToughness() - 2);
            game.SetTurn(game.Bob);
            await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", host);
            await ScenarioKit.Cast(game, you, "Safe Passage", "2W");
            var bot = Bot(game, client);

            await Expect(game, bot, source, uses: false);
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
            await Expect(game, bot, source, uses: false);
            await game.ResolveAsync();
            Assert.True(host.IsPresentOnBattlefield);
            Assert.Equal(20, you.LifeTotal);
        }
    }

    // CR 608.1. A response above the shield will resolve before it can save the creature.
    [Theory]
    [InlineData(false, 2), InlineData(true, 4)]
    public async Task AResponseAboveOurShieldStillNeedsAnAnswer(bool client, int seats)
    {
        foreach (var name in new[] { "Regeneration", "Phantom Wings", "Martyrs' Tomb" })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var host = (Permanent)game.Place(game.Alice, "Hill Giant");
            var source = (Permanent)game.Place(game.Alice, name);
            if (name != "Martyrs' Tomb") source.AttachTo(host);
            game.SetTurn(game.Bob);
            await ScenarioKit.Cast(game, game.Alice, "Safe Passage", "2W");
            await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", host);
            game.AddMana(game.Alice, "G");

            await Expect(game, Bot(game, client), source, uses: true);
        }
    }

    [Theory]
    [InlineData(false, 2), InlineData(true, 4)]
    public async Task OnePoolCannotStopTwoLethalHits(bool client, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var first = (Permanent)game.Place(game.Bob, "Hill Giant");
        var second = (Permanent)game.Place(game.Bob, "Hill Giant");
        var fog = game.Place(game.Alice, "Ethereal Haze", ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        game.Alice.LifeTotal = 3;
        var pool = new FiniteDamageShield(game.Alice, 3);
        game.Services.Replacements.Register(pool);
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Bob, game.Alice, first, second);
        LiveAttack.NoBlocks(game.Bob);

        var action = await Bot(game, client).ChoosePriorityActionAsync(game.Context(game.Alice));

        Assert.Same(fog, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        Assert.Equal(3, pool.RemainingPool);
    }

    [Theory]
    [InlineData(false, 2), InlineData(true, 4)]
    public async Task AFirstStrikeKillSparesTheRegenerationCostUnlessTheHitIsPrevented(bool client, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var (host, aura) = Enchanted(game, "Regeneration", "Grizzly Bears");
        game.AddMana(game.Alice, "G");
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(host, "First strike"));
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Bob, game.Alice, attacker);
        LiveAttack.Block(host, attacker);
        var bot = Bot(game, client);

        await Expect(game, bot, aura, uses: false);
        await ScenarioKit.Cast(game, game.Bob, "Shielded Passage", "W", attacker);
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
        await Expect(game, bot, aura, uses: true);
    }

    [Theory]
    [InlineData(false, 2), InlineData(true, 4)]
    public async Task AResolvedPreventionAloneCanMakeAnAttackPointless(bool client, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        giant.ClearSummoningSickness();
        await ScenarioKit.Cast(game, game.Bob, "Fend Off", "1W", giant);
        await game.ResolveAsync();
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        var request = new AttackRequest(game.Alice, [giant], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var plan = await Bot(game, client).DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), request.Eligible);
        Assert.Empty(plan.Attackers);
    }

    [Theory]
    [InlineData(false, 2), InlineData(true, 4)]
    public async Task OneExposedBlockerNeedsOnlyOneAnswer(bool client, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var (host, _) = Enchanted(game, "Regeneration", "Grizzly Bears");
        var bank = (Permanent)game.Place(game.Alice, "Fog Bank");
        var first = (Permanent)game.Place(game.Bob, "Hill Giant");
        var second = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.Place(game.Alice, "Ethereal Haze", ZoneType.Hand);
        game.AddMana(game.Alice, "GW");
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        var combat = LiveAttack.Declare(game.Bob, game.Alice, first, second);
        combat.DeclareBlockers([new(host, first), new(bank, second)]);
        var bot = Bot(game, client);

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        Assert.True(action is PriorityAction.CastSpell or PriorityAction.ActivateAbility);
        Assert.True(await game.ActAsync(game.Alice, action));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        await game.ResolveAsync();
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
    }

    [Theory]
    [InlineData(false, 2), InlineData(true, 4)]
    public async Task ARedirectedHitDoesNotThreatenTheOriginalBlocker(bool client, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var (host, aura) = Enchanted(game, "Regeneration", "Grizzly Bears");
        game.AddMana(game.Alice, "G");
        var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
        var other = (Permanent)game.Place(game.Alice, "Rumbling Baloth");
        game.Services.Replacements.Register(new Redirect(host, other));
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Bob, game.Alice, attacker);
        LiveAttack.Block(host, attacker);

        await Expect(game, Bot(game, client), aura, uses: false);
        Assert.Equal(3, DamageFunnel.Deal(host, 3, attacker, combat: true));
        Assert.Equal(0, host.MarkedDamage);
        Assert.Equal(3, other.MarkedDamage);
    }

    private sealed class Redirect(Permanent from, Permanent to) : IReplacementEffect<DamageIntent>
    {
        public bool OneShot => false;
        public object Tag => this;
        public bool Applies(DamageIntent intent, IReadOnlyList<object> history) => intent.TargetCreature == from;
        public DamageIntent Replace(DamageIntent intent, IReadOnlyList<object> history) => intent with { TargetCreature = to };
        public DamageIntent Preview(DamageIntent intent, IReadOnlyList<object> history) => Replace(intent, history);
    }

    [Theory]
    [InlineData(false), InlineData(true)]
    public async Task AShieldedBlockerStopsALoneAttackerOnlyWhileItCanBlock(bool client)
    {
        using var game = new TestGame();
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        var bank = (Permanent)game.Place(game.Bob, "Fog Bank");
        var bot = Bot(game, client);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        var request = new AttackRequest(game.Alice, [attacker], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var context = game.Context(game.Alice).Declaring(request);
        Assert.Empty((await bot.DeclareAttackersAsync(context, request.Eligible)).Attackers);
        bank.Tap();
        Assert.Single((await bot.DeclareAttackersAsync(context, request.Eligible)).Attackers);
    }

    // The bot has priority while its own spell waits, and again once it has resolved.
    private static async Task WithOwnShield(TestGame game, IPlayerAgent bot, Permanent host, Permanent aura, string spell, object[] targets)
    {
        await ScenarioKit.Cast(game, game.Alice, spell, "W", targets);
        await Expect(game, bot, aura, uses: false);
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
        Assert.Equal(0, host.RegenerationShieldCount);
        Assert.Same(host, aura.AttachedTo);
    }

    private static (Permanent Host, Permanent Aura) Enchanted(TestGame game, string name, string body)
    {
        var host = (Permanent)game.Place(game.Alice, body);
        var aura = (Permanent)game.Place(game.Alice, name);
        aura.AttachTo(host);
        if (name == "Serpent Skin") game.AddMana(game.Alice, "G");
        return (host, aura);
    }

    private static async Task Expect(TestGame game, IPlayerAgent bot, Permanent aura, bool uses)
    {
        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        if (uses) Assert.Same(aura, Assert.IsType<PriorityAction.ActivateAbility>(action).Ability.Source);
        else Assert.IsType<PriorityAction.PassAction>(action);
    }

    private static IPlayerAgent Bot(TestGame game, bool client)
    {
        IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return bot;
    }
}
