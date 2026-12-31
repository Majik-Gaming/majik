using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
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
