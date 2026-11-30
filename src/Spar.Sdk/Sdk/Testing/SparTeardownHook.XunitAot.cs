// Added by Spar.Sdk to xUnit test projects in the NativeAOT lane (decision "Fixture rules: the teardown hook").
using Spar.Testing;
using Xunit.v3;

[assembly: SparTestHooks.SparTeardownHook]

namespace SparTestHooks;

/// <summary>
/// The NativeAOT lane's copy of the teardown hook: xUnit's source-generated flavour gives the hook the test itself
/// instead of the method. It raises, after each test, the failures to stop an app that <c>SparTestApp</c> kept, and tells
/// the test host the test's Surface trait.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class SparTeardownHookAttribute : BeforeAfterTestAttribute
{
    public override void Before(ICodeGenTest test)
    {
        // A Windows Sandbox test runs only in its guest (SPAR_SANDBOX=run starts one): anywhere else it is skipped.
        if (SparTestCleanup.SandboxSkip(Values(test.Traits, "Sandbox")) is { } reason)
        {
            Xunit.Assert.Skip(reason);
        }

        SparTestCleanup.Begin(test.UniqueID, static () => Xunit.TestContext.Current.Test?.UniqueID, Values(test.Traits, "Surface"));
    }

    public override void After(ICodeGenTest test)
    {
        var failures = SparTestCleanup.End(test.UniqueID);
        if (failures.Count == 1)
        {
            throw new InvalidOperationException("The app did not stop cleanly after the test.", failures[0]);
        }

        if (failures.Count > 1)
        {
            throw new AggregateException("The apps did not stop cleanly after the test.", failures);
        }
    }

    /// <summary>
    /// The values of one of the test's traits, which xUnit merges from the method, its class and the assembly: <c>Surface</c>,
    /// for the test host to refuse a Window or Browser test without it, and <c>Sandbox</c>, for the skip outside the guest.
    /// </summary>
    private static IReadOnlyCollection<string> Values(IReadOnlyDictionary<string, IReadOnlyCollection<string>> traits, string trait)
    {
        foreach (var (name, values) in traits)
        {
            if (string.Equals(name, trait, StringComparison.OrdinalIgnoreCase))
            {
                return values;
            }
        }

        return [];
    }
}
