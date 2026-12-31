using System.Text.Json;
using System.Text.Json.Nodes;

namespace AnythinkCli.Models;

/// Where a step's own settings lead: a Switch's cases and the first step inside a Loop are step keys,
/// and the API refuses a key whose step doesn't exist yet.
public static class WorkflowStepSettings
{
    public static List<string> StepKeys(string? action, JsonElement? parameters) =>
        Leading(action, ToNode(parameters)).Select(l => l["step_key"]?.ToString()).OfType<string>().Where(k => k != "").ToList();

    public static JsonElement? WithoutStepKeys(string? action, JsonElement? parameters, params string[] except)
    {
        if (StepKeys(action, parameters).All(except.Contains)) return parameters;
        var node = ToNode(parameters);
        foreach (var leading in Leading(action, node).Where(l => !except.Contains(l["step_key"]?.ToString()))) leading.Remove("step_key");
        return JsonSerializer.SerializeToElement(node);
    }

    public static JsonElement WithWorkflowId(JsonElement parameters, int id)
    {
        var node = ToNode(parameters)!;
        node.Remove("workflow");
        node["workflow_id"] = id;
        return JsonSerializer.SerializeToElement(node);
    }

    private static JsonObject? ToNode(JsonElement? parameters) =>
        parameters is { ValueKind: JsonValueKind.Object } given ? JsonObject.Create(given) : null;

    private static IEnumerable<JsonObject> Leading(string? action, JsonObject? parameters) => action switch
    {
        "Loop" when parameters is not null => [parameters],
        "Switch" => (parameters?["cases"] as JsonArray)?.OfType<JsonObject>() ?? [],
        _ => [],
    };
}
