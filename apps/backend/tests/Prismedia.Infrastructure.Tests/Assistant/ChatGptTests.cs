using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Assistant;
using Prismedia.Infrastructure.Security;

namespace Prismedia.Infrastructure.Tests.Assistant;

public sealed class ChatGptTests {
    private static readonly ChatGptPermissions Interactive = new(true, false, false, false, false);

    [Fact]
    public async Task HttpsReturnIsBoundToTheExactCallbackOriginSessionAndAttempt() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var owner = TestUserContext.Admin();
        var folder = Directory.CreateTempSubdirectory();
        try {
            using var wire = new OpenAiFixture();
            var vault = new ChatGptVault(folder.FullName, new ProviderCredentialProtector(folder.FullName));
            var states = new ChatGptSignIns(TimeProvider.System);
            var connection = new ChatGptConnection(db, owner, vault, states, wire, TimeProvider.System);
            var origin = new Uri("https://media.example.org");
            db.Users.Add(new() { Id = owner.UserId, Username = "owner", NormalizedUsername = "OWNER", Role = UserRole.Admin });
            db.Users.Add(new() { Id = Guid.NewGuid(), Username = "member", NormalizedUsername = "MEMBER" });
            await db.SaveChangesAsync();
            var request = new ChatGptStart(null, Interactive with { AllowAutomation = true });
            var member = new ChatGptConnection(db, TestUserContext.Member(), vault, states, wire, TimeProvider.System);
            await Assert.ThrowsAsync<AssistantRunException>(() => member.StartAsync(request, origin, default));
            var start = await connection.StartAsync(request, origin, default);
            var query = HttpUtility.ParseQueryString(new Uri(start.AuthorizationUrl).Query);
            var callback = new Uri(query["redirect_uri"]!);
            Assert.Equal("http://127.0.0.1:" + callback.Port + IChatGptConnection.Callback, callback.AbsoluteUri);
            Assert.InRange(callback.Port, 49152, 65535);
            wire.Nonce = query["nonce"]!;
            wire.ExpectedCallback = callback.AbsoluteUri;
            var state = query["state"]!;
            var value = $"{callback}?state={state}&code=one-time&client_id=issued";
            Assert.Null(connection.Receive(state, "wrong", "issued", false, 443));
            Assert.Throws<AssistantRunException>(() => states.TakeReturn(value, origin, owner.UserId, Guid.NewGuid()));
            Assert.Throws<AssistantRunException>(() => states.TakeReturn(value, origin, Guid.NewGuid(), owner.SessionId));
            Assert.Throws<AssistantRunException>(() => states.TakeReturn(value, new Uri("https://other.example.org"), owner.UserId, owner.SessionId));
            foreach (var invalid in new[] { value.Replace("127.0.0.1", "example.org"), value.Replace(state, "invalid"),
                value + "&code=other", value + "&state=other", value + "#test", value.Replace(callback.Port.ToString(), "8008") }) {
                await Assert.ThrowsAsync<AssistantRunException>(() => connection.FinishAsync(new(CallbackUrl: invalid), default, origin));
            }
            var finish = new ChatGptFinish(CallbackUrl: value);
            await connection.FinishAsync(finish, default, origin);
            Assert.True(Assert.Single(await connection.ListAsync(default)).Connected);
            await Assert.ThrowsAsync<AssistantRunException>(() => connection.FinishAsync(finish, default, origin));
        } finally { folder.Delete(true); }
    }

    [Fact]
    public async Task LocalAuthorizationBindsSessionOwnerAndGrantAndNeverFallsBack() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var owner = TestUserContext.Admin();
        var folder = Directory.CreateTempSubdirectory();
        try {
            using var wire = new OpenAiFixture();
            var protector = new ProviderCredentialProtector(folder.FullName);
            var vault = new ChatGptVault(folder.FullName, protector);
            var states = new ChatGptSignIns(TimeProvider.System);
            var connection = new ChatGptConnection(db, owner, vault, states, wire, TimeProvider.System);
            var store = new EfAssistantProviderStore(db, protector, TimeProvider.System, owner, connection);
            var local = new Uri("http://localhost:8008");
            await Assert.ThrowsAsync<AssistantRunException>(() => connection.StartAsync(new(null, Interactive), new Uri("http://example.org"), default));
            var start = await connection.StartAsync(new(null, Interactive), local, default);
            var query = HttpUtility.ParseQueryString(new Uri(start.AuthorizationUrl).Query);
            Assert.Equal("http://127.0.0.1:8008/auth/chatgpt/callback", query["redirect_uri"]);
            Assert.Equal(ChatGptProtocol.Register, query["client_id"]);
            Assert.Contains(ChatGptProtocol.Direct, query["scope"]);
            Assert.Equal("S256", query["code_challenge_method"]);
            wire.Nonce = query["nonce"]!;
            var state = query["state"]!;
            Assert.Null(connection.Receive(state, "code", "issued", false, 8009));
            var returned = connection.Receive(state, "code", "issued", false, 8008)!;
            Assert.Null(connection.Receive(state, "code", "issued", false, 8008));
            var receipt = new ChatGptFinish(returned.Fragment.Split('=')[1]);
            Assert.Throws<AssistantRunException>(() => states.Take(receipt.Receipt, owner.UserId, Guid.NewGuid()));
            var result = await connection.FinishAsync(receipt, default);
            await Assert.ThrowsAsync<AssistantRunException>(() => connection.FinishAsync(receipt, default));
            var id = result.ProviderId;
            var saved = Assert.Single(await connection.ListAsync(default));
            Assert.True(saved.Connected);
            Assert.Equal("tester@example.org", saved.Label);
            Assert.DoesNotContain("private-refresh", File.ReadAllText(Path.Combine(folder.FullName, "private", "chatgpt", id.ToString("N"))));
            var assignments = new EfAssistantModelAssignmentStore(db, TimeProvider.System, owner);
            await assignments.SaveAsync(new(AssistantModelRole.Chat, id, "model", null, null), default);
            Assert.Empty(await new EfAssistantModelAssignmentStore(db, TimeProvider.System, TestUserContext.Member()).ListAsync(default));
            Assert.NotNull(await store.ResolveAsync(AssistantModelRole.Chat, default));
            Assert.Null(await store.ResolveAsync(AssistantModelRole.Utility, default));
            var foreign = new EfAssistantProviderStore(db, protector, TimeProvider.System, TestUserContext.Admin(Guid.NewGuid()), connection);
            Assert.Empty(await foreign.ListAsync(default));
            Assert.Null(await foreign.GetConnectionAsync(id, default));
            Assert.False(await foreign.DeleteAsync(id, default));
            Assert.Null(await store.SaveAsync(id, new("change", AssistantProviderKind.OpenRouter, null, null, false, true,
                new HashSet<AssistantEgressCategory>()), default));

            var selection = new AssistantModelSelection(id, "model", null);
            Assert.Null(await store.ResolveAsync(AssistantModelRole.Background, selection, default));
            var catalog = new AssistantModelCatalog(store, wire, new(), TimeProvider.System, connection);
            var models = await catalog.GetAsync(id, true, default);
            var option = Assert.Single(models!.Models);
            Assert.Equal("model", option.Id);
            Assert.Null(option.PromptPricePerMillion);
            Assert.Contains(AssistantModelCapability.ImageInput.ToCode(), option.Capabilities);
            Assert.Equal("rotated", vault.Read(id)!.Grant!.Refresh);
            var model = (await store.ResolveAsync(AssistantModelRole.Chat, selection, default))!.Chat;
            var response = await model.StreamAsync(new("system", [new AssistantUserMessage("question")], []), default).ToListAsync();
            Assert.Equal("answer", Assert.IsType<AssistantTextDelta>(response[0]).Text);
            Assert.Equal(12, Assert.IsType<AssistantUsageUpdate>(response[1]).InputTokens);

            var admin = db.Users.Add(new() { Id = owner.UserId, Username = "owner", NormalizedUsername = "OWNER", Role = UserRole.Admin }).Entity;
            await db.SaveChangesAsync();
            var automation = Interactive with { AllowAutomation = true, Frames = true };
            await connection.UpdateAsync(id, automation, false, default);
            Assert.NotNull(await store.ResolveAsync(AssistantModelRole.Background, selection, default));
            await connection.FailureAsync(id, "subscription_sharing_usage_limit_exceeded", 429);
            Assert.True(Assert.Single(await connection.ListAsync(default)).Paused);
            Assert.NotNull((await catalog.GetAsync(id, true, default))!.Error);
            db.Users.Add(new() { Id = Guid.NewGuid(), Username = "second", NormalizedUsername = "SECOND", Enabled = true });
            await db.SaveChangesAsync();
            await connection.UpdateAsync(id, automation, true, default);
            await assignments.SaveAsync(new(AssistantModelRole.Background, id, "model", null, null), default);
            var availability = new EfAssistantAvailability(db, owner);
            Assert.True((await availability.ReadAsync(default)).UpgradeReady);
            Assert.Null(await foreign.ResolveAsync(AssistantModelRole.Background, default));
            var background = (await store.ResolveAsync(AssistantModelRole.Background, default))!.Chat;
            var question = new AssistantModelRequest("system", [new AssistantUserMessage("question")], []);
            Assert.NotEmpty(await background.StreamAsync(question, default).ToListAsync());
            admin.Role = UserRole.Member;
            await db.SaveChangesAsync();
            Assert.False((await availability.ReadAsync(default)).UpgradeReady);
            await Assert.ThrowsAsync<AssistantRunException>(() => connection.UpdateAsync(id, automation, true, default));
            await Assert.ThrowsAsync<AssistantRunException>(async () => await background.StreamAsync(question, default).ToListAsync());
            admin.Role = UserRole.Admin;
            await db.SaveChangesAsync();
            await connection.UpdateAsync(id, Interactive, true, default);
            Assert.False((await availability.ReadAsync(default)).UpgradeReady);
            Assert.False(Assert.Single(await connection.ListAsync(default)).Paused);
            await connection.DisconnectAsync(id, default);
            Assert.True(wire.Revoked);
            Assert.Null(vault.Read(id)!.Grant);
            Assert.Null(await store.ResolveAsync(AssistantModelRole.Chat, selection, default));
            Assert.Null(await store.ResolveAsync(AssistantModelRole.Chat, default));
            var again = await connection.StartAsync(new(id, Interactive), local, default);
            var next = HttpUtility.ParseQueryString(new Uri(again.AuthorizationUrl).Query);
            Assert.Equal("issued", next["client_id"]);
            Assert.Equal(query["ext_agent_host_id"], next["ext_agent_host_id"]);
            Assert.Null(next["agent_name_hint"]);
            var wrongNonce = connection.Receive(next["state"]!, "code", null, false, 8008)!;
            await Assert.ThrowsAsync<AssistantRunException>(() => connection.FinishAsync(new(wrongNonce.Fragment.Split('=')[1]), default));
            Assert.Null(vault.Read(id)!.Grant);
            var retry = await connection.StartAsync(new(id, Interactive), local, default);
            next = HttpUtility.ParseQueryString(new Uri(retry.AuthorizationUrl).Query);
            var invalid = connection.Receive(next["state"]!, "code", "other", false, 8008)!;
            await Assert.ThrowsAsync<AssistantRunException>(() => connection.FinishAsync(new(invalid.Fragment.Split('=')[1]), default));
        } finally { folder.Delete(true); }
    }

    [Fact]
    public async Task OnlyTerminalSuccessReleasesToolsAndHistoryReplaysInNamespace() {
        const string call = """{"type":"function_call","namespace":"prismedia","call_id":"abc","name":"lookup","arguments":"{}"}""";
        static MemoryStream Stream(string events) => new(Encoding.UTF8.GetBytes(events));
        static Task<AssistantRunException> Fail(string? code) => Task.FromResult(new AssistantRunException(code ?? "unknown"));
        var partial = "data: {\"type\":\"response.output_item.done\",\"item\":" + call + "}\n\n";
        var failed = partial + "data: {\"type\":\"response.failed\",\"response\":{\"error\":{\"code\":\"limit\"}}}\n\n";
        await Assert.ThrowsAsync<AssistantRunException>(async () => await ChatGptModel.ReadAsync(Stream(partial), Fail, default).ToListAsync());
        var error = await Assert.ThrowsAsync<AssistantRunException>(async () => {
            await foreach (var update in ChatGptModel.ReadAsync(Stream(failed), Fail, default)) Assert.Fail(update.ToString());
        });
        Assert.Equal("limit", error.Message);
        var complete = partial + "data: {\"type\":\"response.completed\",\"response\":{\"output\":[" + call + "]}}\n\n";
        var tool = Assert.IsType<AssistantToolCallUpdate>(Assert.Single(await ChatGptModel.ReadAsync(Stream(complete), Fail, default).ToListAsync()));
        using var content = ChatGptModel.Body(new("system", [new AssistantFrameMessage("look", [[1, 2]]),
            new AssistantReplyMessage("", [tool.Call]), new AssistantToolResultMessage("abc", "lookup", "found")],
            [new AssistantToolSpec("lookup", "Search", JsonSerializer.SerializeToElement(new { type = "object" }))]), "model", null);
        var body = await content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("store").GetBoolean());
        Assert.True(body.GetProperty("stream").GetBoolean());
        Assert.False(body.TryGetProperty("max_output_tokens", out _));
        Assert.Equal("namespace", body.GetProperty("tools")[0].GetProperty("type").GetString());
        var input = body.GetProperty("input");
        Assert.Equal("input_image", input[0].GetProperty("content")[1].GetProperty("type").GetString());
        Assert.Equal(ChatGptProtocol.ToolNamespace, input[1].GetProperty("namespace").GetString());
        Assert.Equal("abc", input[2].GetProperty("call_id").GetString());
    }

    private sealed class OpenAiFixture : HttpMessageHandler, IHttpClientFactory {
        private readonly RSA rsa = RSA.Create(2048);
        public string Nonce { get; set; } = "";
        public bool Revoked { get; private set; }
        public string? ExpectedCallback { get; set; }
        public HttpClient CreateClient(string name) => new(this, false);
        protected override void Dispose(bool disposing) { if (disposing) rsa.Dispose(); base.Dispose(disposing); }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
            static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
            var key = new RsaSecurityKey(rsa) { KeyId = "key" };
            switch (request.RequestUri!.AbsolutePath) {
                case "/.well-known/jwks.json":
                    return Json(new { keys = new[] { JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(rsa.ExportParameters(false)) { KeyId = key.KeyId }) } });
                case "/api/accounts/oauth/token":
                    var form = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(token));
                    Assert.Equal("issued", form["client_id"]);
                    if (form["grant_type"] == "refresh_token") {
                        Assert.Equal("private-refresh", form["refresh_token"]);
                        return Json(new { access_token = "new", refresh_token = "rotated", expires_in = 3600 });
                    }
                    if (ExpectedCallback != null) Assert.Equal(ExpectedCallback, form["redirect_uri"]);
                    var jwt = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor {
                        Issuer = "https://auth.openai.com", Audience = "issued", Expires = DateTime.UtcNow.AddMinutes(20),
                        Claims = new Dictionary<string, object> { ["nonce"] = Nonce, ["sub"] = "person", ["email"] = "tester@example.org" },
                        SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256)
                    });
                    return Json(new { access_token = "initial", refresh_token = "private-refresh", id_token = jwt, expires_in = 4, scope = ChatGptProtocol.Direct });
                case "/v1/models":
                    Assert.Equal("new", request.Headers.Authorization?.Parameter);
                    return Json(new { models = new[] { new { visibility = "list", slug = "model", input_modalities = new[] { "image" } },
                        new { visibility = "hide", slug = "other", input_modalities = Array.Empty<string>() } } });
                case "/v1/responses":
                    return new(HttpStatusCode.OK) { Content = new StringContent(
                        "data: {\"type\":\"response.output_text.delta\",\"delta\":\"answer\"}\n\n" +
                        "data: {\"type\":\"response.completed\",\"response\":{\"output\":[],\"usage\":{\"input_tokens\":12,\"output_tokens\":1}}}\n\n") };
                case "/api/accounts/oauth/revoke":
                    Assert.Contains("token=rotated", await request.Content!.ReadAsStringAsync(token));
                    Revoked = true;
                    return new(HttpStatusCode.OK);
                default: throw new InvalidOperationException();
            }
        }
    }
}
