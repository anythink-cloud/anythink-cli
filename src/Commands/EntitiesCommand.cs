using Anythink.ProjectImporters.Models;
using AnythinkCli.Models;
using AnythinkCli.Output;
using Spectre.Console;
using Spectre.Console.Cli;
using System.ComponentModel;

namespace AnythinkCli.Commands;

// ── entities list ─────────────────────────────────────────────────────────────

public class EmptySettings : CommandSettings { }

[CommandGuide("Returns each entity (table) in the active project with its database table name, field count, and whether it is public or has row-level security (RLS) on. System entities are not included. To see one entity's settings and field definitions, use `entities_get`.")]
public class EntitiesListCommand : BaseCommand<EmptySettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EmptySettings settings)
    {
        try
        {
            var client = GetClient();
            List<Entity> entities = [];

            await AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots)
                .StartAsync("Fetching entities...", async _ =>
                {
                    entities = await client.GetEntitiesAsync();
                });

            if (entities.Count == 0)
            {
                Renderer.Info("No entities found.");
                return 0;
            }

            Renderer.Header($"Entities ({entities.Count})");

            var table = Renderer.BuildTable("Name", "Table", "Fields", "Public", "RLS", "System");
            foreach (var e in entities.OrderBy(x => x.Name))
            {
                Renderer.AddRow(table,
                    e.Name,
                    e.TableName,
                    (e.Fields?.Count ?? 0).ToString(),
                    e.IsPublic ? "yes" : "no",
                    e.EnableRls ? "yes" : "no",
                    e.IsSystem ? "yes" : "no"
                );
            }

            AnsiConsole.Write(table);
            AnsiConsole.MarkupLine("Run [bold #F97316]anythink fields list <entity>[/] to see the fields on an entity.");
            return 0;
        }
        catch (Exception ex)
        {
            HandleError(ex);
            return 1;
        }
    }
}

// ── entities get ─────────────────────────────────────────────────────────────

public class EntityGetSettings : CommandSettings
{
    [CommandArgument(0, "<NAME>")]
    [Description("Entity name")]
    public string Name { get; set; } = "";
}

[CommandGuide("Takes the entity name. Returns its table name, its public, RLS, lock-new-records and team-reads flags, its team field, and each field's id, name, database type, display type and required, unique and indexed flags. For one field's full definition, including relationship and select options, use `fields_get`.")]
public class EntitiesGetCommand : BaseCommand<EntityGetSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EntityGetSettings settings)
    {
        try
        {
            var client = GetClient();
            Entity? entity = null;

            await AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots)
                .StartAsync(Renderer.Status($"Fetching entity '{settings.Name}'..."), async _ =>
                {
                    entity = await client.GetEntityAsync(settings.Name);
                });

            if (entity == null) return 1;

            Renderer.Header($"Entity: {entity.Name}");
            Renderer.KeyValue("Table", entity.TableName);
            Renderer.KeyValue("Public", entity.IsPublic ? "yes" : "no");
            Renderer.KeyValue("RLS enabled", entity.EnableRls ? "yes" : "no");
            Renderer.KeyValue("System entity", entity.IsSystem ? "yes" : "no");
            Renderer.KeyValue("Lock new records", entity.LockNewRecords ? "yes" : "no");
            Renderer.KeyValue("Team reads", entity.AllowGroupScope ? "yes" : "no");
            Renderer.KeyValue("Team field", entity.GroupScopeField ?? "none");

            var fields = entity.Fields ?? [];
            if (fields.Count > 0)
            {
                AnsiConsole.WriteLine();
                Renderer.Header($"Fields ({fields.Count})");
                var table = Renderer.BuildTable("ID", "Name", "Type", "Display", "Required", "Unique", "Indexed");
                foreach (var f in fields.OrderBy(x => x.Name))
                {
                    Renderer.AddRow(table,
                        f.Id.ToString(),
                        f.Name,
                        f.DatabaseType,
                        f.DisplayType,
                        f.IsRequired ? "yes" : "no",
                        f.IsUnique ? "yes" : "no",
                        f.IsIndexed ? "yes" : "no"
                    );
                }
                AnsiConsole.Write(table);
            }

            return 0;
        }
        catch (Exception ex)
        {
            HandleError(ex);
            return 1;
        }
    }
}

// ── entities create ───────────────────────────────────────────────────────────

public class EntityCreateSettings : CommandSettings
{
    [CommandArgument(0, "<NAME>")]
    [Description("Entity name (e.g. 'customers', 'orders')")]
    public string Name { get; set; } = "";

    [CommandOption("--public")]
    [Description("Make entity publicly queryable (no auth required)")]
    public bool IsPublic { get; set; }

    [CommandOption("--rls")]
    [Description("Enable row-level security")]
    public bool EnableRls { get; set; }

    [CommandOption("--lock-records")]
    [Description("Prevent creation of new records via API")]
    public bool LockNewRecords { get; set; }

    [CommandOption("--junction")]
    [Description("Mark as a many-to-many junction table")]
    public bool IsJunction { get; set; }
}

[CommandGuide("Creates an empty entity, which is a new database table in the active project; add its columns afterwards with `fields_add`. Options make it public (queryable without signing in), turn on row-level security (RLS), block new records through the API, or mark it as a many-to-many junction table.")]
public class EntitiesCreateCommand : BaseCommand<EntityCreateSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EntityCreateSettings settings)
    {
        try
        {
            var client = GetClient();
            Entity? entity = null;

            await AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots)
                .StartAsync(Renderer.Status($"Creating entity '{settings.Name}'..."), async _ =>
                {
                    entity = await client.CreateEntityAsync(new CreateEntityRequest(
                        settings.Name,
                        settings.EnableRls,
                        settings.IsPublic,
                        settings.LockNewRecords,
                        settings.IsJunction
                    ));
                });

            Renderer.Success($"Entity [#F97316]{Markup.Escape(entity!.Name)}[/] created (id: {Markup.Escape(entity.Id!.ToString()!)}).");
            return 0;
        }
        catch (Exception ex)
        {
            HandleError(ex);
            return 1;
        }
    }
}

// ── entities update ───────────────────────────────────────────────────────────

public class EntityUpdateSettings : CommandSettings
{
    [CommandArgument(0, "<NAME>")]
    [Description("Entity name to update")]
    public string Name { get; set; } = "";

    [CommandOption("--public <BOOL>")]
    [Description("Set public access (true/false)")]
    public bool? IsPublic { get; set; }

    [CommandOption("--rls <BOOL>")]
    [Description("Enable/disable row-level security (true/false)")]
    public bool? EnableRls { get; set; }

    [CommandOption("--lock-records <BOOL>")]
    [Description("Enable/disable record locking (true/false)")]
    public bool? LockNewRecords { get; set; }

    [CommandOption("--team-reads <BOOL>")]
    [Description("Let members of a record owner's team read the record (true/false)")]
    public bool? AllowGroupScope { get; set; }

    [CommandOption("--team-field <NAME>")]
    [Description("Integer field holding the team's group id; a team read then only returns that team's records. Pass none to clear")]
    public string? GroupScopeField { get; set; }
}

[CommandGuide("Changes an entity's public, row-level security (RLS), lock-new-records, team-reads and team-field settings; any you leave out keep their current value. The team field must be an integer field holding the team's group id; `none` clears it. It cannot rename the entity or change its fields, so use `fields_update` for columns. Making an entity public lets anyone query its records without signing in.")]
public class EntitiesUpdateCommand : BaseCommand<EntityUpdateSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EntityUpdateSettings settings)
    {
        try
        {
            var client = GetClient();

            // Fetch current to fill defaults
            var current = await client.GetEntityAsync(settings.Name);

            var req = new UpdateEntityRequest(
                settings.EnableRls ?? current.EnableRls,
                settings.IsPublic ?? current.IsPublic,
                settings.LockNewRecords ?? current.LockNewRecords,
                settings.AllowGroupScope,
                string.Equals(settings.GroupScopeField, "none", StringComparison.OrdinalIgnoreCase) ? "" : settings.GroupScopeField
            );

            Entity? updated = null;
            await AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots)
                .StartAsync(Renderer.Status($"Updating entity '{settings.Name}'..."), async _ =>
                {
                    updated = await client.UpdateEntityAsync(settings.Name, req);
                });

            Renderer.Success($"Entity [#F97316]{Markup.Escape(updated!.Name)}[/] updated.");
            return 0;
        }
        catch (Exception ex)
        {
            HandleError(ex);
            return 1;
        }
    }
}

// ── entities delete ───────────────────────────────────────────────────────────

public class EntityDeleteSettings : CommandSettings
{
    [CommandArgument(0, "<NAME>")]
    [Description("Entity name to delete")]
    public string Name { get; set; } = "";

    [CommandOption("--yes")]
    [Description("Skip confirmation prompt")]
    public bool Yes { get; set; }
}

[CommandGuide("Drops the entity's table, removing all of its fields and every record in it for good. To remove one column, use `fields_delete`; to remove one record, use `data_delete`.")]
public class EntitiesDeleteCommand : BaseCommand<EntityDeleteSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, EntityDeleteSettings settings)
    {
        if (!settings.Yes)
        {
            var confirm = AnsiConsole.Confirm(
                $"[yellow]Delete entity[/] [bold red]{Markup.Escape(settings.Name)}[/][yellow]? This will drop all data.[/]",
                defaultValue: false);
            if (!confirm)
            {
                Renderer.Info("Cancelled.");
                return 0;
            }
        }

        try
        {
            var client = GetClient();

            await AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots)
                .StartAsync(Renderer.Status($"Deleting entity '{settings.Name}'..."), async _ =>
                {
                    await client.DeleteEntityAsync(settings.Name);
                });

            Renderer.Success($"Entity [#F97316]{Markup.Escape(settings.Name)}[/] deleted.");
            return 0;
        }
        catch (Exception ex)
        {
            HandleError(ex);
            return 1;
        }
    }
}
