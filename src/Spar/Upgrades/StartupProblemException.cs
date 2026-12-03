namespace Spar.Upgrades;

/// <summary>
/// A start-up problem found once the app's services are being built (a failed upgrade), or by the test host, which has
/// no message to show: the host reports <see cref="Problem"/> and exits with its code.
/// </summary>
internal sealed class StartupProblemException(StartupProblem problem) : Exception(problem.Details)
{
    public StartupProblem Problem { get; } = problem;
}
