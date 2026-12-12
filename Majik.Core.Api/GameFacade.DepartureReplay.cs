using Majik.Core.Game;

namespace Majik.Core.Api;

public sealed partial class GameFacade
{
    // One cursor for human answers and host input. A bot can drive the
    // game across any number of checkpoints without surfacing a prompt.
    private sealed class ReplayCursor(GameFacade facade, IReadOnlyList<LoggedCommand> log)
    {
        private int _index;
        internal int Number => _index + 1;
        internal LoggedCommand? Next => _index < log.Count ? log[_index] : null;

        internal Task Accept(Commands.GameCommand command)
        {
            // Submit can release the engine before it returns. Advance while
            // holding the same gate that the next intake point acquires.
            lock (facade._game.InputGate)
            {
                var settled = facade.AcceptCommand(command);
                _index++;
                return settled;
            }
        }

        internal InvalidOperationException Error(string reason) =>
            new($"Recovery failed at command {Number} ({Next?.Command.GetType().Name}): {reason}");

        internal async Task BeforeStartAsync()
        {
            var game = facade._game;
            game.ReplayDeparture = Feed;
            game.RecordDeparture = Record;
            using var flow = EngineFlow.Enter(game);
            while (Next?.Command is LoggedDeparture { Input.Point.Boundary: DepartureBoundary.PreStart })
            {
                if (!await game.TakeUpConcessionsAsync(DepartureBoundary.PreStart).ConfigureAwait(false))
                    throw Error("Invalid pre-start checkpoint.");
            }
        }

        // Only actual intake consumes a marker. This also detects a request
        // taken up by a nested return at a different point.
        private void Record(DepartureInput input)
        {
            if (Next?.Command is not LoggedDeparture expected || expected.Input != input)
                throw Error("Departure did not match the recorded intake.");
            facade._log.AppendDeparture(input);
            _index++;
        }

        // A return during this loss may itself take up the next loss.
        // Feed just one request. The drain asks again after immediate returns.
        // A positive result identifies the interrupted input for diagnostics.
        private int Feed(DeparturePoint point, int order)
        {
            var game = facade._game;
            if (Next?.Command is not LoggedDeparture marker || marker.Input.Point != point) return 0;
            // Entry preparation checks again after the interrupted wait.
            if (game.HasPendingConcession) return Number;
            var input = marker.Input;
            if (input.Order != order || input.Reason is not (LeaveReason.Lost or LeaveReason.Conceded)
                || facade.Seats.Count < 3 || (uint)input.Seat >= facade.Seats.Count)
                throw Error("Invalid departure order, reason or seat.");
            var player = facade.Seats[input.Seat];
            if (facade.Seats.Count(p => !p.HasLost) <= 1 || player.HasLost || game.IsRequested(input.Seat))
                throw Error("Departure requires a live seat in a running game.");
            game.QueueDeparture(player, input.Reason);
            return Number;
        }
    }
}
