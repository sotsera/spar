namespace Spar.Testing;

/// <summary>
/// The app did not start in the test, for a reason a desktop run reports as a start-up problem with a fixed exit code:
/// data a newer version wrote (exit code 12), or an upgrade hook that failed (exit code 11).
/// </summary>
public sealed class SparStartupException : Exception
{
    internal SparStartupException(StartupProblem problem, Exception inner)
        : base(problem.Details, inner)
    {
        Problem = problem;
    }

    /// <summary>The problem, as <c>spar.OnStartupProblem</c> receives it in a desktop run.</summary>
    public StartupProblem Problem { get; }

    /// <summary>The exit code a desktop run ends with.</summary>
    public int ExitCode => Problem.ExitCode;
}
