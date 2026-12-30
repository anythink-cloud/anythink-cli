using System.Net;
using System.Net.Sockets;
using System.Text;
using AnythinkCli.Auth;
using AnythinkCli.Commands;
using AnythinkCli.Config;
using FluentAssertions;
using RichardSzalay.MockHttp;

namespace AnythinkCli.Tests;

[Collection("ConsoleOutput")]
public class SocialAuthFlowTests
{
    [Theory]
    [InlineData("google", "Google")]
    [InlineData("microsoft", "Microsoft")]
    public void DisplayName_NamesTheProvider(string provider, string expected) =>
        SocialAuthFlow.DisplayName(provider).Should().Be(expected);

    [Fact]
    public async Task SigningIn_WithAProviderThatReturnsAnInsecureUrl_RefusesToOpenIt()
    {
        var requested = await WithInsecureProvider(async eff =>
        {
            var act = () => SocialAuthFlow.RunAsync(eff, "microsoft");
            await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*non-https*");
        });

        requested.Should().Be("/org/42/auth/v1/microsoft/authorize");
    }

    [Theory]
    [InlineData("google", "Google")]
    [InlineData("microsoft", "Microsoft")]
    public async Task LoginCommand_AsksTheProviderChosen_AndFailsWhenItCannotSignIn(string provider, string name)
    {
        var requested = await WithInsecureProvider(async eff =>
        {
            var dir = Directory.CreateTempSubdirectory("anythink-cli-tests-");
            ConfigService.ConfigDirOverride = dir.FullName;
            try
            {
                ConfigService.SaveAndActivatePlatform("local", eff);
                new Uri(ConfigService.ResolvePlatform().MyAnythinkUrl).IsLoopback.Should().BeTrue();
                var (code, output) = await CommandRunner.RunAsync(new MockHttpMessageHandler(), () =>
                    new PlatformLoginCommand().ExecuteAsync(null!, new PlatformLoginSettings { Google = provider == "google", Microsoft = provider == "microsoft" }));

                code.Should().Be(1);
                output.Should().Contain($"Opening browser for {name} sign-in");
                ConfigService.ResolvePlatform().Token.Should().BeNullOrEmpty();
            }
            finally
            {
                ConfigService.ConfigDirOverride = null;
                dir.Delete(true);
            }
        });

        requested.Should().Be($"/org/42/auth/v1/{provider}/authorize");
    }

    private static async Task<string> WithInsecureProvider(Func<PlatformConfig, Task> signIn)
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        using var server = new HttpListener();
        server.Prefixes.Add($"http://localhost:{port}/");
        server.Start();
        var serving = Task.Run(async () =>
        {
            var ctx = await server.GetContextAsync();
            var body = Encoding.UTF8.GetBytes("""{"authorization_url":"http://login.example.test/authorize"}""");
            await ctx.Response.OutputStream.WriteAsync(body);
            ctx.Response.Close();
            return ctx.Request.Url!.AbsolutePath;
        });

        await signIn(new PlatformConfig { MyAnythinkUrl = $"http://localhost:{port}", MyAnythinkOrgId = "42" });
        return await serving.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
