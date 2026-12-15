using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// A copy of a <see cref="TestGame"/>, open and ready to act in: what the bot's
/// search makes (<see cref="SandboxGame.From"/>), with a scripted agent per seat.
/// Make it in a synchronous method: the copy's scope is put on that async flow.
/// </summary>
internal sealed class GameCopy : IDisposable
{
    private readonly Dictionary<Player, ScriptedAgent> _scripts = new();
    private readonly IDisposable _scope;

    /// <param name="withStack">False copies no stack, so a game with an ability on it can be
    /// copied and played (#5533).</param>
    public GameCopy(TestGame live, Player? active = null, StepStateType step = StepStateType.PreCombatMain,
        bool withStack = true)
        : this(live.Players, live.Services, live.Context().TurnState, active ?? live.Alice, step, withStack)
    {
    }

    private GameCopy(IReadOnlyList<Player> players, GameServices services, TurnState? turnState,
        Player active, StepStateType step, bool withStack = true)
    {
        Sandbox = SandboxGame.From(players, new GameRandom(7),
            p => _scripts[p] = new ScriptedAgent { PlainAnswers = true },
            withStack ? services.Stack : null, turnState, services.Cards);
        _scope = Sandbox.Driver.Open();
        Sandbox.Driver.SetPosition(Of(active), 1, step);
    }

    public SandboxGame Sandbox { get; }

    public Majik.Core.Game.Game Game => Sandbox.Game;

    public GameServices Services => Game.Services;

    public Player Of(Player live) => Sandbox.State.PlayerFor(live);

    public T Of<T>(T live) where T : Card => (T)Sandbox.State.CopyOf(live, live.Ref);

    public ScriptedAgent Script(Player live) => _scripts[Of(live)];

    /// <summary>A copy of this copy (a nested search node).</summary>
    public GameCopy Fork() => new(Game.Players, Services,
        Sandbox.Driver.ContextFor(Game.Players[0]).TurnState,
        Game.Players[0], StepStateType.PreCombatMain);

    /// <summary>A new card of <paramref name="live"/>'s seat, placed like <see cref="TestGame.Place(Player,string,ZoneType)"/>.</summary>
    public Card Place(Player live, string name, ZoneType zone)
    {
        using var scope = Game.EnterScope();
        return (Card)Game.Place(Of(live), Game.CreateCard(Of(live), name), zone);
    }

    /// <summary>A real move of one of the copy's cards.</summary>
    public async Task MoveAsync(Card copied, ZoneType to)
    {
        using var scope = Game.EnterScope();
        var player = copied.Controller ?? copied.Owner!;
        await Services.Zones.MoveCardAsync(copied, copied.Zone, to,
            new Majik.Core.Abilities.ResolutionContext(player, null, Sandbox.Driver.ContextFor(player),
                Array.Empty<IReadOnlyList<object>>()),
            player);
    }

    public async Task ResolveAsync()
    {
        using var scope = Game.EnterScope();
        await Sandbox.Driver.PriorityRoundAsync();
    }

    /// <summary>The step in progress ends and <paramref name="step"/> is played, as
    /// <see cref="TestGame.BeginStepAsync"/>.</summary>
    public async Task BeginStepAsync(StepStateType step)
    {
        using var scope = Game.EnterScope();
        Sandbox.Driver.BeginStep(step);
        await Sandbox.Driver.PriorityRoundAsync();
    }

    public async Task RunTurnAsync(Player live, int turn)
    {
        using var scope = Game.EnterScope();
        await Sandbox.Driver.RunTurnAsync(Of(live), turn);
    }

    public async Task<bool> ActAsync(Player live, PriorityAction action)
    {
        using var scope = Game.EnterScope();
        return await Sandbox.Driver.ActAsync(Of(live), action);
    }

    public void Dispose() => _scope.Dispose();
}
