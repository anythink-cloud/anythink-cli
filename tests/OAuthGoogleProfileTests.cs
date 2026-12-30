using System.Net;
using System.Net.Sockets;
using AnythinkCli.Commands;
using AnythinkCli.Config;
using FluentAssertions;
using Spectre.Console;

namespace AnythinkCli.Tests;

// Rule: `oauth google` reads and saves the project named by --profile, never the active one.
[Collection("SequentialConfig")]
public class OAuthGoogleProfileTests : IDisposable
{
    private readonly string _tempDir = Directory.CreateTempSubdirectory().FullName;
    private readonly HttpListener _listener = new();
    private readonly List<string> _requests = [];
    private readonly StringWriter _output = new();
    private readonly IAnsiConsole _originalConsole = AnsiConsole.Console;
    private readonly string _url;

    public OAuthGoogleProfileTests()
    {
        var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        _url = $"http://127.0.0.1:{((IPEndPoint)tcp.LocalEndpoint).Port}";
        tcp.Stop();
        _listener.Prefixes.Add(_url + "/");
        _listener.Start();
        _ = Task.Run(Serve);

        ConfigService.ConfigDirOverride = _tempDir;
        ConfigService.SaveProfile("active", new AnythinkCli.Config.Profile { OrgId = "111", ApiKey = "k", InstanceApiUrl = _url });
        ConfigService.SaveProfile("staging", new AnythinkCli.Config.Profile { OrgId = "222", ApiKey = "k", InstanceApiUrl = _url });

        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Interactive = InteractionSupport.Yes,
            Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false },
            Out = new AnsiConsoleOutput(_output),
        });
        console.Profile.Width = 240;
        AnsiConsole.Console = new EnterKeyConsole(console, "id\rsecret\r");
    }

    public void Dispose()
    {
        AnsiConsole.Console = _originalConsole;
        ProfileContext.Current = null;
        ConfigService.ConfigDirOverride = null;
        _listener.Close();
        Directory.Delete(_tempDir, true);
    }

    private async Task Serve()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); } catch { return; }
            lock (_requests) _requests.Add($"{ctx.Request.HttpMethod} {ctx.Request.Url!.AbsolutePath}");
            ctx.Response.ContentType = "application/json";
            await ctx.Response.OutputStream.WriteAsync("""{"enabled":true}"""u8.ToArray());
            ctx.Response.Close();
        }
    }

    [Theory]
    [InlineData("staging", "222")]
    [InlineData(null, "111")]
    public async Task Status_ReadsTheNamedProfileOrTheActiveOne(string? profile, string org)
    {
        ProfileContext.Current = profile;

        (await new OAuthGoogleStatusCommand().ExecuteAsync(null!, new EmptySettings())).Should().Be(0);

        _requests.Should().Equal($"GET /org/{org}/integrations/oauth/google");
    }

    [Fact]
    public async Task Configure_SavesToTheNamedProfileAndShowsItsCallbackUrl()
    {
        ProfileContext.Current = "staging";

        (await new OAuthGoogleConfigureCommand().ExecuteAsync(null!, new EmptySettings())).Should().Be(0);

        _requests.Should().Equal("GET /org/222/integrations/oauth/google", "PUT /org/222/integrations/oauth/google");
        _output.ToString().Should().Contain($"{_url}/org/222/auth/v1/google/callback");
    }

    [Fact]
    public async Task UnknownProfile_IsRefusedWithoutTouchingTheActiveProject()
    {
        ProfileContext.Current = "missing";

        (await new OAuthGoogleStatusCommand().ExecuteAsync(null!, new EmptySettings())).Should().Be(1);
        (await new OAuthGoogleConfigureCommand().ExecuteAsync(null!, new EmptySettings())).Should().Be(1);

        _requests.Should().BeEmpty();
        _output.ToString().Should().Contain("Profile 'missing' not found");
    }
}
