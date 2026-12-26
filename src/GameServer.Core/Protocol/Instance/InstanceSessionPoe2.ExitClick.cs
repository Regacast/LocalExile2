namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// An exit to another area taken by a click, as in the live game: who only walks past a doorway stays. A boss's room may have
/// its second way out right at its entrance (the Tomb of the Consort), where walking in would lead back out. For the headless
/// player: the client's click on an exit is not mapped yet, so with a client the walk takes it (<see cref="ExitReach"/>).
/// The stairs within an area are clicked too (<see cref="UseOnStair"/>): the click walks up to them.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // How long a click waits for the character to be near enough.
    private const double ExitClickSeconds = 1, StairClickSeconds = 3;

    private (int Exit, double At)? _exitClicked;

    /// <summary>Whether an exit to another area or a stair takes the player only when it is clicked.</summary>
    public bool ExitsByClick { get; set; }

    /// <summary>A click on an exit to another area. False when the id is none.</summary>
    public bool ClickExit(uint id, double now)
    {
        lock (_lock)
        {
            long i = (long)id - ExitId(0);
            if (!ExitsByClick || i < 0 || i >= _exits.Count || _exits[(int)i].InAreaTarget is not null) return false;
            _exitClicked = ((int)i, now);
            return true;
        }
    }

    private bool ExitIsClicked(int i, double now) => _exitClicked is { } click && click.Exit == i
        && now - click.At <= (_exits[i].InAreaTarget is null ? ExitClickSeconds : StairClickSeconds);
}
