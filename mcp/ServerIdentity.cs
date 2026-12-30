using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AnythinkMcp;

public static class ServerIdentity
{
    public const string ProductionIcon = "https://mcp.anythink.cloud/icon.png";

    public static void Apply(McpServerOptions server, string iconUrl = ProductionIcon)
    {
        server.ServerInfo = new()
        {
            Name = "anythink",
            Title = "Anythink",
            Version = "1.0.0",
            Description = "Build and run Anythink backends: data models, records, users and roles, workflows, files and dashboards.",
            WebsiteUrl = "https://anythink.cloud",
            Icons = [new Icon { Source = iconUrl, MimeType = "image/png", Sizes = ["512x512"] }],
        };
        server.ServerInstructions =
            "Anythink is a backend platform. Each project holds entities (tables) and their records, users and roles, " +
            "workflows, files, charts and dashboards. Call projects_list to see the projects you can use, and pass a " +
            "project's id as 'project' when a tool asks for one. Tools act on live data as the signed-in user, whose role " +
            "decides what each call can do. Add filters and limits to list tools to keep results small.";
    }
}
