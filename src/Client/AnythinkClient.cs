using Anythink.ProjectImporters.Models;
using AnythinkCli.Config;
using Anythink.ProjectImporters;
using AnythinkCli.Models;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AnythinkCli.Client;

public class AnythinkClient : HttpApiClient, IImportTarget
{
    public string OrgId { get; }
    public string BaseUrl { get; }
    private string _org;

    /// <summary>
    /// Best-guess dashboard URL derived from the API URL. We assume the standard
    /// cloud convention of "api.{host}" → "{host}". For non-standard setups the
    /// caller should override this via --dashboard-url.
    /// </summary>
    public string DashboardUrl => BaseUrl.Replace("://api.", "://");

    /// <summary>
    /// Where the dashboard hosts the generic integrations OAuth callback. The
    /// same URL is used for every provider — the dashboard differentiates by
    /// state. Users add this to the OAuth app's "redirect URLs" list.
    /// </summary>
    public string IntegrationsCallbackUrl => $"{DashboardUrl}/org/{OrgId}/settings/integrations/callback";

    /// <summary>
    /// HttpClient with no auth headers, for genuinely anonymous calls (e.g. /search/public).
    /// Without this, the user's bearer token would leak into supposedly-public requests
    /// and skew the results — defeating the audit's whole purpose. In tests we share the
    /// mocked client so URL/body assertions still work.
    /// </summary>
    private readonly HttpClient _anonymousHttp;

    public AnythinkClient(string orgId, string baseUrl, string? token = null, string? apiKey = null)
        : base(token, apiKey)
    {
        OrgId = RequireOrgId(orgId);
        BaseUrl = baseUrl.TrimEnd('/');
        _org = $"{BaseUrl}/org/{OrgId}";
        _anonymousHttp = NewClient();
        ConfineTo(_org);
    }

    public AnythinkClient(Profile p) : this(p.OrgId, p.InstanceApiUrl, p.AccessToken, p.ApiKey) { }

    /// <summary>Test-only constructor — injects a mock HttpClient.</summary>
    internal AnythinkClient(string orgId, string baseUrl, HttpClient http) : this(orgId, baseUrl, http, http) { }

    internal AnythinkClient(string orgId, string baseUrl, HttpClient http, HttpClient anonymousHttp) : base(http)
    {
        OrgId = RequireOrgId(orgId);
        BaseUrl = baseUrl.TrimEnd('/');
        _org = $"{BaseUrl}/org/{OrgId}";
        _anonymousHttp = anonymousHttp;
        ConfineTo(_org);
    }

    private static string RequireOrgId(string orgId) =>
        orgId.Length > 0 && orgId.All(char.IsAsciiDigit) ? orgId : throw new ArgumentException("The project id must be numeric.", nameof(orgId));

    private static string Seg(string value) =>
        value is "." or ".." ? throw new ArgumentException($"'{value}' is not a valid path segment.", nameof(value)) : Uri.EscapeDataString(value);

    private async Task<T?> GetAnonymousAsync<T>(string url)
    {
        var response = await _anonymousHttp.GetAsync(Target(url), ClientContext.Cancellation);
        var raw = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new AnythinkException(raw, (int)response.StatusCode);
        if (string.IsNullOrWhiteSpace(raw)) return default;
        return JsonSerializer.Deserialize<T>(raw, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
    }

    // ── Raw fetch (for CLI `fetch` command) ────────────────────────────────────

    public async Task<string> FetchRawAsync(string url, string method = "GET", string? body = null)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), Target(url));
        if (body != null)
            request.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        var response = await Http.SendAsync(request, ClientContext.Cancellation);
        var content = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new AnythinkException(content, (int)response.StatusCode);
        return content;
    }

    public async IAsyncEnumerable<string> FetchPagesAsync(string url)
    {
        var size = Math.Min(FetchPaging.QueryInt(url, "pageSize") ?? FetchPaging.MaxPageSize, FetchPaging.MaxPageSize);
        var sized = FetchPaging.WithQuery(url, "pageSize", size);
        for (var page = FetchPaging.QueryInt(url, "page") ?? 1; ; page++)
        {
            var body = await FetchRawAsync(FetchPaging.WithQuery(sized, "page", page));
            yield return body;
            if (!FetchPaging.HasNextPage(body)) yield break;
        }
    }

    // ── Project Auth ──────────────────────────────────────────────────────────

    public Task<LoginResponse> ExchangeTransferTokenAsync(string transferToken)
        => PostAsync<LoginResponse>(_org + "/auth/v1/exchange-transfer-token",
            new { transfer_token = transferToken });

    // ── Entities ──────────────────────────────────────────────────────────────

    public async Task<List<Entity>> GetEntitiesAsync()
        => (await GetAsync<List<Entity>>(_org + "/entities")) ?? [];

    public async Task<Entity> GetEntityAsync(string name, bool includeSystem = false)
        => (await GetAsync<Entity>(_org + $"/entities/{Seg(name)}" + (includeSystem ? "?includeSystem=true" : "")))
           ?? throw new AnythinkException($"Entity '{name}' not found.", 404);

    public Task<Entity> CreateEntityAsync(CreateEntityRequest req)
        => PostAsync<Entity>(_org + "/entities", req);

    public Task<Entity?> UpdateEntityAsync(string name, UpdateEntityRequest req)
        => PutAsync<Entity>(_org + $"/entities/{Seg(name)}", req);

    public Task DeleteEntityAsync(string name)
        => DeleteAsync(_org + $"/entities/{Seg(name)}");

    // ── Email Templates ───────────────────────────────────────────────────────

    private static string Segment(string value) => Uri.EscapeDataString(value);

    public async Task<List<EmailTemplate>> GetEmailTemplatesAsync()
        => (await GetAsync<List<EmailTemplate>>(_org + "/email-templates")) ?? [];

    public async Task<EmailTemplate> GetEmailTemplateAsync(string templateType)
        => (await GetAsync<EmailTemplate>(_org + $"/email-templates/{Segment(templateType)}"))
           ?? throw new AnythinkException($"Email template '{templateType}' not found.", 404);

    public async Task<EmailTemplatePreview> PreviewEmailTemplateAsync(string templateType)
        => (await GetAsync<EmailTemplatePreview>(_org + $"/email-templates/{Segment(templateType)}/preview"))
           ?? throw new AnythinkException($"Could not preview '{templateType}'.", 404);

    public async Task<EmailTemplatePreview> PreviewRawEmailAsync(PreviewRawEmailRequest req)
        => (await PostAsync<EmailTemplatePreview>(_org + "/email-templates/preview-raw", req))
           ?? throw new AnythinkException("Preview returned no body.", 500);

    public Task<EmailTemplate?> UpdateEmailTemplateAsync(string templateType, UpdateEmailTemplateRequest req)
        => PutAsync<EmailTemplate>(_org + $"/email-templates/{Segment(templateType)}", req);

    public async Task<EmailShell> GetEmailShellAsync()
        => (await GetAsync<EmailShell>(_org + "/email-templates/shell"))
           ?? throw new AnythinkException("Could not load shell.", 404);

    public Task<EmailShell?> UpdateEmailShellAsync(UpdateEmailShellRequest req)
        => PutAsync<EmailShell>(_org + "/email-templates/shell", req);

    // ── Fields ────────────────────────────────────────────────────────────────
    // Uses dedicated GET /entities/{name}/fields endpoint (not the full entity fetch)

    public async Task<List<Field>> GetFieldsAsync(string entityName)
        => (await GetAsync<List<Field>>(_org + $"/entities/{Seg(entityName)}/fields")) ?? [];

    public Task<Field> AddFieldAsync(string entityName, CreateFieldRequest req)
        => PostAsync<Field>(_org + $"/entities/{Seg(entityName)}/fields", req);

    public async Task<Field> UpdateFieldAsync(string entityName, int fieldId, UpdateFieldRequest req)
        => (await PutAsync<Field>(_org + $"/entities/{Seg(entityName)}/fields/{fieldId}", req))!;

    public Task DeleteFieldAsync(string entityName, int fieldId)
        => DeleteAsync(_org + $"/entities/{Seg(entityName)}/fields/{fieldId}");

    // ── Workflows ─────────────────────────────────────────────────────────────

    public async Task<List<Workflow>> GetWorkflowsAsync()
        => (await GetAsync<List<Workflow>>(_org + "/workflows")) ?? [];

    public async Task<Workflow> GetWorkflowAsync(int id)
        => (await GetAsync<Workflow>(_org + $"/workflows/{id}"))
           ?? throw new AnythinkException($"Workflow {id} not found.", 404);

    public Task<string> GetWorkflowRawAsync(int id)
        => FetchRawAsync(_org + $"/workflows/{id}");

    public Task<Workflow> CreateWorkflowAsync(CreateWorkflowRequest req)
        => PostAsync<Workflow>(_org + "/workflows", req);

    public async Task<Workflow> UpdateWorkflowAsync(int id, UpdateWorkflowRequest req)
        => (await PutAsync<Workflow>(_org + $"/workflows/{id}", req))!;

    public Task EnableWorkflowAsync(int id) => PostAsync<JsonObject>(_org + $"/workflows/{id}/enable");
    public Task DisableWorkflowAsync(int id) => PostAsync<JsonObject>(_org + $"/workflows/{id}/disable");

    public Task TriggerWorkflowAsync(int id, object? payload = null)
        => PostVoidAsync(_org + $"/workflows/{id}/trigger", payload ?? new { });

    public Task DeleteWorkflowAsync(int id) => DeleteAsync(_org + $"/workflows/{id}");

    public Task DeleteWorkflowStepAsync(int workflowId, int stepId)
        => DeleteAsync(_org + $"/workflows/{workflowId}/steps/{stepId}");

    public async Task<PaginatedResult<WorkflowJob>> GetWorkflowJobsAsync(int workflowId, int page = 1, int pageSize = 10)
        => (await GetAsync<PaginatedResult<WorkflowJob>>(_org + $"/workflows/{workflowId}/jobs?page={page}&pageSize={pageSize}"))
           ?? new PaginatedResult<WorkflowJob>([], 0, null, false, page, pageSize);

    public async Task<WorkflowJob> GetWorkflowJobAsync(int workflowId, int jobId)
        => (await GetAsync<WorkflowJob>(_org + $"/workflows/{workflowId}/jobs/{jobId}"))
           ?? throw new AnythinkException($"Job {jobId} not found.", 404);

    public Task<WorkflowStep> AddWorkflowStepAsync(int workflowId, CreateWorkflowStepRequest req)
        => PostAsync<WorkflowStep>(_org + $"/workflows/{workflowId}/steps", req);

    public Task<WorkflowStep?> UpdateWorkflowStepFullAsync(int workflowId, int stepId, object body)
        => PutAsync<WorkflowStep>(_org + $"/workflows/{workflowId}/steps/{stepId}", body);

    // ── Data ──────────────────────────────────────────────────────────────────

    public async Task<PaginatedResult<JsonObject>> ListItemsAsync(
        string entityName, int page = 1, int pageSize = 20, string? filter = null, string? fields = null)
    {
        var url = _org + $"/entities/{Seg(entityName)}/items?page={page}&pageSize={pageSize}"
                  + ItemFilterQuery.ToQueryString(ItemFilterQuery.Parse(filter));
        if (!string.IsNullOrEmpty(fields)) url += $"&fields={Uri.EscapeDataString(fields)}";
        return (await GetAsync<PaginatedResult<JsonObject>>(url))
               ?? new PaginatedResult<JsonObject>([], 0, null, false, page, pageSize);
    }

    public async Task<JsonObject> GetItemAsync(string entityName, int id)
        => (await GetAsync<JsonObject>(_org + $"/entities/{Seg(entityName)}/items/{id}"))
           ?? throw new AnythinkException($"Item {id} not found in '{entityName}'.", 404);

    public Task<JsonObject> CreateItemAsync(string entityName, JsonObject data)
        => PostAsync<JsonObject>(_org + $"/entities/{Seg(entityName)}/items", data);

    public Task<JsonObject?> UpdateItemAsync(string entityName, int id, JsonObject data)
        => PutAsync<JsonObject>(_org + $"/entities/{Seg(entityName)}/items/{id}", data);

    public Task DeleteItemAsync(string entityName, int id)
        => DeleteAsync(_org + $"/entities/{Seg(entityName)}/items/{id}");

    public Task<string> GetItemRlsUsersAsync(string entityName, int id)
        => FetchRawAsync(_org + $"/entities/{Seg(entityName)}/items/{id}/rls-users");

    public Task<string> SetItemRlsUserAsync(string entityName, int id, int userId, bool readOnly)
        => FetchRawAsync(_org + $"/entities/{Seg(entityName)}/items/{id}/rls-users", "PUT",
            new JsonObject { ["user_id"] = userId, ["readonly"] = readOnly }.ToJsonString());

    // ── Users ─────────────────────────────────────────────────────────────────

    public async Task<List<UserResponse>> GetUsersAsync()
        => (await GetAsync<List<UserResponse>>(_org + "/users")) ?? [];

    public Task<UserResponse?> GetMeAsync()
        => GetAsync<UserResponse>(_org + "/users/me");

    public Task<UserResponse?> GetUserAsync(int userId)
        => GetAsync<UserResponse>(_org + $"/users/{userId}");

    public Task<UserResponse?> CreateUserAsync(CreateUserRequest req)
        => PostOptionalAsync<UserResponse>(_org + "/users", req);

    public Task<UserResponse?> UpdateUserAsync(int userId, UpdateUserRequest req)
        => PutAsync<UserResponse>(_org + $"/users/{userId}", req);

    public Task DeleteUserAsync(int userId)
        => DeleteAsync(_org + $"/users/{userId}");

    public Task SendInvitationAsync(int userId)
        => PostVoidAsync(_org + $"/users/{userId}/send-invitation-email");

    // ── Groups (teams) ────────────────────────────────────────────────────────

    public Task<GroupInvitePreviewResponse?> PreviewGroupInviteAsync(string token)
        => GetAnonymousAsync<GroupInvitePreviewResponse>(_org + $"/group-invites/{Seg(token)}");

    public async Task<List<GroupResponse>> GetGroupsAsync()
        => (await GetAsync<List<GroupResponse>>(_org + "/groups")) ?? [];

    public Task<GroupResponse?> GetGroupAsync(int groupId)
        => GetAsync<GroupResponse>(_org + $"/groups/{groupId}");

    public async Task<List<GroupMembershipResponse>> GetMyGroupsAsync()
        => (await GetAsync<List<GroupMembershipResponse>>(_org + "/groups/mine")) ?? [];

    public Task<GroupResponse> CreateGroupAsync(SaveGroupRequest req)
        => PostAsync<GroupResponse>(_org + "/groups", req);

    public Task<GroupResponse?> UpdateGroupAsync(int groupId, SaveGroupRequest req)
        => PutAsync<GroupResponse>(_org + $"/groups/{groupId}", req);

    public Task DeleteGroupAsync(int groupId)
        => DeleteAsync(_org + $"/groups/{groupId}");

    public async Task<List<GroupMemberResponse>> GetGroupMembersAsync(int groupId)
        => (await GetAsync<List<GroupMemberResponse>>(_org + $"/groups/{groupId}/members")) ?? [];

    public Task<GroupMemberResponse> AddGroupMemberAsync(int groupId, AddGroupMemberRequest req)
        => PostAsync<GroupMemberResponse>(_org + $"/groups/{groupId}/members", req);

    public Task<GroupMemberResponse?> UpdateGroupMemberAsync(int groupId, int memberId, UpdateGroupMemberRequest req)
        => PutAsync<GroupMemberResponse>(_org + $"/groups/{groupId}/members/{memberId}", req);

    public Task RemoveGroupMemberAsync(int groupId, int memberId)
        => DeleteAsync(_org + $"/groups/{groupId}/members/{memberId}");

    public Task<GroupInviteResponse> CreateGroupInviteAsync(int groupId, CreateGroupInviteRequest req)
        => PostAsync<GroupInviteResponse>(_org + $"/groups/{groupId}/invites", req);

    public async Task<List<GroupInviteResponse>> GetGroupInvitesAsync(int groupId, string? status = null)
        => (await GetAsync<List<GroupInviteResponse>>(_org + $"/groups/{groupId}/invites"
            + (status is null ? "" : $"?status={Uri.EscapeDataString(status)}"))) ?? [];

    public Task<GroupInviteResponse?> RevokeGroupInviteAsync(int groupId, int inviteId)
        => DeleteAsync<GroupInviteResponse>(_org + $"/groups/{groupId}/invites/{inviteId}");

    public Task<GroupMemberResponse> ApproveGroupJoinRequestAsync(int groupId, int inviteId, int? roleId)
        => PostAsync<GroupMemberResponse>(_org + $"/groups/{groupId}/invites/{inviteId}/approve", new ApproveGroupJoinRequest(roleId));

    public Task<GroupInviteResponse> DeclineGroupJoinRequestAsync(int groupId, int inviteId)
        => PostAsync<GroupInviteResponse>(_org + $"/groups/{groupId}/invites/{inviteId}/decline");

    public Task<JoinGroupResponse> JoinGroupAsync(string code)
        => PostAsync<JoinGroupResponse>(_org + "/groups/join", new JoinGroupRequest(code));

    public async Task<List<GroupInviteResponse>> GetMyGroupInvitesAsync()
        => (await GetAsync<List<GroupInviteResponse>>(_org + "/groups/invites/mine")) ?? [];

    public Task<GroupMemberResponse> AcceptGroupInviteTokenAsync(string token)
        => PostAsync<GroupMemberResponse>(_org + $"/group-invites/{Seg(token)}/accept");

    public Task<GroupMemberResponse> AcceptMyGroupInviteAsync(int inviteId)
        => PostAsync<GroupMemberResponse>(_org + $"/groups/invites/{inviteId}/accept");

    public Task<GroupInviteResponse> DeclineMyGroupInviteAsync(int inviteId)
        => PostAsync<GroupInviteResponse>(_org + $"/groups/invites/{inviteId}/decline");

    public Task<GroupInviteResponse?> WithdrawMyGroupRequestAsync(int inviteId)
        => DeleteAsync<GroupInviteResponse>(_org + $"/groups/invites/{inviteId}");

    // ── Files ─────────────────────────────────────────────────────────────────

    public async Task<List<FileResponse>> GetFilesAsync(int page = 1, int pageSize = 25)
    {
        var result = await GetAsync<PaginatedResult<FileResponse>>(_org + $"/files?page={page}&pageSize={pageSize}");
        return result?.Items ?? [];
    }

    /// <summary>Fetches all files across pages — use for migration where completeness matters.</summary>
    public async Task<List<FileResponse>> GetAllFilesAsync()
    {
        var all = new List<FileResponse>();
        var page = 1;
        while (true)
        {
            var result = await GetAsync<PaginatedResult<FileResponse>>(
                _org + $"/files?page={page}&pageSize=100");
            var items = result?.Items ?? [];
            all.AddRange(items);
            if (items.Count < 100) break;
            page++;
        }
        return all;
    }

    public Task<FileResponse?> GetFileAsync(int id)
        => GetAsync<FileResponse>(_org + $"/files/{id}");

    public Task UpdateFileMetadataAsync(int id, UpdateFileMetadataRequest req)
        => PutAsync<JsonObject>(_org + $"/files/{id}", req);

    public Task DeleteFileAsync(int id)
        => DeleteAsync(_org + $"/files/{id}");

    public async Task<FileResponse> UploadFileAsync(string filePath, bool isPublic = false)
    {
        await using var fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var form = new MultipartFormDataContent();
        var fileContent = new StreamContent(fileStream);
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        form.Add(fileContent, "file", Path.GetFileName(filePath));
        var url = _org + $"/files?isPublic={isPublic.ToString().ToLower()}";
        using var resp = await Http.PostAsync(Target(url), form, ClientContext.Cancellation);
        if (!resp.IsSuccessStatusCode)
            throw new AnythinkException(await resp.Content.ReadAsStringAsync(), (int)resp.StatusCode);
        var json = await resp.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<FileResponse>(json, JsonOpts)!;
    }

    public async Task<FileResponse> UploadFileFromUrlAsync(
        string sourceUrl, string fileName, bool isPublic = false, string? sourceToken = null,
        long? maxBytes = null)
    {
        using var downloader = new HttpClient();
        if (!string.IsNullOrEmpty(sourceToken))
            downloader.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", sourceToken);

        var bytes = await DownloadCappedAsync(downloader, sourceUrl, fileName, maxBytes);

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType =
            new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        form.Add(fileContent, "file", fileName);

        var url = _org + $"/files?isPublic={isPublic.ToString().ToLower()}";
        var resp = await Http.PostAsync(Target(url), form, ClientContext.Cancellation);
        if (!resp.IsSuccessStatusCode)
            throw new AnythinkException(await resp.Content.ReadAsStringAsync(), (int)resp.StatusCode);
        var json = await resp.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<FileResponse>(json, JsonOpts)!;
    }

    internal static async Task<byte[]> DownloadCappedAsync(
        HttpClient http, string url, string fileName, long? maxBytes)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        if (maxBytes is null)
            return await response.Content.ReadAsByteArrayAsync();

        var tooLarge = new AnythinkException(
            $"Source file '{fileName}' exceeds the {maxBytes / (1024 * 1024)} MB import cap.", 413);
        if (response.Content.Headers.ContentLength > maxBytes) throw tooLarge;

        await using var stream = await response.Content.ReadAsStreamAsync();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > maxBytes) throw tooLarge;
        }
        return buffer.ToArray();
    }

    // ── Roles ─────────────────────────────────────────────────────────────────

    public async Task<List<RoleResponse>> GetRolesAsync()
        => (await GetAsync<List<RoleResponse>>(_org + "/roles")) ?? [];

    public Task<RoleResponse?> GetRoleAsync(int roleId)
        => GetAsync<RoleResponse>(_org + $"/roles/{roleId}");

    public Task<RoleResponse> CreateRoleAsync(CreateRoleRequest req)
        => PostAsync<RoleResponse>(_org + "/roles", req);

    public Task DeleteRoleAsync(int roleId)
        => DeleteAsync(_org + $"/roles/{roleId}");

    public Task<Permission> CreatePermissionAsync(CreatePermissionRequest req)
        => PostAsync<Permission>(_org + "/permissions", req);

    public async Task<List<Permission>> GetPermissionsAsync()
        => (await GetAsync<List<Permission>>(_org + "/permissions")) ?? [];

    public Task<RoleResponse?> UpdateRoleWithPermissionsAsync(int roleId, UpdateRolePermissionsRequest req)
        => PutAsync<RoleResponse>(_org + $"/roles/{roleId}", req);

    // ── Search ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Run a search. When isPublic=true the request is sent anonymously (no bearer
    /// token) — matters for the audit use case, otherwise the response would reflect
    /// what the authenticated user can see, not what an unauthenticated visitor sees.
    /// Caller assembles the query-string parameters externally.
    /// </summary>
    public async Task<SearchResult> SearchAsync(string queryString, bool isPublic = false)
    {
        var path = isPublic ? "/search/public" : "/search";
        var url = _org + path + (string.IsNullOrEmpty(queryString) ? "" : "?" + queryString);
        var result = isPublic
            ? await GetAnonymousAsync<SearchResult>(url)
            : await GetAsync<SearchResult>(url);
        return result ?? new SearchResult([], 1, 0, 0, 0, false, false, null, null);
    }

    public async Task<List<JsonObject>> SearchSimilarAsync(string entityName, int id, int limit = 10, bool isPublic = false)
    {
        var path = isPublic ? "/search/public/similar" : "/search/similar";
        var url = _org + path + $"?e={Uri.EscapeDataString(entityName)}&id={id}&limit={limit}";
        var result = isPublic
            ? await GetAnonymousAsync<List<JsonObject>>(url)
            : await GetAsync<List<JsonObject>>(url);
        return result ?? [];
    }

    public Task RehydrateSearchIndexAsync(string? entityName = null)
        => PostVoidAsync(_org + "/search/rehydrate" + (string.IsNullOrEmpty(entityName) ? "" : $"/{Seg(entityName)}"));

    public Task PurgeSearchIndexAsync(string? entityName = null)
        => DeleteAsync(_org + "/search/purge" + (string.IsNullOrEmpty(entityName) ? "" : $"/{Seg(entityName)}"));
    // ── API Keys ──────────────────────────────────────────────────────────────

    public async Task<List<ApiKeyResponse>> GetApiKeysAsync()
        => (await GetAsync<List<ApiKeyResponse>>(_org + "/api-keys")) ?? [];

    public Task<ApiKeyResponse> CreateApiKeyAsync(CreateApiKeyRequest req)
        => PostAsync<ApiKeyResponse>(_org + "/api-keys", req);

    public Task RevokeApiKeyAsync(int apiKeyId)
        => DeleteAsync(_org + $"/api-keys/{apiKeyId}");

    // ── Integrations ──────────────────────────────────────────────────────────

    public async Task<List<IntegrationDefinition>> GetIntegrationDefinitionsAsync()
        => (await GetAsync<List<IntegrationDefinition>>(_org + "/integrations/definitions")) ?? [];

    public async Task<IntegrationDefinition?> GetIntegrationDefinitionAsync(string provider)
        => await GetAsync<IntegrationDefinition>(_org + $"/integrations/definitions/{Seg(provider)}");

    public async Task<List<IntegrationConnection>> GetIntegrationConnectionsAsync()
        => (await GetAsync<List<IntegrationConnection>>(_org + "/integrations/connections")) ?? [];

    public async Task<List<IntegrationConnection>> GetIntegrationConnectionsForProviderAsync(string provider)
        => (await GetAsync<List<IntegrationConnection>>(_org + $"/integrations/definitions/{Seg(provider)}/connections")) ?? [];

    public Task<IntegrationConnection> CreateApiKeyConnectionAsync(CreateApiKeyConnectionRequest req)
        => PostAsync<IntegrationConnection>(_org + "/integrations/connections/api-key", req);

    public Task<IntegrationConnection?> UpdateIntegrationConnectionAsync(string connectionId, UpdateConnectionRequest req)
        => PutAsync<IntegrationConnection>(_org + $"/integrations/connections/{Seg(connectionId)}", req);

    public Task DeleteIntegrationConnectionAsync(string connectionId)
        => DeleteAsync(_org + $"/integrations/connections/{Seg(connectionId)}");

    public Task<TestConnectionResult> TestIntegrationConnectionAsync(string connectionId)
        => PostAsync<TestConnectionResult>(_org + $"/integrations/connections/{Seg(connectionId)}/test");

    public Task<IntegrationOAuthSettings?> GetIntegrationOAuthSettingsAsync(string provider)
        => GetAsync<IntegrationOAuthSettings>(_org + $"/integrations/definitions/{Seg(provider)}/oauth");

    public Task SetIntegrationOAuthSettingsAsync(string provider, SetOAuthSettingsRequest req)
        => PutVoidAsync(_org + $"/integrations/definitions/{Seg(provider)}/oauth", req);

    public async Task<OAuthUrlResponse> GetIntegrationOAuthUrlAsync(string provider, string redirectUri)
        => (await GetAsync<OAuthUrlResponse>(_org + $"/integrations/definitions/{Seg(provider)}/oauth-url?redirectUri={Uri.EscapeDataString(redirectUri)}"))
            ?? throw new AnythinkException("OAuth URL endpoint returned no response.", 0);

    public Task<IntegrationConnection> CreateOAuthConnectionAsync(CreateConnectionRequest req)
        => PostAsync<IntegrationConnection>(_org + "/integrations/connections", req);

    public Task<JsonObject> ExecuteIntegrationAsync(string provider, ExecuteIntegrationRequest req)
        => PostAsync<JsonObject>(_org + $"/integrations/definitions/{Seg(provider)}/execute", req);

    // ── Pay ───────────────────────────────────────────────────────────────────

    private string _pay => _org + "/integrations/anythinkpay";

    public Task<StripeConnectStatus?> GetStripeConnectAsync()
        => GetAsync<StripeConnectStatus>(_pay + "/stripe-connect");

    public Task<StripeConnectStatus> CreateStripeConnectAsync(CreateStripeConnectRequest req)
        => PostAsync<StripeConnectStatus>(_pay + "/stripe-connect", req);

    public Task<OnboardingLinkResponse> CreateOnboardingLinkAsync(string refreshUrl, string returnUrl)
        => PostAsync<OnboardingLinkResponse>(_pay + "/stripe-connect/onboarding",
            new CreateOnboardingLinkRequest(refreshUrl, returnUrl));

    public async Task<List<PaymentResponse>> GetPaymentsAsync(int page = 1, int pageSize = 25)
    {
        var result = await GetAsync<PaginatedResult<PaymentResponse>>(_pay + $"/payments?page={page}&pageSize={pageSize}");
        return result?.Items ?? [];
    }

    public Task<PaymentResponse?> GetPaymentAsync(string id)
        => GetAsync<PaymentResponse>(_pay + $"/payments/{Seg(id)}");

    public async Task<List<PaymentMethodResponse>> GetPaymentMethodsAsync()
        => (await GetAsync<List<PaymentMethodResponse>>(_pay + "/payment-methods")) ?? [];

    // ── Pay › Subscription plans ──────────────────────────────────────────────

    public async Task<List<SubscriptionPlanResponse>> GetSubscriptionPlansAsync()
        => (await GetAsync<List<SubscriptionPlanResponse>>(_pay + "/subscription-plans")) ?? [];

    public Task<SubscriptionPlanResponse?> GetSubscriptionPlanAsync(int id)
        => GetAsync<SubscriptionPlanResponse>(_pay + $"/subscription-plans/{id}");

    public Task<SubscriptionPlanResponse> CreateSubscriptionPlanAsync(CreateSubscriptionPlanRequest req)
        => PostAsync<SubscriptionPlanResponse>(_pay + "/subscription-plans", req);

    public Task<SubscriptionPlanResponse?> UpdateSubscriptionPlanAsync(int id, UpdateSubscriptionPlanRequest req)
        => PutAsync<SubscriptionPlanResponse>(_pay + $"/subscription-plans/{id}", req);

    public Task DeleteSubscriptionPlanAsync(int id)
        => DeleteAsync(_pay + $"/subscription-plans/{id}");

    // ── Pay › Subscriptions ───────────────────────────────────────────────────

    public async Task<PaginatedResult<SubscriptionResponse>> GetSubscriptionsAsync(int page = 1, int pageSize = 25)
        => (await GetAsync<PaginatedResult<SubscriptionResponse>>(
                _pay + $"/subscriptions?page={page}&pageSize={pageSize}"))
           ?? new PaginatedResult<SubscriptionResponse>([], 0, null, false, page, pageSize);

    public Task<SubscriptionResponse?> GetSubscriptionAsync(Guid id)
        => GetAsync<SubscriptionResponse>(_pay + $"/subscriptions/{id}");

    public async Task<List<SubscriptionResponse>> GetSubscriptionsByUserAsync(int userId)
        => (await GetAsync<List<SubscriptionResponse>>(_pay + $"/subscriptions/by-user/{userId}")) ?? [];

    public async Task<PaginatedResult<SubscriptionResponse>> GetSubscriptionsByStatusAsync(string status, int page = 1, int pageSize = 25)
        => (await GetAsync<PaginatedResult<SubscriptionResponse>>(
                _pay + $"/subscriptions/status/{Uri.EscapeDataString(status)}?page={page}&pageSize={pageSize}"))
           ?? new PaginatedResult<SubscriptionResponse>([], 0, null, false, page, pageSize);

    public Task<CheckSubscriptionAccessResponse?> CheckSubscriptionAccessAsync(string subscriptionName, string? status = null)
    {
        var url = _pay + $"/subscriptions/check-access?subscription_name={Uri.EscapeDataString(subscriptionName)}";
        if (!string.IsNullOrEmpty(status)) url += $"&status={Uri.EscapeDataString(status)}";
        return GetAsync<CheckSubscriptionAccessResponse>(url);
    }

    public Task<CreateSubscriptionResponse> CreateSubscriptionAsync(CreateSubscriptionRequest req)
        => PostAsync<CreateSubscriptionResponse>(_pay + "/subscriptions", req);

    public Task<JsonObject> CancelSubscriptionAsync(Guid id)
        => PostAsync<JsonObject>(_pay + $"/subscriptions/{id}/cancel", new { });

    public Task<JsonObject> ResumeSubscriptionAsync(Guid id)
        => PostAsync<JsonObject>(_pay + $"/subscriptions/{id}/resume", new { });

    // ── Pay › Apple IAP credentials ───────────────────────────────────────────

    public Task<AppleIapCredentialsResponse?> GetAppleIapCredentialsAsync()
        => GetAsync<AppleIapCredentialsResponse>(_pay + "/apple-iap/credentials");

    public Task<AppleIapCredentialsResponse?> UpdateAppleIapCredentialsAsync(UpdateAppleIapCredentialsRequest req)
        => PutAsync<AppleIapCredentialsResponse>(_pay + "/apple-iap/credentials", req);

    // ── Pay › Entitlement / payment options ───────────────────────────────────

    public Task<SubscriptionEntitlementResponse?> GetEntitlementAsync()
        => GetAsync<SubscriptionEntitlementResponse>(_pay + "/subscriptions/me/entitlement");

    /// <summary>Returns the raw object so newly-added response fields print without a CLI release.</summary>
    public async Task<JsonObject> GetPaymentOptionsAsync(string platform, string? storefront = null)
    {
        var url = _pay + $"/payment-options?platform={Uri.EscapeDataString(platform)}";
        if (!string.IsNullOrEmpty(storefront)) url += $"&storefront={Uri.EscapeDataString(storefront)}";
        return (await GetAsync<JsonObject>(url)) ?? new JsonObject();
    }

    // ── Pay › Apple receipt verify ────────────────────────────────────────────

    public Task<AppleVerifyResponse> VerifyAppleTransactionAsync(AppleVerifyRequest req)
        => PostAsync<AppleVerifyResponse>(_pay + "/subscriptions/apple/verify", req);

    // ── Pay › Subscription history + admin recovery ───────────────────────────

    public async Task<List<SubscriptionEventResponse>> GetSubscriptionEventsAsync(Guid id)
        => (await GetAsync<List<SubscriptionEventResponse>>(_pay + $"/subscriptions/{id}/events")) ?? [];

    public Task AdminDeleteSubscriptionAsync(Guid id)
        => DeleteAsync(_pay + $"/subscriptions/{id}/admin");

    /// <summary>Force a subscription's status (e.g. "expired") for recovery, keeping the record.</summary>
    public Task AdminSetSubscriptionStatusAsync(Guid id, string status, bool clearPeriod)
        => PostVoidAsync(_pay + $"/subscriptions/{id}/admin/status", new AdminSetStatusRequest(status, clearPeriod));

    public Task AdminForceExpireSubscriptionAsync(Guid id)
        => AdminSetSubscriptionStatusAsync(id, "expired", clearPeriod: true);

    public Task AdminRelinkSubscriptionAsync(Guid id, int toUserId)
        => PostVoidAsync(_pay + $"/subscriptions/{id}/admin/relink", new AdminRelinkRequest(toUserId));

    public Task<JsonObject> AdminResyncSubscriptionAsync(Guid id)
        => PostAsync<JsonObject>(_pay + $"/subscriptions/{id}/admin/resync", new { });

    // ── Pay › Offers (admin) ──────────────────────────────────────────────────

    public async Task<List<OfferResponse>> GetOffersAsync()
        => (await GetAsync<List<OfferResponse>>(_pay + "/offers")) ?? [];

    public Task<OfferResponse?> GetOfferAsync(Guid id)
        => GetAsync<OfferResponse>(_pay + $"/offers/{id}");

    public Task<OfferResponse> CreateOfferAsync(CreateOfferRequest req)
        => PostAsync<OfferResponse>(_pay + "/offers", req);

    public Task<OfferResponse?> UpdateOfferAsync(Guid id, UpdateOfferRequest req)
        => PutAsync<OfferResponse>(_pay + $"/offers/{id}", req);

    /// <summary>No dedicated route — status changes go through the offer PUT.</summary>
    public Task<OfferResponse?> SetOfferStatusAsync(Guid id, string status)
        => UpdateOfferAsync(id, new UpdateOfferRequest(Status: status));

    public Task<DeleteOfferResponse?> DeleteOfferAsync(Guid id)
        => DeleteAsync<DeleteOfferResponse>(_pay + $"/offers/{id}");

    public async Task<List<OfferCodeResponse>> GetOfferCodesAsync(Guid id)
        => (await GetAsync<List<OfferCodeResponse>>(_pay + $"/offers/{id}/codes")) ?? [];

    public Task<OfferCodeResponse> CreateOfferCodeAsync(Guid id, CreateOfferCodeRequest req)
        => PostAsync<OfferCodeResponse>(_pay + $"/offers/{id}/codes", req);

    public async Task<List<OfferRedemptionResponse>> GetOfferRedemptionsAsync(Guid id, int page = 1, int pageSize = 50)
        => (await GetAsync<List<OfferRedemptionResponse>>(
                _pay + $"/offers/{id}/redemptions?page={page}&pageSize={pageSize}")) ?? [];

    /// <summary>Admin lookup of a user's personal/referral code (lazily generated server-side).</summary>
    public Task<PersonalCodeResponse?> GetUserCodeAsync(int userId)
        => GetAsync<PersonalCodeResponse>(_pay + $"/offers/users/{userId}/code");

    // ── Token refresh (unauthenticated — called before building a client) ─────

    /// <summary>
    /// Exchanges a saved refresh token for a new access token.
    /// Returns null when the server rejects the token — caller should prompt re-login.
    /// </summary>
    public static async Task<LoginResponse?> RefreshTokenAsync(string baseUrl, string orgId, string refreshToken)
    {
        using var http = new HttpClient();
        return await RefreshTokenAsync(baseUrl, orgId, refreshToken, http);
    }

    /// <summary>Internal overload — accepts an injected HttpClient for unit testing.</summary>
    internal static async Task<LoginResponse?> RefreshTokenAsync(
        string baseUrl, string orgId, string refreshToken, HttpClient http)
    {
        var body = JsonSerializer.Serialize(new { token = refreshToken }, JsonOpts);
        var content = new StringContent(body, Encoding.UTF8, "application/json");
        var url = $"{baseUrl.TrimEnd('/')}/org/{orgId}/auth/v1/refresh";
        var r = await http.PostAsync(url, content);
        if (!r.IsSuccessStatusCode) return null;
        var raw = await r.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            var response = JsonSerializer.Deserialize<LoginResponse>(raw, JsonOpts);
            return response is null || string.IsNullOrWhiteSpace(response.AccessToken)
                ? null
                : response;
        }
        catch (JsonException) { return null; }
    }

    // ── Secrets ───────────────────────────────────────────────────────────────

    public async Task<List<SecretResponse>> GetSecretsAsync()
        => (await GetAsync<List<SecretResponse>>(_org + "/secrets")) ?? [];

    public Task<SecretResponse> CreateSecretAsync(CreateSecretRequest req)
        => PostAsync<SecretResponse>(_org + "/secrets", req);

    public Task<SecretResponse?> UpdateSecretAsync(string key, UpdateSecretRequest req)
        => PutAsync<SecretResponse>(_org + $"/secrets/{Seg(key)}", req);

    public Task DeleteSecretAsync(string key)
        => DeleteAsync(_org + $"/secrets/{Seg(key)}");

    // ── OAuth / Social Auth ───────────────────────────────────────────────────

    public Task<GoogleOAuthSettings?> GetGoogleOAuthAsync()
        => GetAsync<GoogleOAuthSettings>(_org + "/integrations/oauth/google");

    public Task PutGoogleOAuthAsync(UpdateGoogleOAuthRequest req)
        => PutVoidAsync(_org + "/integrations/oauth/google", req);

    // ── Menus ─────────────────────────────────────────────────────────────────

    public async Task<List<MenuResponse>> GetMenusAsync()
        => (await GetAsync<List<MenuResponse>>(_org + "/menus")) ?? [];

    public Task<MenuResponse?> GetMenuAsync(int menuId)
        => GetAsync<MenuResponse>(_org + $"/menus/{menuId}");

    public Task<MenuResponse> CreateMenuAsync(CreateMenuRequest req)
        => PostAsync<MenuResponse>(_org + "/menus", req);

    public Task<MenuItemResponse> CreateMenuItemAsync(int menuId, CreateMenuItemRequest req)
        => PostAsync<MenuItemResponse>(_org + $"/menus/{menuId}/items", req);

    public Task UpdateMenuAsync(int menuId, CreateMenuRequest req)
        => PutVoidAsync(_org + $"/menus/{menuId}", req);

    public Task UpdateMenuItemAsync(int menuId, int itemId, CreateMenuItemRequest req)
        => PutVoidAsync(_org + $"/menus/{menuId}/items/{itemId}", req);

    public Task DeleteMenuAsync(int menuId)
        => DeleteAsync(_org + $"/menus/{menuId}");

    public Task DeleteMenuItemAsync(int menuId, int itemId)
        => DeleteAsync(_org + $"/menus/{menuId}/items/{itemId}");

    public Task ReorderMenusAsync(IReadOnlyList<ReorderMenuRequest> order)
        => PutVoidAsync(_org + "/menus/reorder", order);

    public Task ReorderMenuItemsAsync(int menuId, IReadOnlyList<ReorderMenuItemRequest> order)
        => PutVoidAsync(_org + $"/menus/{menuId}/items/reorder", order);

    // ── Tenant / Organisation Settings ────────────────────────────────────────

    public Task<TenantResponse?> GetTenantAsync()
        => GetAsync<TenantResponse>(BaseUrl + $"/org/{OrgId}");

    public Task<TenantResponse?> UpdateTenantAsync(UpdateTenantRequest req)
        => PutAsync<TenantResponse>(BaseUrl + $"/org/{OrgId}", req);

    public Task ClearCorsCacheAsync()
        => PostVoidAsync(BaseUrl + $"/org/{OrgId}/cors/clear-cache");
}
