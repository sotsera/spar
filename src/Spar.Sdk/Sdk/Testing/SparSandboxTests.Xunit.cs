// Added by Spar.Sdk to an end-to-end test project tested with SPAR_SANDBOX=run; not part of the app.
using Spar.Testing;
using Xunit;

namespace SparTestHooks;

/// <summary>
/// The Windows Sandbox run of this project's tests tagged <c>[Trait(SparSandbox.Lane, …)]</c>: the build published the
/// project with NativeAOT, the first row starts one sandbox and runs each lane's tests there, and every guest test comes
/// back as a row of its own, with the guest's outcome, message and output. The tagged tests themselves are skipped in
/// this process: they ran in the guest.
/// </summary>
public sealed class WindowsSandbox
{
    public static async Task<IEnumerable<TheoryDataRow<int>>> Rows()
    {
        var cases = await SparSandboxRun.CasesAsync(typeof(WindowsSandbox).Assembly);
        return cases.Select((row, index) => new TheoryDataRow<int>(index) { TestDisplayName = row.Name, Skip = row.Skip });
    }

    [Theory(DisableDiscoveryEnumeration = true)]
    [MemberData(nameof(Rows))]
    public async Task Guest(int row)
    {
        var result = (await SparSandboxRun.CasesAsync(typeof(WindowsSandbox).Assembly))[row];
        if (result.Skip is { } reason)
        {
            Assert.Skip(reason);
        }

        if (result.Failure is { } failure)
        {
            Assert.Fail(failure);
        }
    }
}
