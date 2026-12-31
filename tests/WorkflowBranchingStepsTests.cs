using System.Text.Json;
using System.Text.Json.Nodes;
using Anythink.ProjectImporters.Models;
using AnythinkCli.Client;
using AnythinkCli.Commands;
using AnythinkCli.Models;
using FluentAssertions;
using RichardSzalay.MockHttp;
using Spectre.Console.Cli;

namespace AnythinkCli.Tests;

[Collection("ConsoleOutput")]
public class WorkflowBranchingStepsTests : IDisposable
{
    private const string Org = "/org/99999";
    private const string Steps = $"{Org}/workflows/9/steps";
    private const string Definition = """
        {"id":9,"name":"Send reminders","enabled":false,"triggers":[{"type":"Manual","enabled":true,"config":{"manual_entities":["orders"]}}],"steps":[
          {"id":1,"key":"each","name":"each","action":"Loop","enabled":true,"is_start_step":true,"on_success_step_id":3,"parameters":{"items":"{{ $anythink.steps.x.data }}","item_name":"order","step_key":"plan"}},
          {"id":2,"key":"plan","name":"plan","action":"Switch","enabled":true,"parameters":{"value":"{{ $anythink.steps.order.plan }}","cases":[{"value":"gold","step_key":"thank"},{"value":"silver"}]}},
          {"id":3,"key":"tell","name":"tell","action":"RunWorkflow","enabled":true,"parameters":{"workflow_id":6,"payload":"{}"}},
          {"id":4,"key":"thank","name":"thank","action":"RunScript","enabled":false,"parameters":{"script":"return {}"}}]}
        """;

    private readonly string _dir = Directory.CreateTempSubdirectory().FullName;
    private readonly StubHttpHandler _api = new();

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static Workflow Named(int id, string name, List<WorkflowStep>? steps = null) => new(id, name, null, null, true, steps);
    private static JsonNode Body(RecordedRequest request) => JsonNode.Parse(request.Body)!;

    private Task<(int Code, string Output)> Run(params string[] args)
    {
        var app = new CommandApp();
        app.Configure(CliApp.Configure);
        var mock = new MockHttpMessageHandler();
        mock.Fallback.Respond(_api);
        return CommandRunner.RunAsync(mock, () => app.RunAsync(args));
    }

    private async Task<(int Code, string Output)> SeedExported(string workflowsHere)
    {
        var path = Path.Combine(_dir, "workflow.json");
        File.WriteAllText(path, WorkflowsExportCommand.TransformExport(Definition, [Named(6, "Tell the team")]));
        _api.On(HttpMethod.Get, $"{Org}/workflows", workflowsHere)
            .On(HttpMethod.Post, $"{Org}/workflows", """{"id":9,"name":"Send reminders","enabled":false,"steps":[]}""")
            .On(HttpMethod.Get, $"{Org}/workflows/9", Definition)
            .On(HttpMethod.Post, Steps, """{"id":1,"key":"k","name":"n"}""");
        _api.On(HttpMethod.Put, $"{Steps}/1", """{"id":1,"key":"k","name":"n"}""");
        return await Run("workflows", "seed", path);
    }

    [Fact]
    public void Export_NamesTheWorkflowAStepRuns_InsteadOfItsId()
    {
        var steps = JsonNode.Parse(WorkflowsExportCommand.TransformExport(Definition, [Named(6, "Tell the team")]))!["steps"]!.AsArray();

        steps[2]!["parameters"]!.ToJsonString().Should().Be("""{"workflow":"Tell the team","payload":"{}"}""");
        steps[0]!["parameters"]!["step_key"]!.GetValue<string>().Should().Be("plan");
    }

    [Fact]
    public async Task Seed_AddsEveryStepBeforeLinkingLoopsAndCases_AndFindsTheWorkflowByName()
    {
        var (code, output) = await SeedExported("""[{"id":70,"name":"Tell the team","enabled":true}]""");

        code.Should().Be(0, output);
        var added = _api.Matching(HttpMethod.Post, "/steps").Select(Body).ToList();
        added[0]["parameters"]!["step_key"].Should().BeNull();
        added[1]["parameters"]!["cases"]!.ToJsonString().Should().Be("""[{"value":"gold"},{"value":"silver"}]""");
        added[2]["parameters"]!.ToJsonString().Should().Be("""{"payload":"{}","workflow_id":70}""");
        added[3]["enabled"]!.GetValue<bool>().Should().BeFalse();
        var linked = _api.Matching(HttpMethod.Put, "/steps").Select(Body).ToList();
        linked[0]["parameters"]!["step_key"]!.GetValue<string>().Should().Be("plan");
        linked[1]["parameters"]!["cases"]![0]!["step_key"]!.GetValue<string>().Should().Be("thank");
    }

    [Fact]
    public async Task Seed_WhenTheWorkflowAStepRunsIsMissing_SaysSo_AndCreatesNothing()
    {
        var (code, output) = await SeedExported("[]");

        code.Should().Be(1);
        output.Should().Contain("Tell the team");
        _api.Writes.Should().BeEmpty();
    }

    [Fact]
    public async Task Seed_CaseLeadingToAStepThatIsNotThere_FailsNamingBoth()
    {
        var path = Path.Combine(_dir, "workflow.json");
        File.WriteAllText(path, """{"name":"w","options":{"manual_entities":["a"]},"steps":[{"key":"pick","action":"Switch","parameters":{"value":"x","cases":[{"value":"a","step_key":"gone"}]}}]}""");
        _api.On(HttpMethod.Post, $"{Org}/workflows", """{"id":9,"name":"w","enabled":false,"steps":[]}""").On(HttpMethod.Post, Steps, """{"id":1,"key":"pick","name":"pick"}""");

        var (code, output) = await Run("workflows", "seed", path);

        code.Should().Be(1);
        output.Should().Contain("'pick'").And.Contain("'gone'");
    }

    [Fact]
    public async Task Migrate_LinksLoopsAndCasesAfterEveryStepExists_AndRunsTheCopiedWorkflow()
    {
        var source = JsonSerializer.Deserialize<Workflow>(Definition)!;
        _api.On(HttpMethod.Post, Steps, """{"id":1,"key":"k","name":"n"}""").On(HttpMethod.Put, $"{Steps}/1", """{"id":1,"key":"k","name":"n"}""");
        var errors = new List<string>();

        await MigrateCommand.CopyWorkflowStepsAsync(Client(), 9, source, errors, new() { [6] = 70 });

        errors.Should().BeEmpty();
        var added = _api.Matching(HttpMethod.Post, "/steps").Select(Body).ToList();
        added[0]["parameters"]!["step_key"].Should().BeNull();
        added.Single(s => s["key"]!.GetValue<string>() == "tell")["parameters"]!["workflow_id"]!.GetValue<int>().Should().Be(70);
        var linked = _api.Matching(HttpMethod.Put, "/steps").Select(Body).ToList();
        linked.Should().HaveCount(2);
        linked[0]["parameters"]!["step_key"]!.GetValue<string>().Should().Be("plan");
    }

    [Fact]
    public async Task Migrate_WhenOneCasesStepCannotBeCopied_KeepsTheOtherLinks()
    {
        var source = JsonSerializer.Deserialize<Workflow>(Definition.Replace("""{"value":"silver"}""", """{"value":"silver","step_key":"tell"}"""))!;
        _api.On(HttpMethod.Post, Steps, """{"id":1,"key":"k","name":"n"}""").On(HttpMethod.Put, $"{Steps}/1", """{"id":1,"key":"k","name":"n"}""");

        await MigrateCommand.CopyWorkflowStepsAsync(Client(), 9, source, [], []);

        _api.Matching(HttpMethod.Put, "/steps").Select(Body).Last()["parameters"]!["cases"]!.ToJsonString()
            .Should().Be("""[{"value":"gold","step_key":"thank"},{"value":"silver"}]""");
    }

    [Fact]
    public async Task Seed_AWorkflowThatRunsItself_RunsTheNewOne()
    {
        var path = Path.Combine(_dir, "workflow.json");
        File.WriteAllText(path, """{"name":"w","options":{"manual_entities":["a"]},"steps":[{"key":"again","action":"RunWorkflow","is_start_step":true,"parameters":{"workflow":"w"}}]}""");
        _api.On(HttpMethod.Post, $"{Org}/workflows", """{"id":9,"name":"w","enabled":false,"steps":[]}""").On(HttpMethod.Post, Steps, """{"id":1,"key":"again","name":"again"}""");

        var (code, output) = await Run("workflows", "seed", path);

        code.Should().Be(0, output);
        Body(_api.Matching(HttpMethod.Post, "/steps").Single())["parameters"]!.ToJsonString().Should().Be("""{"workflow_id":9}""");
    }

    [Fact]
    public void Migrate_KnowsWhereEachWorkflowWent_WhetherItWasCopiedNowOrAlreadyThere()
    {
        var (copied, already, skipped) = (Named(1, "New"), Named(2, "Tell the team"), Named(3, "Broken"));

        MigrateCommand.WorkflowIds([(50, copied)], [copied, already, skipped], [Named(60, "tell the team")])
            .Should().BeEquivalentTo(new Dictionary<int, int> { [1] = 50, [2] = 60 });
    }

    [Fact]
    public async Task Export_OfAWorkflowThatRunsAnother_LooksItsNameUp()
    {
        _api.On(HttpMethod.Get, $"{Org}/workflows/9", Definition).On(HttpMethod.Get, $"{Org}/workflows", """[{"id":6,"name":"Tell the team","enabled":true}]""");

        var (code, output) = await Run("workflows", "export", "9");

        code.Should().Be(0, output);
        output.Should().Contain("\"workflow\": \"Tell the team\"");
    }

    [Theory]
    [InlineData(2, "first step inside")]
    [InlineData(4, "case")]
    [InlineData(3, "on_success")]
    public async Task StepDelete_ListsTheLoopSwitchOrStepThatLeadsToIt(int id, string via)
    {
        _api.On(HttpMethod.Get, $"{Org}/workflows/9", Definition);

        var (_, output) = await Run("workflows", "step-delete", "9", $"{id}");

        output.Should().Contain($"— {via}");
        _api.Writes.Should().BeEmpty();
    }

    [Fact]
    public async Task Migrate_NeverPointsAStepAtTheWrongWorkflow()
    {
        var source = JsonSerializer.Deserialize<Workflow>(Definition)!;
        _api.On(HttpMethod.Post, Steps, """{"id":1,"key":"k","name":"n"}""").On(HttpMethod.Put, $"{Steps}/1", """{"id":1,"key":"k","name":"n"}""");
        var errors = new List<string>();

        await MigrateCommand.CopyWorkflowStepsAsync(Client(), 9, source, errors, []);

        errors.Should().ContainSingle().Which.Should().Contain("'tell'");
        _api.Matching(HttpMethod.Post, "/steps").Should().HaveCount(3);
    }

    [Theory]
    [InlineData(true, "step-add", "9", "k")]
    [InlineData(false, "step-add", "9", "k", "--enabled=false")]
    [InlineData(true, "file-handler-add", "9", "k", "--entity", "a", "--record-id", "1", "--field", "f", "--source-url", "https://example.com/a.png")]
    [InlineData(false, "file-handler-add", "9", "k", "--entity", "a", "--record-id", "1", "--field", "f", "--source-url", "https://example.com/a.png", "--enabled=false")]
    [InlineData(true, "integration-add", "9", "k", "--provider", "slack", "--operation", "send")]
    [InlineData(false, "integration-add", "9", "k", "--provider", "slack", "--operation", "send", "--enabled=false")]
    public async Task ANewStep_IsOn_UnlessAskedToBeOff(bool on, params string[] args)
    {
        _api.On(HttpMethod.Post, Steps, """{"id":1,"key":"k","name":"n"}""");

        var (code, output) = await Run(["workflows", .. args]);

        code.Should().Be(0, output);
        Body(_api.Writes.Single())["enabled"]!.GetValue<bool>().Should().Be(on);
    }

    [Fact]
    public async Task StepUpdate_TurnsAStepOff_AndKeepsTheRest()
    {
        _api.On(HttpMethod.Get, $"{Org}/workflows/9", Definition).On(HttpMethod.Put, $"{Steps}/1", """{"id":1,"key":"each","name":"each"}""");

        var (code, output) = await Run("workflows", "step-update", "9", "1", "--enabled=false");

        code.Should().Be(0, output);
        var sent = Body(_api.Writes.Single());
        sent["enabled"]!.GetValue<bool>().Should().BeFalse();
        sent["parameters"]!["step_key"]!.GetValue<string>().Should().Be("plan");
        sent["on_success_step_id"]!.GetValue<int>().Should().Be(3);
    }

    private AnythinkClient Client() => new("99999", "https://api.example.com", new HttpClient(_api));
}
