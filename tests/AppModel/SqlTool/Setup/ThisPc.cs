using Spar;

namespace SqlTool.Setup;

public sealed record ThisPcState(bool CanChange, bool Registered);

/// <summary>The settings page's "Open SQL Tool links and recipes on this PC" switch.</summary>
[SparContract]
public sealed class ThisPc(IAppRegistration registration)
{
    [SparCommand]
    public Task<ThisPcState> GetAsync() => Task.FromResult(Describe());

    [SparCommand]
    public async Task<ThisPcState> SetAsync(bool registered, CancellationToken cancellationToken)
    {
        // An installed copy, or a run that cannot register, has no switch: the page hides it when CanChange is false.
        if (Describe().CanChange)
        {
            await (registered ? registration.RegisterAsync(cancellationToken) : registration.RemoveAsync(cancellationToken));
        }

        return Describe();
    }

    private ThisPcState Describe() => registration.State switch
    {
        AppRegistrationState.Registered => new ThisPcState(CanChange: true, Registered: true),
        AppRegistrationState.NotRegistered => new ThisPcState(CanChange: true, Registered: false),
        AppRegistrationState.Installed or AppRegistrationState.Unavailable => new ThisPcState(CanChange: false, Registered: false),
        _ => new ThisPcState(CanChange: false, Registered: false),
    };
}
