namespace Spar.Machine;

/// <summary>A host's way of keeping the machine awake: the Windows power request, the Linux inhibitor, a test's fake.</summary>
internal interface INativePower
{
    /// <summary>
    /// Keeps the machine from idle sleep until the result is disposed (any thread, at most once). Never blocks on the
    /// system: a host whose request takes time makes it in the background, and a dispose before it is taken releases
    /// it once it is.
    /// </summary>
    IDisposable Hold(string reason);
}

/// <summary>
/// The app's <see cref="IPower"/> (decision "M3f's decide-first questions", item 6): the reason checked, then the host's
/// hold. A host with none (the loopback host) holds nothing.
/// </summary>
internal sealed class SparPower(INativePower? native) : IPower
{
    /// <summary>The longest reason taken, in UTF-16 code units: the system's tools show it on one line.</summary>
    public const int MaxReasonLength = 256;

    public IDisposable KeepAwake(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (reason.Length > MaxReasonLength)
        {
            throw new ArgumentException($"The reason is longer than {MaxReasonLength} characters; the system shows it on one line.", nameof(reason));
        }

        return native?.Hold(reason) ?? new NoHold();
    }

    private sealed class NoHold : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
