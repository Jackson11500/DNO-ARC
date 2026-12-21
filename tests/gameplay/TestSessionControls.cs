using System;
using System.IO;
using DnoCoop.Core;

class TestSessionControls
{
    static int checks;
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; }
    static void Reject(Action call, string message)
    {
        bool rejected = false;
        try { call(); } catch (ArgumentException) { rejected = true; } catch (InvalidDataException) { rejected = true; }
        Check(rejected, message);
    }
    static bool Same(SessionTimeState a, SessionTimeState b)
    { return a.Version == b.Version && a.Speed == b.Speed && a.LastSpeed == b.LastSpeed; }
    static void Apply(SessionTimeAuthority authority, byte slot, ulong sequence, SessionTimeAction action, byte speed, byte last)
    {
        var request = new SessionTimeRequest { Sequence = sequence, Action = action };
        var packet = new Packet { Epoch = 7, Kind = MessageKind.TimeRequest, TimeRequest = request };
        var decoded = Protocol.Decode(Protocol.Encode(packet, 6), 6);
        Check(decoded.TimeRequest.Sequence == sequence && decoded.TimeRequest.Action == action, "time request wire round trip");
        ulong version = authority.State.Version;
        Check(authority.Apply(slot, decoded.TimeRequest) == ResultCode.Committed, "time request committed for slot " + slot);
        var state = authority.State;
        Check(state.Version == version + 1 && state.Speed == speed && state.LastSpeed == last, "authoritative time state for " + action);
        var statePacket = new Packet { Epoch = 7, Kind = MessageKind.TimeState, TimeState = state };
        Check(Same(Protocol.Decode(Protocol.Encode(statePacket, 6), 6).TimeState, state), "authoritative time state wire round trip");
    }
    static void Run()
    {
        var shared = new SessionTimeAuthority();
        for (byte slot = 0; slot < 6; slot++)
        {
            // Each player has an independent sequence and identical five actions.
            Apply(shared, slot, 1, SessionTimeAction.Normal, 1, 1);
            Apply(shared, slot, 2, SessionTimeAction.Double, 2, 2);
            Apply(shared, slot, 3, SessionTimeAction.Pause, 0, 2);
            Apply(shared, slot, 4, SessionTimeAction.Resume, 2, 2);
            Apply(shared, slot, 5, SessionTimeAction.Quadruple, 4, 4);
            var unchanged = shared.State;
            Check(shared.Apply(slot, new SessionTimeRequest { Sequence = 5, Action = SessionTimeAction.Pause }) == ResultCode.Expired, "duplicate rejected");
            Check(Same(unchanged, shared.State), "duplicate does not change the clock");
            Check(shared.Apply(slot, new SessionTimeRequest { Sequence = 7, Action = SessionTimeAction.Normal }) == ResultCode.SequenceGap, "sequence gap rejected");
            Check(Same(unchanged, shared.State), "gap does not change the clock");
            Reject(() => shared.Apply(slot, new SessionTimeRequest { Sequence = 6, Action = (SessionTimeAction)5 }), "unknown time action rejected");
            Reject(() => shared.Apply(slot, new SessionTimeRequest { Sequence = 0, Action = SessionTimeAction.Pause }), "zero sequence rejected");
            Apply(shared, slot, 6, SessionTimeAction.Pause, 0, 4);
            Apply(shared, slot, 7, SessionTimeAction.Pause, 0, 4);
            Apply(shared, slot, 8, SessionTimeAction.Resume, 4, 4);
        }
        var previous = shared.State;
        Reject(() => shared.Apply(6, new SessionTimeRequest { Sequence = 1, Action = SessionTimeAction.Normal }), "unoccupied out-of-range slot rejected");
        Check(Same(previous, shared.State), "invalid slot does not change the clock");
        var frozen = shared.PauseForDisconnect();
        Check(frozen.Paused && frozen.LastSpeed == 4 && frozen.Version == previous.Version + 1, "disconnect freezes without losing speed intent");
        Check(Same(frozen, shared.PauseForDisconnect()), "duplicate disconnect is idempotent");
        var restored = shared.RestoreAfterJoin(previous);
        Check(restored.Speed == 4 && restored.LastSpeed == 4 && restored.Version == frozen.Version + 1, "join restores the shared speed");
        Apply(shared, 5, 9, SessionTimeAction.Pause, 0, 4);
        previous = shared.State;
        shared.PauseForDisconnect();
        restored = shared.RestoreAfterJoin(previous);
        Check(restored.Paused && restored.LastSpeed == 4, "join preserves deliberate guest pause");
        Apply(shared, 0, 9, SessionTimeAction.Resume, 4, 4);
        Reject(() => shared.RestoreAfterJoin(new SessionTimeState { Version = 1, Speed = 3, LastSpeed = 1 }), "invalid recovery speed rejected");
        Console.WriteLine("PASS SessionControls: " + checks + " managed checks; six players share pause/resume/1x/2x/4x through existing authority and wire.");
    }
    public static void Main() { try { Run(); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
}
