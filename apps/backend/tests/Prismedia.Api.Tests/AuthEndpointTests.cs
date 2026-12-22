using Microsoft.Extensions.DependencyInjection;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Prismedia.Infrastructure.Serialization;
using Prismedia.Contracts.Security;
using Prismedia.Contracts.System;
using Prismedia.Domain.Entities;

namespace Prismedia.Api.Tests;

public sealed class AuthEndpointTests {
    // Codec enums (UserResponse.Role) serialize as their string code; the client needs the
    // same converter to round-trip the typed DTOs.
    private static readonly JsonSerializerOptions CodecJson =
        new(JsonSerializerDefaults.Web) { Converters = { new CodecJsonConverterFactory() } };

    [Fact]
    public async Task SetupStatusIsPublicAndCompleteWhenAdminExists() {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var status = await client.GetFromJsonAsync<SetupStatusResponse>("/api/auth/setup-status");

        Assert.NotNull(status);
        Assert.False(status.NeedsSetup);
        Assert.True(status.HasUsers);
    }

    [Fact]
    public async Task SetupIsRejectedOnceAnAdminExists() {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            "/api/auth/setup",
            new CreateFirstAdminRequest("intruder", "intruder-password"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ApiProblem>();
        Assert.Equal(ApiProblemCodes.SetupAlreadyCompleted, problem!.Code);
    }

    [Fact]
    public async Task LoginIssuesSessionCookieAndBearerToken() {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

        using var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(TestAuth.Username, TestAuth.Password));

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<LoginResponse>(CodecJson);
        Assert.NotNull(body);
        Assert.False(string.IsNullOrWhiteSpace(body.AccessToken));
        Assert.Equal(UserRole.Admin, body.User.Role);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), value =>
            value.StartsWith("prismedia-session=", StringComparison.Ordinal));
        Assert.Contains("HttpOnly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SameSite=Lax", cookie, StringComparison.OrdinalIgnoreCase);

        // The returned bearer token authenticates API calls (native client path).
        using var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        meRequest.Headers.Authorization = new("Bearer", body.AccessToken);
        using var meResponse = await client.SendAsync(meRequest);
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
    }

    [Fact]
    public async Task LoginRejectsWrongPasswordWithInvalidCredentials() {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(TestAuth.Username, "wrong-password"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ApiProblem>();
        Assert.Equal(ApiProblemCodes.InvalidCredentials, problem!.Code);
    }

    [Fact]
    public async Task RepeatedFailedLoginsAreThrottled() {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        HttpResponseMessage? response = null;

        for (var i = 0; i < 9; i++) {
            response?.Dispose();
            response = await client.PostAsJsonAsync(
                "/api/auth/login",
                new LoginRequest(TestAuth.Username, $"bad-password-{i}"));
        }

        using (response) {
            Assert.Equal(HttpStatusCode.TooManyRequests, response!.StatusCode);
        }
    }

    [Fact]
    public async Task LogoutInvalidatesTheSession() {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var loginResponse = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(TestAuth.Username, TestAuth.Password));
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>(CodecJson);

        using var logoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        logoutRequest.Headers.Authorization = new("Bearer", login!.AccessToken);
        using var logoutResponse = await client.SendAsync(logoutRequest);
        Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);

        using var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        meRequest.Headers.Authorization = new("Bearer", login.AccessToken);
        using var meResponse = await client.SendAsync(meRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, meResponse.StatusCode);
    }

    [Fact]
    public async Task OwnSessionsCanBeListedAndRevoked() {
        using var factory = CreateFactory();
        using var client = factory.CreateAuthenticatedClient();
        using var otherLogin = await factory.CreateClient().PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(TestAuth.Username, TestAuth.Password, Client: "Other Device"));
        otherLogin.EnsureSuccessStatusCode();

        var sessions = await client.GetFromJsonAsync<UserSessionsResponse>("/api/auth/sessions");
        Assert.NotNull(sessions);
        Assert.True(sessions.Items.Count >= 2);
        Assert.Contains(sessions.Items, session => session.IsCurrent);
        var other = sessions.Items.First(session => !session.IsCurrent);

        using var revokeResponse = await client.DeleteAsync($"/api/auth/sessions/{other.Id:D}");
        Assert.Equal(HttpStatusCode.NoContent, revokeResponse.StatusCode);
        var after = await client.GetFromJsonAsync<UserSessionsResponse>("/api/auth/sessions");
        Assert.DoesNotContain(after!.Items, session => session.Id == other.Id);
    }

    [Fact]
    public async Task DeviceCleanupIsOptInAndRejectsInvalidPeriods() {
        using var factory = CreateFactory();
        using var client = factory.CreateAuthenticatedClient();
        const string path = "/api/auth/sessions/cleanup";
        var devices = await client.GetFromJsonAsync<UserSessionsResponse>("/api/auth/sessions");
        Assert.Equal(new DeviceCleanupSettings(false, 60), devices!.DeviceCleanup);
        var settings = new DeviceCleanupSettings(true, 30);
        using var saved = await client.PutAsJsonAsync(path, settings);
        saved.EnsureSuccessStatusCode();
        Assert.Equal(settings, (await saved.Content.ReadFromJsonAsync<UserSessionsResponse>())!.DeviceCleanup);

        foreach (var days in new[] { 0, 91 }) {
            using var invalid = await client.PutAsJsonAsync(path, settings with { Days = days });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        var updated = await client.GetFromJsonAsync<UserSessionsResponse>("/api/auth/sessions");
        Assert.Equal(settings, updated!.DeviceCleanup);
        Assert.Contains(updated.Items, device => device.IsCurrent);
    }

    [Fact]
    public async Task ProfileDisplayNameCanBeUpdated() {
        using var factory = CreateFactory();
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PatchAsJsonAsync(
            "/api/auth/me",
            new UpdateOwnProfileRequest("The Librarian"));

        response.EnsureSuccessStatusCode();
        var user = await response.Content.ReadFromJsonAsync<UserResponse>(CodecJson);
        Assert.Equal("The Librarian", user!.DisplayName);
    }

    [Fact]
    public async Task UserAdminCrudWorksAndEnforcesGuards() {
        using var factory = CreateFactory();
        using var admin = factory.CreateAuthenticatedClient();

        // Create a member.
        using var createResponse = await admin.PostAsJsonAsync(
            "/api/users",
            new UserCreateRequest(
                "alice",
                "alice-password",
                "Alice",
                AllowNsfw: false,
                CanCreateLibraries: true,
                CanRequestContent: true),
            CodecJson);
        createResponse.EnsureSuccessStatusCode();
        var alice = await createResponse.Content.ReadFromJsonAsync<UserResponse>(CodecJson);
        Assert.Equal(UserRole.Member, alice!.Role);
        Assert.True(alice.CanCreateLibraries);
        Assert.True(alice.CanRequestContent);

        // Members cannot reach user administration.
        using var memberClient = factory.CreateClient();
        using var memberLogin = await memberClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("alice", "alice-password"));
        var memberAuth = await memberLogin.Content.ReadFromJsonAsync<LoginResponse>(CodecJson);
        using var forbiddenRequest = new HttpRequestMessage(HttpMethod.Get, "/api/users");
        forbiddenRequest.Headers.Authorization = new("Bearer", memberAuth!.AccessToken);
        using var forbiddenResponse = await memberClient.SendAsync(forbiddenRequest);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenResponse.StatusCode);
        var forbiddenProblem = await forbiddenResponse.Content.ReadFromJsonAsync<ApiProblem>();
        Assert.Equal(ApiProblemCodes.AdminRequired, forbiddenProblem!.Code);

        // Admin resets the member's password; their session dies.
        using var resetResponse = await admin.PostAsJsonAsync(
            $"/api/users/{alice.Id:D}/password",
            new AdminSetPasswordRequest("alice-new-password"));
        Assert.Equal(HttpStatusCode.NoContent, resetResponse.StatusCode);
        using var deadRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        deadRequest.Headers.Authorization = new("Bearer", memberAuth.AccessToken);
        using var deadResponse = await memberClient.SendAsync(deadRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, deadResponse.StatusCode);

        // The last enabled admin cannot be demoted or deleted.
        var users = await admin.GetFromJsonAsync<UsersResponse>("/api/users", CodecJson);
        var adminUser = users!.Items.Single(user => user.Role == UserRole.Admin);
        using var demoteResponse = await admin.PatchAsJsonAsync(
            $"/api/users/{adminUser.Id:D}",
            new UserUpdateRequest(Role: UserRole.Member), CodecJson);
        Assert.Equal(HttpStatusCode.Conflict, demoteResponse.StatusCode);
        using var deleteAdminResponse = await admin.DeleteAsync($"/api/users/{adminUser.Id:D}");
        Assert.Equal(HttpStatusCode.Conflict, deleteAdminResponse.StatusCode);

        // Deleting the member works.
        using var deleteResponse = await admin.DeleteAsync($"/api/users/{alice.Id:D}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        // Duplicate usernames are rejected.
        using var duplicateResponse = await admin.PostAsJsonAsync(
            "/api/users",
            new UserCreateRequest(TestAuth.Username, "whatever-password"), CodecJson);
        Assert.Equal(HttpStatusCode.BadRequest, duplicateResponse.StatusCode);

        // Weak passwords are rejected.
        using var weakResponse = await admin.PostAsJsonAsync(
            "/api/users",
            new UserCreateRequest("bob", "short"), CodecJson);
        Assert.Equal(HttpStatusCode.BadRequest, weakResponse.StatusCode);
        var weakProblem = await weakResponse.Content.ReadFromJsonAsync<ApiProblem>();
        Assert.Equal(ApiProblemCodes.PasswordInvalid, weakProblem!.Code);
    }

    [Theory]
    [InlineData("/api/jobs")]
    [InlineData("/api/series-optimization/00000000-0000-0000-0000-000000000001/assessment")]
    [InlineData("/api/settings")]
    [InlineData("/api/files/detail?rootId=00000000-0000-0000-0000-000000000001")]
    [InlineData("/api/identify/queue")]
    [InlineData("/api/photo-backup/libraries")]
    public async Task AdminSurfacesRejectMembersWithForbidden(string path) {
        using var factory = CreateFactory();
        using var admin = factory.CreateAuthenticatedClient();
        using var createResponse = await admin.PostAsJsonAsync(
            "/api/users",
            new UserCreateRequest("member", "member-password"), CodecJson);
        createResponse.EnsureSuccessStatusCode();

        using var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("member", "member-password"));
        var auth = await login.Content.ReadFromJsonAsync<LoginResponse>(CodecJson);

        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new("Bearer", auth!.AccessToken);
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AssistantUploadUsesRawChunksAndSupportsCancellation() {
        var folder = Directory.CreateTempSubdirectory();
        try {
            using var factory = CreateFactory().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton(new Infrastructure.Assistant.AssistantStagingArea(folder.FullName, TimeProvider.System))));
            using var admin = factory.CreateAuthenticatedClient();
            using var created = await admin.PostAsJsonAsync("/api/assistant/attachments", new StartAssistantUpload("screenshot.png", 4));
            created.EnsureSuccessStatusCode();
            var upload = await created.Content.ReadFromJsonAsync<AssistantUpload>();
            Assert.NotNull(upload);
            var path = $"/api/assistant/attachments/{upload.Id}";
            using var chunk = new ByteArrayContent([1, 2, 3, 4]);
            chunk.Headers.ContentType = new("application/octet-stream");
            using var response = await admin.PutAsync(path + "?offset=0", chunk);
            response.EnsureSuccessStatusCode();
            Assert.Equal(4, (await response.Content.ReadFromJsonAsync<AssistantUpload>())!.Received);
            using var cancelled = await admin.DeleteAsync(path);
            Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
            Assert.Empty(folder.GetFiles("*", SearchOption.AllDirectories));
        } finally { folder.Delete(true); }
    }

    [Fact]
    public async Task AssistantCatalogLeavesCredentialsAndPreferenceValuesOutOfGenericCommands() {
        using var factory = CreateFactory();
        using var admin = factory.CreateAuthenticatedClient();
        var catalog = await admin.GetFromJsonAsync<AssistantAppActionCatalog>("/api/assistant/app-actions");
        Assert.NotNull(catalog);
        Assert.Contains(catalog.Actions, action => action.Route == "/api/entities/{id}" && action.Method == HttpMethod.Patch.Method && action.AdminOnly);
        Assert.Contains(catalog.Actions, action => action.Route == "/api/settings/transcode-cache");
        Assert.Contains(catalog.Actions, action => action.Id == SeriesOptimizationService.ConfigureOperation
            && action.AdminOnly && action.BodySchema is not null);
        // Lookups run without approval whatever their method. Committing a request has its own reviewed card.
        Assert.All(catalog.Actions.Where(action => action.Method == HttpMethod.Get.Method), action => Assert.True(action.ReadOnly));
        Assert.Contains(catalog.Actions, action => action.Route == "/api/requests/review" && action is { ReadOnly: true, NeedsRequestPermission: true });
        Assert.DoesNotContain(catalog.Actions, action => action.Route is "/api/requests/commit" or "/api/requests/commit-reviewed");
        Assert.DoesNotContain(catalog.Actions, action => action.ReadOnly && action.Method != HttpMethod.Get.Method && action.Method != HttpMethod.Post.Method);
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<AssistantProviderTitleRequest>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<OptimizeEpisodesSkill>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IEpisodeRecovery>());
        Assert.DoesNotContain(catalog.Actions, action => action.Route.TrimEnd('/') is "/api/settings" or "/api/settings/{key}"
            or "/api/settings/library" or "/api/settings/values" or "/api/users/{userId}/password"
            || action.Route == "/api/users" && action.Method == HttpMethod.Post.Method);
    }

    [Fact]
    public async Task MemberReadableRequestInputsDoNotOpenAdministrativeMutations() {
        using var factory = CreateFactory();
        using var admin = factory.CreateAuthenticatedClient();
        using var createResponse = await admin.PostAsJsonAsync(
            "/api/users",
            new UserCreateRequest("request-member", "member-password"), CodecJson);
        createResponse.EnsureSuccessStatusCode();

        using var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("request-member", "member-password"));
        var auth = await login.Content.ReadFromJsonAsync<LoginResponse>(CodecJson);
        client.DefaultRequestHeaders.Authorization = new("Bearer", auth!.AccessToken);

        // Neither generic metadata route may let a member bypass the kind-specific admin check.
        foreach (var route in new[] { $"/api/entities/{Guid.NewGuid()}", $"/api/entities/{EntityKind.Movie.ToCode()}/{Guid.NewGuid()}" }) {
            using var edit = await client.PatchAsJsonAsync(route, new { fields = Array.Empty<string>(), patch = new { } });
            Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);
            Assert.Equal(ApiProblemCodes.AdminRequired, (await edit.Content.ReadFromJsonAsync<ApiProblem>())!.Code);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/assistant/chatgpt")).StatusCode);
        using var plans = await client.GetAsync("/api/series-optimization/");
        Assert.Equal(HttpStatusCode.Forbidden, plans.StatusCode);

        using var removePlugin = await client.DeleteAsync("/api/plugins/not-installed");
        using var removeProfile = await client.DeleteAsync(
            $"/api/acquisitions/profiles/{Guid.NewGuid():D}");

        Assert.Equal(HttpStatusCode.Forbidden, removePlugin.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, removeProfile.StatusCode);
    }

    [Fact]
    public async Task ChatGptBehindTlsProxyChecksTheBrowserOriginAndRejectsReplayedDenials() {
        var folder = Directory.CreateTempSubdirectory();
        try {
            using var factory = CreateFactory().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton(new Infrastructure.Assistant.ChatGptVault(folder.FullName,
                    new Infrastructure.Security.ProviderCredentialProtector(folder.FullName)))));
            using var client = factory.CreateAuthenticatedClient();
            const string root = "http://media.example.org/api/assistant/chatgpt";
            var request = new ChatGptStart(null, new(true, false, false, false, false));
            client.DefaultRequestHeaders.Add("Origin", "https://media.example.org");
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(root + "/start", request)).StatusCode);
            client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(root.Replace("media.", "other.") + "/start", request)).StatusCode);
            var result = await client.PostAsJsonAsync(root + "/start", request);
            result.EnsureSuccessStatusCode();
            var redirect = (await result.Content.ReadFromJsonAsync<ChatGptAuthorization>())!.AuthorizationUrl;
            var query = System.Web.HttpUtility.ParseQueryString(new Uri(redirect).Query);
            var finish = new ChatGptFinish(CallbackUrl: query["redirect_uri"] + "?state=" + query["state"] + "&error=access_denied");
            var denied = await client.PostAsJsonAsync(root + "/finish", finish);
            Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
            Assert.Contains("declined", await denied.Content.ReadAsStringAsync());
            var replay = await client.PostAsJsonAsync(root + "/finish", finish);
            Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
            Assert.DoesNotContain("declined", await replay.Content.ReadAsStringAsync());
        } finally { folder.Delete(true); }
    }

    [Fact]
    public async Task ChatGptCallbackReturnsOnlyAOneTimeReceiptToTheStartingOrigin() {
        var folder = Directory.CreateTempSubdirectory();
        try {
            using var factory = CreateFactory().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton(new Infrastructure.Assistant.ChatGptVault(folder.FullName,
                    new Infrastructure.Security.ProviderCredentialProtector(folder.FullName)))));
            using var client = factory.CreateAuthenticatedClient();
            using var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            const string start = "http://localhost:8008/api/assistant/chatgpt/start";
            var request = new ChatGptStart(null, new(true, false, false, false, false));
            Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsJsonAsync(start, request)).StatusCode);
            var result = await client.PostAsJsonAsync(start, request);
            result.EnsureSuccessStatusCode();
            var redirect = (await result.Content.ReadFromJsonAsync<ChatGptAuthorization>())!.AuthorizationUrl;
            var query = System.Web.HttpUtility.ParseQueryString(new Uri(redirect).Query);
            var callback = query["redirect_uri"] + "?state=" + query["state"] + "&error=access_denied";
            var response = await browser.GetAsync(callback);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            var target = response.Headers.Location!;
            Assert.Equal("http://localhost:8008/settings/assistant", target.GetLeftPart(UriPartial.Path));
            Assert.StartsWith("#chatgpt=", target.Fragment);
            Assert.Equal(HttpStatusCode.BadRequest, (await browser.GetAsync(callback)).StatusCode);
            var receipt = new ChatGptFinish(target.Fragment.Split('=')[1]);
            const string finish = "/api/assistant/chatgpt/finish";
            Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsJsonAsync(finish, receipt)).StatusCode);
            var denied = await client.PostAsJsonAsync(finish, receipt);
            Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
            Assert.Contains("declined", await denied.Content.ReadAsStringAsync());
        } finally { folder.Delete(true); }
    }

    [Fact]
    public async Task DisabledAssistantAllowsCapabilityReadButBlocksChatAndProviderAccess() {
        using var factory = CreateFactory().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IAssistantAvailability>(new Availability(false))));
        using var client = factory.CreateAuthenticatedClient();
        Assert.False((await client.GetFromJsonAsync<AssistantAvailability>("/api/assistant/availability"))!.Enabled);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/series-optimization/{Guid.NewGuid()}/assessment")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/assistant/providers")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/assistant/chatgpt")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/assistant/conversations")).StatusCode);
    }

    private sealed class Availability(bool enabled) : IAssistantAvailability {
        public Task<bool> EnabledAsync(CancellationToken token) => Task.FromResult(enabled);
        public Task<AssistantAvailability> ReadAsync(CancellationToken token) => Task.FromResult(new AssistantAvailability(enabled, false));
    }

    private static WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>().WithTestAuth().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IAssistantAvailability>(new Availability(true))));
}
