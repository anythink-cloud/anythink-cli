using AnythinkCli.Commands;
using Spectre.Console.Cli;

namespace AnythinkCli;

public static class CliApp
{
    public static void Configure(IConfigurator config)
    {
        config.SetApplicationName("anythink");
        config.SetApplicationVersion("1.0.0");

        config.AddExample("signup");
        config.AddExample("login");
        config.AddExample("accounts create --name \"My Company\"");
        config.AddExample("projects create \"My App\" --region lon1");
        config.AddExample("projects use my-app");
        config.AddExample("migrate --from project-staging --to project-prod");
        config.AddExample("import directus --url https://cms.example.com --token <token> --dry-run");
        config.AddExample("entities list");
        config.AddExample("fields add products price --type float --required");
        config.AddExample("workflows trigger 76");
        config.AddExample("docs", "--json");
        config.AddExample("oauth", "google", "configure");

        // ── New user / onboarding ─────────────────────────────────────────────────

        config.AddCommand<SignupCommand>("signup")
            .WithDescription("Create a new Anythink account")
            .WithExample("signup")
            .WithExample("signup", "--email", "you@example.com");

        // ── Auth ──────────────────────────────────────────────────────────────────

        config.AddCommand<PlatformLoginCommand>("login")
            .WithDescription("Log in to the Anythink platform (billing + project management)")
            .WithExample("login")
            .WithExample("login", "--email", "you@example.com");

        config.AddCommand<LogoutCommand>("logout")
            .WithDescription("Remove saved credentials for a project profile");

        // ── Config ────────────────────────────────────────────────────────────────

        config.AddBranch("config", cfg =>
        {
            cfg.SetDescription("View and manage CLI configuration");

            cfg.AddCommand<ConfigShowCommand>("show")
                .WithDescription("List all configured profiles and platform settings");

            cfg.AddCommand<ConfigUseCommand>("use")
                .WithDescription("Set the active project profile")
                .WithExample("config", "use", "my-project");

            cfg.AddCommand<ConfigRemoveCommand>("remove")
                .WithDescription("Remove a project profile");

            cfg.AddCommand<ConfigResetCommand>("reset")
                .WithDescription("Reset CLI configuration to default settings");
        });

        // ── Plans ─────────────────────────────────────────────────────────────────

        config.AddCommand<PlansListCommand>("plans")
            .WithDescription("List available Anythink plans")
            .WithExample("plans")
            .WithExample("plans", "--json");

        // ── Accounts (billing) ────────────────────────────────────────────────────

        config.AddBranch("accounts", acc =>
        {
            acc.SetDescription("Manage billing accounts");

            acc.AddCommand<AccountsListCommand>("list")
                .WithDescription("List your billing accounts");

            acc.AddCommand<AccountsCreateCommand>("create")
                .WithDescription("Create a new billing account")
                .WithExample("accounts", "create", "--name", "Acme Ltd", "--email", "billing@acme.com");

            acc.AddCommand<AccountsUseCommand>("use")
                .WithDescription("Set the active billing account")
                .WithExample("accounts", "use", "a1b2c3d4");

            acc.AddBranch("directories", dir =>
            {
                dir.SetDescription("Microsoft Entra ID directories whose staff can sign in and join the account");

                dir.AddCommand<AccountsDirectoriesListCommand>("list")
                    .WithDescription("List connected Microsoft directories");

                dir.AddCommand<AccountsDirectoriesAddCommand>("add")
                    .WithDescription("Start an administrator's approval at Microsoft to connect a directory")
                    .WithExample("accounts", "directories", "add", "--default-level", "viewer");

                dir.AddCommand<AccountsDirectoriesRemoveCommand>("remove")
                    .WithDescription("Disconnect a Microsoft directory");
            });
        });

        // ── Projects ──────────────────────────────────────────────────────────────

        config.AddBranch("projects", proj =>
        {
            proj.SetDescription("Create and manage Anythink projects");

            proj.AddCommand<ProjectsListCommand>("list")
                .WithDescription("List projects in the active billing account");

            proj.AddCommand<ProjectsCreateCommand>("create")
                .WithDescription("Create a new project")
                .WithExample("projects", "create", "\"My App\"", "--region", "lon1")
                .WithExample("projects", "create", "\"My App\"", "--plan", "<plan-id>", "--region", "lon1");

            proj.AddCommand<ProjectsUseCommand>("use")
                .WithDescription("Connect to a project (saves it as the active profile)")
                .WithExample("projects", "use", "a1b2c3d4");

            proj.AddCommand<ProjectsDeleteCommand>("delete")
                .WithDescription("Delete a project")
                .WithExample("projects", "delete", "a1b2c3d4", "--yes");
        });

        // ── Schema migration ──────────────────────────────────────────────────────

        config.AddCommand<MigrateCommand>("migrate")
            .WithDescription("Copy entities + fields from one project profile to another")
            .WithExample("migrate", "--from", "project-staging", "--to", "project-prod")
            .WithExample("migrate", "--from", "project-staging", "--to", "project-prod", "--dry-run");

        // ── Import from other platforms ───────────────────────────────────────────

        config.AddBranch("import", import =>
        {
            import.SetDescription("Import schema and data from another platform into the active Anythink project");

            import.AddCommand<ImportDirectusCommand>("directus")
                .WithDescription("Import collections, fields, flows, and data from a Directus instance. Writes into the active project: run with --dry-run first and add --yes only once the user has approved the plan")
                .WithExample("import", "directus", "--url", "https://cms.myapp.com", "--token", "<token>", "--dry-run")
                .WithExample("import", "directus", "--url", "https://cms.myapp.com", "--token", "<token>", "--plan", "import-plan.json")
                .WithExample("import", "directus", "--url", "https://cms.myapp.com", "--token", "<token>", "--include-flows")
                .WithExample("import", "directus", "--url", "https://cms.myapp.com", "--token", "<token>", "--include-data");
        });

        // ── Entities ──────────────────────────────────────────────────────────────

        config.AddBranch("entities", entities =>
        {
            entities.SetDescription("Manage entities (database tables) in the active project");

            entities.AddCommand<EntitiesListCommand>("list")
                .WithDescription("List all entities");

            entities.AddCommand<EntitiesGetCommand>("get")
                .WithDescription("Get entity details and fields")
                .WithExample("entities", "get", "customers");

            entities.AddCommand<EntitiesCreateCommand>("create")
                .WithDescription("Create a new entity")
                .WithExample("entities", "create", "orders", "--rls");

            entities.AddCommand<EntitiesUpdateCommand>("update")
                .WithDescription("Update entity settings");

            entities.AddCommand<EntitiesDeleteCommand>("delete")
                .WithDescription("Delete an entity and all its data")
                .WithExample("entities", "delete", "temp_data", "--yes");
        });

        // ── Email ─────────────────────────────────────────────────────────────────

        config.AddBranch("email", email =>
        {
            email.SetDescription("Manage email templates and the per-project shell wrapper");

            email.AddBranch("templates", templates =>
            {
                templates.SetDescription("Inspect and edit email templates");

                templates.AddCommand<EmailTemplatesListCommand>("list")
                    .WithDescription("List all email templates for this project");

                templates.AddCommand<EmailTemplateShowCommand>("show")
                    .WithDescription("Show a template's subject + content, or the rendered HTML with --rendered")
                    .WithExample("email", "templates", "show", "confirmation")
                    .WithExample("email", "templates", "show", "confirmation", "--rendered");

                templates.AddCommand<EmailTemplateUpdateCommand>("update")
                    .WithDescription("Update a template's subject and/or content")
                    .WithExample("email", "templates", "update", "confirmation", "--content", "./new.html")
                    .WithExample("email", "templates", "update", "confirmation", "--subject", "Welcome aboard");
            });

            email.AddCommand<EmailPreviewRawCommand>("preview")
                .WithDescription("Render uncommitted subject + content + optional wrapper, print HTML")
                .WithExample("email", "preview", "--subject", "Hi", "--content", "./body.html")
                .WithExample("email", "preview", "--content-text", "<p>Hello</p>");

            email.AddBranch("shell", shell =>
            {
                shell.SetDescription("Manage the per-project HTML shell that wraps every email's body");

                shell.AddCommand<EmailShellShowCommand>("show")
                    .WithDescription("Show the current shell HTML (custom or platform default)");

                shell.AddCommand<EmailShellUpdateCommand>("update")
                    .WithDescription("Save new shell HTML, or pass --reset to revert to the platform default")
                    .WithExample("email", "shell", "update", "--html", "./shell.html")
                    .WithExample("email", "shell", "update", "--reset");
            });
        });

        // ── Fields ────────────────────────────────────────────────────────────────

        config.AddBranch("fields", fields =>
        {
            fields.SetDescription("Manage fields on an entity");

            fields.AddCommand<FieldsListCommand>("list")
                .WithDescription("List fields on an entity")
                .WithExample("fields", "list", "customers");

            fields.AddCommand<FieldsGetCommand>("get")
                .WithDescription("Get the full definition of one field (including relationship config)")
                .WithExample("fields", "get", "artists", "members");

            fields.AddCommand<FieldsAddCommand>("add")
                .WithDescription("Add a field to an entity")
                .WithExample("fields", "add", "customers", "email", "--type", "varchar", "--unique", "--required");

            fields.AddCommand<FieldsUpdateCommand>("update")
                .WithDescription("Update properties of an existing field")
                .WithExample("fields", "update", "doc_page", "status", "--public", "--searchable")
                .WithExample("fields", "update", "products", "description", "--display", "rich-text");

            fields.AddCommand<FieldsDeleteCommand>("delete")
                .WithDescription("Delete a field from an entity")
                .WithExample("fields", "delete", "customers", "1234", "--yes");
        });

        // ── Workflows ─────────────────────────────────────────────────────────────

        config.AddBranch("workflows", wf =>
        {
            wf.SetDescription("Manage automation workflows");

            wf.AddCommand<WorkflowsListCommand>("list")
                .WithDescription("List all workflows");

            wf.AddCommand<WorkflowsGetCommand>("get")
                .WithDescription("Get workflow details and steps")
                .WithExample("workflows", "get", "76");

            wf.AddCommand<WorkflowsJobsCommand>("jobs")
                .WithDescription("View job history for a workflow")
                .WithExample("workflows", "jobs", "31");

            wf.AddCommand<WorkflowsStepGetCommand>("step-get")
                .WithDescription("View step details including parameters")
                .WithExample("workflows", "step-get", "31", "8");

            wf.AddCommand<WorkflowsStepAddCommand>("step-add")
                .WithDescription("Add a step to a workflow")
                .WithExample("workflows", "step-add", "31", "parse_response", "--action", "RunScript", "--params", "{\"script\":\"return {}\"}");

            wf.AddCommand<WorkflowsStepUpdateCommand>("step-update")
                .WithDescription("Update step parameters and properties")
                .WithExample("workflows", "step-update", "31", "8", "--params", "{\"entity\":\"mental_edge_answers\"}");

            wf.AddCommand<WorkflowsCreateCommand>("create")
                .WithDescription("Create a new workflow")
                .WithExample("workflows", "create", "daily-sync", "--trigger", "Timed", "--cron", "0 6 * * *");

            wf.AddCommand<WorkflowsUpdateCommand>("update")
                .WithDescription("Update a workflow's name or description")
                .WithExample("workflows", "update", "31", "--name", "Generate Mental Edge Report");

            wf.AddCommand<WorkflowsEnableCommand>("enable")
                .WithDescription("Enable a workflow");

            wf.AddCommand<WorkflowsDisableCommand>("disable")
                .WithDescription("Disable a workflow");

            wf.AddCommand<WorkflowsTriggerCommand>("trigger")
                .WithDescription("Manually trigger a workflow")
                .WithExample("workflows", "trigger", "76");

            wf.AddCommand<WorkflowsDeleteCommand>("delete")
                .WithDescription("Delete a workflow");

            wf.AddCommand<WorkflowsStepLinkCommand>("step-link")
                .WithDescription("Link workflow steps together (set on-success/on-failure)")
                .WithExample("workflows", "step-link", "31", "8", "--on-success", "9");

            wf.AddCommand<WorkflowsStepDeleteCommand>("step-delete")
                .WithDescription("Delete a step from a workflow (warns if other steps link to it)")
                .WithExample("workflows", "step-delete", "31", "8", "--yes");

            wf.AddCommand<WorkflowsSeedCommand>("seed")
                .WithDescription("Create a workflow and its steps from a JSON file")
                .WithExample("workflows", "seed", "workflow.json",
                    "--var", "connection_id=abc-123");

            wf.AddCommand<WorkflowsExportCommand>("export")
                .WithDescription("Export an existing workflow to JSON (round-trippable with seed)")
                .WithExample("workflows", "export", "31", "--output", "workflow.json");

            wf.AddCommand<WorkflowsFileHandlerAddCommand>("file-handler-add")
                .WithDescription("Add a FileHandler step with named flags (no hand-written params JSON)")
                .WithExample("workflows", "file-handler-add", "31", "fetch_photo",
                    "--operation", "fetch_and_link",
                    "--source-url", "{{ $anythink.steps.fetch_detail.data.images[0].uri }}",
                    "--entity", "artists",
                    "--record-id", "{{ $anythink.trigger.id }}",
                    "--field", "primary_image",
                    "--is-public",
                    "--enabled");

            wf.AddCommand<WorkflowsFileHandlerExampleCommand>("file-handler-example")
                .WithDescription("Print a copy-paste-ready FileHandler params JSON");

            wf.AddCommand<WorkflowsIntegrationAddCommand>("integration-add")
                .WithDescription("Add an Integration step (Claude, OpenAI, Slack…) with named flags (no hand-written params JSON)")
                .WithExample("workflows", "integration-add", "154", "analyze_ai",
                    "--provider", "claude",
                    "--operation", "generate-text",
                    "--credential-source", "system",
                    "--model", "claude-sonnet-4-5-20250929",
                    "--input", "system_prompt={{ $anythink.steps.guard.data[0].system_prompt }}",
                    "--input", "prompt={{ $anythink.steps.guard.data[0].prompt }}",
                    "--on-success", "381",
                    "--enabled");
        });

        // ── Data ──────────────────────────────────────────────────────────────────

        config.AddBranch("data", data =>
        {
            data.SetDescription("CRUD operations on entity records");

            data.AddCommand<DataListCommand>("list")
                .WithDescription("List records in an entity")
                .WithExample("data", "list", "blog_posts", "--limit", "10");

            data.AddCommand<DataGetCommand>("get")
                .WithDescription("Get a single record by ID")
                .WithExample("data", "get", "blog_posts", "42");

            data.AddCommand<DataCreateCommand>("create")
                .WithDescription("Create a new record")
                .WithExample("data", "create", "blog_posts", "--data", "{\"title\":\"Hello World\"}");

            data.AddCommand<DataUpdateCommand>("update")
                .WithDescription("Update a record")
                .WithExample("data", "update", "blog_posts", "42", "--data", "{\"status\":\"approved\"}");

            data.AddCommand<DataDeleteCommand>("delete")
                .WithDescription("Delete a record")
                .WithExample("data", "delete", "blog_posts", "42", "--yes");

            data.AddCommand<DataExportCommand>("export")
                .WithDescription("Export records to a CSV, JSON or JSONL file (streamed page by page)")
                .WithExample("data", "export", "customers", "customers.csv")
                .WithExample("data", "export", "orders", "orders.jsonl", "--filter", "status=paid", "--fields", "id,total")
                .WithExample("data", "export", "customers", "-", "--format", "json");

            data.AddCommand<DataImportCommand>("import")
                .WithDescription("Create records from a CSV, JSON array or JSONL file. Always run with --dry-run first and only add --yes after the dry run is approved.")
                .WithExample("data", "import", "customers", "customers.csv", "--dry-run")
                .WithExample("data", "import", "customers", "customers.csv", "--yes", "--errors", "rejected.csv");

            data.AddCommand<DataRlsCommand>("rls")
                .WithDescription("View or set RLS (row-level security) user access on a record")
                .WithExample("data", "rls", "completed_workouts", "3")
                .WithExample("data", "rls", "completed_workouts", "3", "--user", "72");
        });

        // ── Users ─────────────────────────────────────────────────────────────────

        // ── Search ────────────────────────────────────────────────────────────────

        config.AddBranch("search", search =>
        {
            search.SetDescription("Full-text search and index management");

            search.AddCommand<SearchQueryCommand>("query")
                .WithDescription("Run a search query")
                .WithExample("search", "query", "anythink")
                .WithExample("search", "query", "*", "--entities", "posts,users", "--filter", "status=published")
                .WithExample("search", "query", "*", "--public", "--limit", "5");

            search.AddCommand<SearchSimilarCommand>("similar")
                .WithDescription("Find documents similar to a given record (vector search)")
                .WithExample("search", "similar", "posts", "42");

            search.AddCommand<SearchRehydrateCommand>("rehydrate")
                .WithDescription("Rehydrate the search index. Omit ENTITY to rehydrate everything (admin only).")
                .WithExample("search", "rehydrate", "posts")
                .WithExample("search", "rehydrate", "--yes");

            search.AddCommand<SearchPurgeCommand>("purge")
                .WithDescription("Purge the search index. Omit ENTITY to purge everything (admin only).")
                .WithExample("search", "purge", "posts", "--yes");

            search.AddCommand<SearchAuditCommand>("audit")
                .WithDescription("Compare configured public-searchable fields vs what public search actually returns. Flags any data leaks.")
                .WithExample("search", "audit", "posts")
                .WithExample("search", "audit", "users", "--sample", "10");
        });

        config.AddBranch("users", users =>
        {
            users.SetDescription("Manage users in the active project");

            users.AddCommand<UsersListCommand>("list")
                .WithDescription("List all users");

            users.AddCommand<UsersMeCommand>("me")
                .WithDescription("Show the currently authenticated user");

            users.AddCommand<UsersGetCommand>("get")
                .WithDescription("Get a user by ID")
                .WithExample("users", "get", "42");

            users.AddCommand<UsersInviteCommand>("invite")
                .WithDescription("Create a user and send an invitation email")
                .WithExample("users", "invite", "alice@example.com", "Alice", "Smith")
                .WithExample("users", "invite", "alice@example.com", "Alice", "Smith", "--role-id", "3");

            users.AddCommand<UsersResendInviteCommand>("resend-invite")
                .WithDescription("Send an existing user a fresh invitation email (replaces earlier links)")
                .WithExample("users", "resend-invite", "42");

            users.AddCommand<UsersDeleteCommand>("delete")
                .WithDescription("Delete a user by ID")
                .WithExample("users", "delete", "42", "--yes");
        });

        // ── Files ─────────────────────────────────────────────────────────────────

        config.AddBranch("files", files =>
        {
            files.SetDescription("Manage uploaded files in the active project");

            files.AddCommand<FilesListCommand>("list")
                .WithDescription("List uploaded files")
                .WithExample("files", "list", "--page", "1", "--limit", "50");

            files.AddCommand<FilesGetCommand>("get")
                .WithDescription("Get file metadata by ID")
                .WithExample("files", "get", "12");

            files.AddCommand<FilesUploadCommand>("upload")
                .WithDescription("Upload a file")
                .WithExample("files", "upload", "logo.png")
                .WithExample("files", "upload", "logo.png", "--public");

            files.AddCommand<FilesDeleteCommand>("delete")
                .WithDescription("Delete a file by ID")
                .WithExample("files", "delete", "12", "--yes");
        });

        // ── Roles ─────────────────────────────────────────────────────────────────

        config.AddBranch("roles", roles =>
        {
            roles.SetDescription("Manage roles in the active project");

            roles.AddCommand<RolesListCommand>("list")
                .WithDescription("List all roles");

            roles.AddCommand<RolesCreateCommand>("create")
                .WithDescription("Create a new role")
                .WithExample("roles", "create", "editor", "--description", "Can edit content");

            roles.AddCommand<RolesUpdateCommand>("update")
                .WithDescription("Change a role's name, description or API access")
                .WithExample("roles", "update", "5", "--api-access", "true");

            roles.AddCommand<RolesDeleteCommand>("delete")
                .WithDescription("Delete a role by ID")
                .WithExample("roles", "delete", "5", "--yes");

            roles.AddBranch("permissions", perms =>
            {
                perms.SetDescription("Manage role permissions");

                perms.AddCommand<RolesPermissionsListCommand>("list")
                    .WithDescription("List entity permissions for a role")
                    .WithExample("roles", "permissions", "list", "239");

                perms.AddCommand<RolesPermissionsAddCommand>("add")
                    .WithDescription("Add entity permissions to a role")
                    .WithExample("roles", "permissions", "add", "239", "badges", "--actions", "read,create");

                perms.AddCommand<RolesPermissionsRemoveCommand>("remove")
                    .WithDescription("Remove entity permissions from a role")
                    .WithExample("roles", "permissions", "remove", "239", "badges", "--actions", "create", "--yes");
            });
        });

        // ── Groups (teams) ────────────────────────────────────────────────────────

        config.AddBranch("groups", groups =>
        {
            groups.SetDescription("Manage groups (teams): members, email invites, join codes and join requests");

            groups.AddCommand<GroupsListCommand>("list").WithDescription("List all groups in the project");
            groups.AddCommand<GroupsGetCommand>("get").WithDescription("Get a group by ID").WithExample("groups", "get", "12");
            groups.AddCommand<GroupsMineCommand>("mine").WithDescription("List the groups you belong to and your role in each");
            groups.AddCommand<GroupsCreateCommand>("create").WithDescription("Create a group")
                .WithExample("groups", "create", "Under 16s", "--description", "Saturday squad");
            groups.AddCommand<GroupsUpdateCommand>("update").WithDescription("Rename a group or change its description")
                .WithExample("groups", "update", "12", "--name", "Under 17s");
            groups.AddCommand<GroupsDeleteCommand>("delete").WithDescription("Delete a group").WithExample("groups", "delete", "12", "--yes");
            groups.AddCommand<GroupsInviteCommand>("invite").WithDescription("Email someone an invite to join a group")
                .WithExample("groups", "invite", "12", "sam@example.com", "4");
            groups.AddCommand<GroupsCodeCommand>("code").WithDescription("Create a join code for a group (replaces its previous code)")
                .WithExample("groups", "code", "12", "4");
            groups.AddCommand<GroupsJoinCommand>("join").WithDescription("Join a group with a code").WithExample("groups", "join", "K7QX2MPA4N");
            groups.AddCommand<GroupsAcceptCommand>("accept").WithDescription("Accept an emailed group invite by its token")
                .WithExample("groups", "accept", "9F2C...");
            groups.AddCommand<GroupsPreviewCommand>("preview").WithDescription("Show what an emailed group invite is for, by its token")
                .WithExample("groups", "preview", "9F2C...");

            groups.AddBranch("members", members =>
            {
                members.SetDescription("Manage a group's members");

                members.AddCommand<GroupsMembersListCommand>("list").WithDescription("List a group's members").WithExample("groups", "members", "list", "12");
                members.AddCommand<GroupsMembersAddCommand>("add").WithDescription("Add a project user to a group at once (project-wide access only)")
                    .WithExample("groups", "members", "add", "12", "42", "4");
                members.AddCommand<GroupsMembersUpdateCommand>("update").WithDescription("Change a member's role in the group")
                    .WithExample("groups", "members", "update", "12", "7", "5");
                members.AddCommand<GroupsMembersRemoveCommand>("remove").WithDescription("Remove someone from a group")
                    .WithExample("groups", "members", "remove", "12", "7", "--yes");
            });

            groups.AddBranch("invites", invites =>
            {
                invites.SetDescription("Group invites, join codes and join requests");

                invites.AddCommand<GroupsInvitesListCommand>("list").WithDescription("List a group's invites, code and requests")
                    .WithExample("groups", "invites", "list", "12", "--status", "pending");
                invites.AddCommand<GroupsInvitesRevokeCommand>("revoke").WithDescription("Cancel an open invite, code or request")
                    .WithExample("groups", "invites", "revoke", "12", "31", "--yes");
                invites.AddCommand<GroupsInvitesApproveCommand>("approve").WithDescription("Approve a join request")
                    .WithExample("groups", "invites", "approve", "12", "31");
                invites.AddCommand<GroupsInvitesDeclineCommand>("decline").WithDescription("Decline a join request")
                    .WithExample("groups", "invites", "decline", "12", "31");
                invites.AddCommand<GroupsInvitesMineCommand>("mine").WithDescription("List your open invites and join requests");
                invites.AddCommand<GroupsInvitesAcceptCommand>("accept").WithDescription("Accept one of your invites without its token")
                    .WithExample("groups", "invites", "accept", "31");
                invites.AddCommand<GroupsInvitesRejectCommand>("reject").WithDescription("Decline one of your invites")
                    .WithExample("groups", "invites", "reject", "31");
                invites.AddCommand<GroupsInvitesWithdrawCommand>("withdraw").WithDescription("Withdraw your join request")
                    .WithExample("groups", "invites", "withdraw", "31");
            });
        });

        // ── Menus ─────────────────────────────────────────────────────────────────

        config.AddBranch("menus", menus =>
        {
            menus.SetDescription("Manage dashboard menus in the active project");

            menus.AddCommand<MenusListCommand>("list")
                .WithDescription("List all menus and their items");

            menus.AddCommand<MenuGetCommand>("get")
                .WithDescription("Show one menu with its items and their child items")
                .WithExample("menus", "get", "250");

            menus.AddCommand<MenuCreateCommand>("create")
                .WithDescription("Create a menu for a role")
                .WithExample("menus", "create", "Staff", "239");

            menus.AddCommand<MenuUpdateCommand>("update")
                .WithDescription("Rename a menu or change the role it is shown to")
                .WithExample("menus", "update", "250", "--name", "Admin");

            menus.AddCommand<MenuDeleteCommand>("delete")
                .WithDescription("Delete a menu and all of its items")
                .WithExample("menus", "delete", "250", "--yes");

            menus.AddCommand<MenuAddItemCommand>("add-item")
                .WithDescription("Add a menu item for an entity")
                .WithExample("menus", "add-item", "250", "badges", "--icon", "Award", "--parent", "168");

            menus.AddCommand<MenuUpdateItemCommand>("update-item")
                .WithDescription("Change a menu item's name, icon, link or parent")
                .WithExample("menus", "update-item", "250", "299", "--name", "Badges", "--icon", "Award");

            menus.AddCommand<MenuRemoveItemCommand>("remove-item")
                .WithDescription("Remove a menu item, along with its child items")
                .WithExample("menus", "remove-item", "250", "299", "--yes");

            menus.AddCommand<MenuReorderItemsCommand>("reorder-items")
                .WithDescription("Set the order of menu items that share a parent")
                .WithExample("menus", "reorder-items", "250", "301,299,300");

            menus.AddCommand<MenuReorderCommand>("reorder")
                .WithDescription("Set the order of menus")
                .WithExample("menus", "reorder", "92,90,91");
        });

        // ── Charts ────────────────────────────────────────────────────────────────

        config.AddBranch("charts", charts =>
        {
            charts.SetDescription("Build and manage charts in the active project");

            charts.AddCommand<ChartsListCommand>("list")
                .WithDescription("List charts, newest first")
                .WithExample("charts", "list", "--entity", "orders");

            charts.AddCommand<ChartsGetCommand>("get")
                .WithDescription("Get a chart's full configuration")
                .WithExample("charts", "get", "12");

            charts.AddCommand<ChartsCreateCommand>("create")
                .WithDescription("Create a chart. Check it first with charts preview")
                .WithExample("charts", "create", "\"Orders by status\"", "--entity", "orders", "--type", "pie", "--group-by", "status")
                .WithExample("charts", "create", "\"Revenue per month\"", "--entity", "orders", "--type", "column", "--group-by", "created_at", "--interval", "month", "--measure", "total", "--agg", "sum");

            charts.AddCommand<ChartsUpdateCommand>("update")
                .WithDescription("Change a chart. Only the settings you pass change; the rest stay as they were")
                .WithExample("charts", "update", "12", "--name", "Orders by state", "--timeframe", "30d");

            charts.AddCommand<ChartsDeleteCommand>("delete")
                .WithDescription("Delete a chart. Dashboards that show it keep an empty widget until you remove it")
                .WithExample("charts", "delete", "12", "--yes");

            charts.AddCommand<ChartsPreviewCommand>("preview")
                .WithDescription("Show the data a chart configuration would draw, without saving it")
                .WithExample("charts", "preview", "--entity", "orders", "--type", "pie", "--group-by", "status");

            charts.AddCommand<ChartsPlatformMetricsCommand>("platform-metrics")
                .WithDescription("List the usage metrics a platform chart can plot")
                .WithExample("charts", "platform-metrics");
        });

        // ── Dashboards ────────────────────────────────────────────────────────────

        config.AddBranch("dashboards", dashboards =>
        {
            dashboards.SetDescription("Build and manage dashboards in the active project");

            dashboards.AddCommand<DashboardsListCommand>("list")
                .WithDescription("List the dashboards you can see");

            dashboards.AddCommand<DashboardsGetCommand>("get")
                .WithDescription("Get a dashboard with its widgets and their positions")
                .WithExample("dashboards", "get", "3");

            dashboards.AddCommand<DashboardsMineCommand>("mine")
                .WithDescription("Get your landing dashboard, or the project default if you have none");

            dashboards.AddCommand<DashboardsCreateCommand>("create")
                .WithDescription("Create a dashboard, optionally with charts already on it")
                .WithExample("dashboards", "create", "Sales", "--chart", "12", "--chart", "14");

            dashboards.AddCommand<DashboardsUpdateCommand>("update")
                .WithDescription("Rename a dashboard, change who can see it, or replace its widgets and layout")
                .WithExample("dashboards", "update", "3", "--name", "Sales overview");

            dashboards.AddCommand<DashboardsDeleteCommand>("delete")
                .WithDescription("Delete a dashboard and its widgets. The charts on it are kept")
                .WithExample("dashboards", "delete", "3", "--yes");

            dashboards.AddCommand<DashboardsDataCommand>("data")
                .WithDescription("Get the data behind a dashboard's widgets")
                .WithExample("dashboards", "data", "3", "--widget", "41");

            dashboards.AddCommand<DashboardsSetHomeCommand>("set-home")
                .WithDescription("Make a dashboard of yours your landing dashboard")
                .WithExample("dashboards", "set-home", "3");

            dashboards.AddCommand<DashboardsPromoteToDefaultCommand>("promote-to-default")
                .WithDescription("Copy a dashboard over the project default that new users start from (administrators only)")
                .WithExample("dashboards", "promote-to-default", "3", "--yes");

            dashboards.AddCommand<DashboardsWidgetPreviewCommand>("widget-preview")
                .WithDescription("Show the data a widget would draw, without saving it")
                .WithExample("dashboards", "widget-preview", "--type", "chart", "--chart", "12");

            dashboards.AddCommand<DashboardsAddChartCommand>("add-chart")
                .WithDescription("Add a chart to a dashboard as a new widget. Everything else on the dashboard stays as it was")
                .WithExample("dashboards", "add-chart", "3", "12", "--width", "6");

            dashboards.AddCommand<DashboardsRemoveWidgetCommand>("remove-widget")
                .WithDescription("Remove a widget from a dashboard. Everything else on the dashboard stays as it was")
                .WithExample("dashboards", "remove-widget", "3", "41");
        });

        // ── Pay ───────────────────────────────────────────────────────────────────

        config.AddBranch("pay", pay =>
        {
            pay.SetDescription("Manage AnythinkPay (Stripe Connect, Apple IAP, payments, plans, subscriptions)");

            pay.AddCommand<PayStatusCommand>("status")
                .WithDescription("Show Stripe Connect account status");

            pay.AddCommand<PayConnectCommand>("connect")
                .WithDescription("Set up a Stripe Connect account and start onboarding");

            pay.AddCommand<PaySetupCommand>("setup")
                .WithDescription("Guided setup: Stripe Connect, Apple IAP credentials, and a first plan");

            pay.AddCommand<PayPaymentsCommand>("payments")
                .WithDescription("List recent payments")
                .WithExample("pay", "payments", "--page", "1", "--limit", "50");

            pay.AddCommand<PayMethodsCommand>("methods")
                .WithDescription("List saved payment methods");

            pay.AddCommand<PayEntitlementCommand>("entitlement")
                .WithDescription("Show the current user's access / trial entitlement");

            pay.AddCommand<PayPaymentOptionsCommand>("payment-options")
                .WithDescription("Show available payment providers for a platform/storefront")
                .WithExample("pay", "payment-options", "--platform", "ios", "--storefront", "GBR");

            pay.AddBranch("trial", trial =>
            {
                trial.SetDescription("Manage the app engagement trial (free app access without a subscription)");

                trial.AddCommand<PayTrialStatusCommand>("status")
                    .WithDescription("Show whether the trial is enabled and its derived length");

                trial.AddCommand<PayTrialEnableCommand>("enable")
                    .WithDescription("Enable the app engagement trial");

                trial.AddCommand<PayTrialDisableCommand>("disable")
                    .WithDescription("Disable the app engagement trial");
            });

            pay.AddBranch("apple", apple =>
            {
                apple.SetDescription("Manage Apple in-app purchase configuration");

                apple.AddBranch("credentials", creds =>
                {
                    creds.SetDescription("Manage Apple App Store Connect API credentials (project admin)");

                    creds.AddCommand<PayAppleCredentialsSetCommand>("set")
                        .WithDescription("Set Apple IAP credentials (reads the .p8 private key from a file)")
                        .WithExample("pay", "apple", "credentials", "set",
                            "--issuer-id", "<uuid>", "--key-id", "<keyid>",
                            "--bundle-id", "com.example.app", "--private-key-file", "./AuthKey.p8");

                    creds.AddCommand<PayAppleCredentialsShowCommand>("show")
                        .WithDescription("Show Apple IAP credentials (identifiers masked)");

                    creds.AddCommand<PayAppleCredentialsNotificationUrlCommand>("notification-url")
                        .WithDescription("Print the App Store Server Notifications URL to register in App Store Connect");
                });

                apple.AddCommand<PayAppleVerifyCommand>("verify")
                    .WithDescription("Verify an Apple transaction (testing) and bind it to the current user")
                    .WithExample("pay", "apple", "verify", "--signed-transaction", "<JWS>");
            });

            pay.AddBranch("plans", plans =>
            {
                plans.SetDescription("Manage subscription plans");

                plans.AddCommand<PayPlansListCommand>("list")
                    .WithDescription("List subscription plans");

                plans.AddCommand<PayPlansGetCommand>("get")
                    .WithDescription("Show one plan by id");

                plans.AddCommand<PayPlansCreateCommand>("create")
                    .WithDescription("Create a subscription plan (prompts for missing fields)")
                    .WithExample("pay", "plans", "create",
                        "--plan-name", "monthly", "--name", "Monthly", "--description", "Monthly plan",
                        "--amount", "9.99", "--currency", "gbp", "--interval", "month",
                        "--apple-product-id", "example_monthly");

                plans.AddCommand<PayPlansUpdateCommand>("update")
                    .WithDescription("Update a subscription plan (any --flag overrides; unset = keep)");

                plans.AddCommand<PayPlansDeleteCommand>("delete")
                    .WithDescription("Delete a subscription plan");
            });

            pay.AddBranch("subscriptions", subs =>
            {
                subs.SetDescription("Manage live subscriptions and history");

                subs.AddCommand<PaySubscriptionsListCommand>("list")
                    .WithDescription("List subscriptions (paginated, optionally filtered by --status)")
                    .WithExample("pay", "subscriptions", "list", "--status", "active");

                subs.AddCommand<PaySubscriptionsGetCommand>("get")
                    .WithDescription("Show one subscription by id (guid)");

                subs.AddCommand<PaySubscriptionsEventsCommand>("events")
                    .WithDescription("Show the lifecycle history of a subscription")
                    .WithExample("pay", "subscriptions", "events", "<subId>");

                subs.AddCommand<PaySubscriptionsByUserCommand>("by-user")
                    .WithDescription("List subscriptions accessible to a user");

                subs.AddCommand<PaySubscriptionsCheckAccessCommand>("check-access")
                    .WithDescription("Check whether the current user has access to a subscription by name");

                subs.AddCommand<PaySubscriptionsCancelCommand>("cancel")
                    .WithDescription("Cancel a subscription");

                subs.AddCommand<PaySubscriptionsResumeCommand>("resume")
                    .WithDescription("Resume a cancelled subscription");

                subs.AddCommand<PaySubscriptionsDeleteCommand>("delete")
                    .WithDescription("Hard-delete a subscription (project admin)")
                    .WithExample("pay", "subscriptions", "delete", "<subId>", "--yes");

                subs.AddCommand<PaySubscriptionsForceExpireCommand>("force-expire")
                    .WithDescription("Force-expire a subscription immediately (project admin)");

                subs.AddCommand<PaySubscriptionsRelinkCommand>("relink")
                    .WithDescription("Move a subscription to another user (project admin)")
                    .WithExample("pay", "subscriptions", "relink", "<subId>", "--to-user-id", "42", "--yes");

                subs.AddCommand<PaySubscriptionsResyncCommand>("resync")
                    .WithDescription("Re-sync a subscription from the provider (project admin)");
            });

            pay.AddBranch("offers", offers =>
            {
                offers.SetDescription("Configure offers, promo/referral codes, and view redemptions");

                offers.AddCommand<PayOffersListCommand>("list")
                    .WithDescription("List offers");

                offers.AddCommand<PayOffersGetCommand>("get")
                    .WithDescription("Show one offer by id (guid)");

                offers.AddCommand<PayOffersCreateCommand>("create")
                    .WithDescription("Create an offer (rewards via convenience flags or raw JSON)")
                    .WithExample("pay", "offers", "create",
                        "--name", "Launch 50", "--kind", "discount", "--discount-percent", "50")
                    .WithExample("pay", "offers", "create",
                        "--name", "Referral", "--kind", "referral",
                        "--redeemer-trial-days", "14", "--referrer-subscription-days", "30");

                offers.AddCommand<PayOffersUpdateCommand>("update")
                    .WithDescription("Update an offer (patch — only supplied fields change; kind is immutable)")
                    .WithExample("pay", "offers", "update", "<offerId>", "--referrer-trial-days", "30");

                offers.AddCommand<PayOffersPauseCommand>("pause")
                    .WithDescription("Pause an offer");

                offers.AddCommand<PayOffersActivateCommand>("activate")
                    .WithDescription("Activate a paused offer");

                offers.AddCommand<PayOffersDeleteCommand>("delete")
                    .WithDescription("Permanently delete an offer and all its codes + redemptions (history is lost; trial bonuses already granted are preserved)")
                    .WithExample("pay", "offers", "delete", "<offerId>")
                    .WithExample("pay", "offers", "delete", "<offerId>", "--yes");

                offers.AddCommand<PayOffersCodesCommand>("codes")
                    .WithDescription("List the promo/referral codes attached to an offer")
                    .WithExample("pay", "offers", "codes", "<offerId>");

                offers.AddCommand<PayOffersAddCodeCommand>("add-code")
                    .WithDescription("Add a promo/referral code to an offer")
                    .WithExample("pay", "offers", "add-code", "<offerId>", "--slug", "LAUNCH50");

                offers.AddCommand<PayOffersRedemptionsCommand>("redemptions")
                    .WithDescription("List redemptions for an offer")
                    .WithExample("pay", "offers", "redemptions", "<offerId>");

                offers.AddCommand<PayOffersUserCodeCommand>("user-code")
                    .WithDescription("Look up a user's personal referral code")
                    .WithExample("pay", "offers", "user-code", "42");
            });
        });

        // ── API Keys ──────────────────────────────────────────────────────────────

        config.AddBranch("api-keys", apiKeys =>
        {
            apiKeys.SetDescription("Manage API keys for programmatic access (CI, scripts, integrations)");

            apiKeys.AddCommand<ApiKeysListCommand>("list")
                .WithDescription("List API keys for the current user");

            apiKeys.AddCommand<ApiKeysCreateCommand>("create")
                .WithDescription("Create an API key. The raw key is shown once and never retrievable.")
                .WithExample("api-keys", "create", "ci-deploy", "--permissions", "data:read,data:create", "--expires-in", "90")
                .WithExample("api-keys", "create", "scraper", "--permissions", "data:read", "--save-as", "scraper-bot");

            apiKeys.AddCommand<ApiKeysRevokeCommand>("revoke")
                .WithDescription("Revoke an API key by ID")
                .WithExample("api-keys", "revoke", "42");
        });

        // ── Integrations ──────────────────────────────────────────────────────────

        config.AddBranch("integrations", integ =>
        {
            integ.SetDescription("Manage integrations (catalog and active connections)");

            integ.AddCommand<IntegrationsListCommand>("list")
                .WithDescription("List available integration providers");

            integ.AddCommand<IntegrationsGetCommand>("get")
                .WithDescription("Show details and operations for one provider")
                .WithExample("integrations", "get", "claude");

            integ.AddBranch("connections", conns =>
            {
                conns.SetDescription("Manage integration connections");

                conns.AddCommand<IntegrationsConnectionsListCommand>("list")
                    .WithDescription("List your integration connections")
                    .WithExample("integrations", "connections", "list", "--provider", "claude");
            });

            integ.AddCommand<IntegrationsConnectCommand>("connect")
                .WithDescription("Connect to a provider with an API key (prompts for the key if not given)")
                .WithExample("integrations", "connect", "claude", "--name", "main")
                .WithExample("integrations", "connect", "openai", "--user-connection");

            integ.AddBranch("oauth", oauth =>
            {
                oauth.SetDescription("Manage OAuth provider configuration and connect via the browser");

                oauth.AddCommand<IntegrationsOAuthStatusCommand>("status")
                    .WithDescription("Show OAuth client setup status for a provider")
                    .WithExample("integrations", "oauth", "status", "slack");

                oauth.AddCommand<IntegrationsOAuthCallbackUrlCommand>("callback-url")
                    .WithDescription("Print the redirect URL to add to OAuth app configurations (same for every provider)")
                    .WithExample("integrations", "oauth", "callback-url");

                oauth.AddCommand<IntegrationsOAuthConfigureCommand>("configure")
                    .WithDescription("Set the OAuth client ID + secret for a provider")
                    .WithExample("integrations", "oauth", "configure", "slack");

                oauth.AddCommand<IntegrationsOAuthConnectCommand>("connect")
                    .WithDescription("Connect via the browser OAuth flow (starts a local listener)")
                    .WithExample("integrations", "oauth", "connect", "slack", "--name", "main");
            });

            integ.AddCommand<IntegrationsTestCommand>("test")
                .WithDescription("Test a connection")
                .WithExample("integrations", "test", "<connection-id>");

            integ.AddCommand<IntegrationsEnableCommand>("enable")
                .WithDescription("Enable a connection")
                .WithExample("integrations", "enable", "<connection-id>");

            integ.AddCommand<IntegrationsDisableCommand>("disable")
                .WithDescription("Disable a connection")
                .WithExample("integrations", "disable", "<connection-id>");

            integ.AddCommand<IntegrationsDisconnectCommand>("disconnect")
                .WithDescription("Delete a connection")
                .WithExample("integrations", "disconnect", "<connection-id>", "--yes");

            integ.AddCommand<IntegrationsExecuteCommand>("execute")
                .WithDescription("Run an operation on a connected provider")
                .WithExample("integrations", "execute", "claude", "generate-text", "--input", "prompt=Tell me a haiku")
                .WithExample("integrations", "execute", "claude", "generate-text", "--inputs", "{\"prompt\":\"hi\",\"model\":\"claude-3-haiku-20240307\"}");
        });

        // ── Secrets ───────────────────────────────────────────────────────────────

        config.AddBranch("secrets", secrets =>
        {
            secrets.SetDescription("Manage project secrets (API keys, tokens — values are encrypted and never displayed)");

            secrets.AddCommand<SecretsListCommand>("list")
                .WithDescription("List all secret keys (metadata only, values never shown)");

            secrets.AddCommand<SecretsCreateCommand>("create")
                .WithDescription("Store a new secret value")
                .WithExample("secrets", "create", "CLAUDE_API_KEY")
                .WithExample("secrets", "create", "STRIPE_SECRET_KEY");

            secrets.AddCommand<SecretsUpdateCommand>("update")
                .WithDescription("Rotate (overwrite) an existing secret value")
                .WithExample("secrets", "update", "CLAUDE_API_KEY");

            secrets.AddCommand<SecretsDeleteCommand>("delete")
                .WithDescription("Delete a secret")
                .WithExample("secrets", "delete", "CLAUDE_API_KEY", "--yes");
        });

        // ── OAuth / Social Auth ───────────────────────────────────────────────────

        config.AddBranch("oauth", oauth =>
        {
            oauth.SetDescription("Manage OAuth / social sign-in providers for the active project");

            oauth.AddBranch("google", google =>
            {
                google.SetDescription("Configure Google OAuth for user sign-in");

                google.AddCommand<OAuthGoogleStatusCommand>("status")
                    .WithDescription("Show Google OAuth configuration status")
                    .WithExample("oauth", "google", "status");

                google.AddCommand<OAuthGoogleConfigureCommand>("configure")
                    .WithDescription("Set Google OAuth client ID and secret")
                    .WithExample("oauth", "google", "configure");
            });
        });

        // ── Settings (project) ─────────────────────────────────────────────

        config.AddBranch("settings", settings =>
        {
            settings.SetDescription("View and manage project settings (registrations, AI, CORS, …)");

            settings.AddCommand<SettingsGetCommand>("get")
                .WithDescription("Show all project settings")
                .WithExample("settings", "get")
                .WithExample("settings", "get", "--json");

            settings.AddCommand<SettingsSetCommand>("set")
                .WithDescription("Set a single project setting")
                .WithExample("settings", "set", "allow_registrations", "true")
                .WithExample("settings", "set", "require_email_confirmation", "false");

            settings.AddBranch("cors", cors =>
            {
                cors.SetDescription("Manage allowed application URLs (browser CORS origins)");

                cors.AddCommand<SettingsCorsListCommand>("list")
                    .WithDescription("List allowed application URLs");

                cors.AddCommand<SettingsCorsAddCommand>("add")
                    .WithDescription("Add an allowed origin (clears the CORS cache)")
                    .WithExample("settings", "cors", "add", "https://app.example.com");

                cors.AddCommand<SettingsCorsRemoveCommand>("remove")
                    .WithDescription("Remove an allowed origin (clears the CORS cache)")
                    .WithExample("settings", "cors", "remove", "https://app.example.com");
            });
        });

        // ── Fetch (raw API call) ──────────────────────────────────────────────────

        config.AddCommand<FetchCommand>("fetch")
            .WithDescription("Make an authenticated API request to the active project")
            .WithExample("fetch", "/integrations/definitions")
            .WithExample("fetch", "/integrations/definitions/slack/fields/channel/options")
            .WithExample("fetch", "/workflows/12/jobs", "--all")
            .WithExample("fetch", "/integrations/connections", "--method", "POST", "--body", "{\"name\":\"test\"}");

        // ── API explorer ──────────────────────────────────────────────────────────

        config.AddCommand<ApiListCommand>("api")
            .WithDescription("List all API endpoints (platform + dynamically generated entity routes)")
            .WithExample("api")
            .WithExample("api", "--json");

        // ── Docs ──────────────────────────────────────────────────────────────────

        config.AddCommand<DocsCommand>("docs")
            .WithDescription("Print the full CLI reference (markdown or --json for AI/tooling consumption)")
            .WithExample("docs")
            .WithExample("docs", "--json");
    }
}
