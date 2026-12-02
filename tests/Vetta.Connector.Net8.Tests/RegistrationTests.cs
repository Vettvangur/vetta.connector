using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Vetta.Connector.Tests;

public sealed class RegistrationTests
{
    [Fact]
    public void AddVettaConnector_resolves_the_clients_on_net8()
    {
        Assert.Equal(8, Environment.Version.Major);

        using var provider = new ServiceCollection()
            .AddVettaConnector(options =>
            {
                options.BaseUrl = new("https://localhost/");
                options.ApplicationId = "fixture";
                options.ApiKey = "fixture-key";
            })
            .BuildServiceProvider(validateScopes: true);

        Assert.IsType<VettaClient>(provider.GetRequiredService<IVettaClient>());
        Assert.NotNull(provider.GetRequiredService<IVettaPasskeyClient>());
        Assert.NotNull(provider.GetRequiredService<IVettaDeviceLinkClient>());
        Assert.NotNull(provider.GetRequiredService<IVettaCompanyClient>());
    }

    [Fact]
    public void AddVettaConnector_rejects_invalid_configuration_on_net8()
    {
        using var provider = new ServiceCollection()
            .AddVettaConnector(options => options.BaseUrl = new("http://localhost/"))
            .BuildServiceProvider();

        Assert.Throws<ArgumentException>(() =>
            provider.GetRequiredService<IOptions<VettaConnectorOptions>>().Value);
    }
}
