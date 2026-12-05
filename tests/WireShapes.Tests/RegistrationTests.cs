using Microsoft.Extensions.DependencyInjection;
using Spar;
using Spar.Testing;

namespace WireShapes.Tests;

/// <summary>
/// The bare executable's own registration (<c>docs/app-model.md</c> 3.25) in the test host, which keeps it in memory:
/// an app that declares <c>OnFirstStart()</c> is registered once the test has it, and removing and registering again
/// change its state; nothing reaches the machine.
/// </summary>
public sealed class RegistrationTests
{
    [Fact]
    public async Task The_first_start_registers_in_memory_and_the_app_can_remove_and_register_again()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await SparTestApp.StartAsync<Program>(cancellationToken: cancellationToken);
        var registration = app.Services.GetRequiredService<IAppRegistration>();

        Assert.Equal(AppRegistrationState.Registered, registration.State);

        await registration.RemoveAsync(cancellationToken);
        Assert.Equal(AppRegistrationState.NotRegistered, registration.State);

        await registration.RegisterAsync(cancellationToken);
        Assert.Equal(AppRegistrationState.Registered, registration.State);
    }
}
