using System.Net;
using System.Text;
using System.Text.Json;

namespace RDPManager.Integrations.CyberArk.Tests;

/// <summary>
/// CyberArk Identity and Privilege Cloud as the SDK source describes them,
/// enough to run every sign-in and connect path without a tenant.
/// </summary>
internal sealed class SimulatedCyberArk : HttpMessageHandler
{
    public const string IdentityHost = "abc1234.id.cyberark.cloud";
    public const string PrivilegeCloudHost = "contoso.privilegecloud.cyberark.cloud";
    public const string InfrastructureAccessHost = "contoso.dpa.cyberark.cloud";
    public const string TenantId = "abc1234";
    public const string BrowserPage = "https://abc1234.id.cyberark.cloud/s/AbCd";

    public List<(HttpMethod Method, Uri Uri, string? Authorization, string? Cookie, string Body)> Requests { get; } = [];
    public bool BrowserSignIn { get; set; } = true;

    public bool PinRequired { get; set; }

    public string Pin { get; set; } = "123456";

    /// <summary>OobAuthStatus answers "pending" this many times before success.</summary>
    public int PendingPolls { get; set; } = 2;

    /// <summary>Who the browser signs in (normally the user who asked).</summary>
    public string? SignedInUser { get; set; }

    /// <summary>StartAuthentication first answers with this pod (the user lives elsewhere).</summary>
    public string? PodFqdn { get; set; }

    public string? DiscoveredIdentity { get; set; } = $"https://{IdentityHost}";

    public TimeSpan TokenLifetime { get; set; } = TimeSpan.FromHours(1);

    public bool RefreshWorks { get; set; } = true;

    public bool RejectNextApiCall { get; set; }

    public bool ReasonRequired { get; set; }

    public bool Html5Only { get; set; }

    public int AccountCount { get; set; } = 3;
    /// <summary>The "remoteMachinesAccess" of every account, as JSON.</summary>
    public string RemoteMachinesAccess { get; init; } = "null";


    public int AccountPageSize { get; set; } = 2;

    public string RdpFile { get; set; } =
        "screen mode id:i:2\r\nfull address:s:psm.corp.local\r\nusername:s:PSM@7f1c2a\r\nalternate shell:s:PSM@7f1c2a\r\nEnableCredSspSupport:i:0\r\n";

    /// <summary>The gateway in the connection file of Secure Infrastructure Access.</summary>
    public string Gateway { get; set; } = "contoso.rdp.cyberark.cloud";

    /// <summary>Secure Infrastructure Access refuses with this answer.</summary>
    public (HttpStatusCode Status, string Body)? AccessRefusal { get; set; }
    public int Polls { get; private set; }

    public int Refreshes { get; private set; }

    public bool LoggedOut { get; private set; }

    public string? LastReason { get; private set; }

    public string CurrentToken { get; private set; } = string.Empty;

    private string _currentRefresh = "refresh-1";
    private string _pendingUser = string.Empty;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(),
            request.Headers.TryGetValues("Cookie", out var c) ? string.Join("; ", c) : null, body));
        var uri = request.RequestUri!;
        var path = uri.AbsolutePath;

        if (uri.Host == "platform-discovery.cyberark.cloud" && path == "/api/identity-endpoint/contoso")
        {
            return DiscoveredIdentity is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : Json(new { endpoint = DiscoveredIdentity });
        }

        if (uri.Host.EndsWith(".id.cyberark.cloud", StringComparison.Ordinal))
        {
            return Identity(path, body, request);
        }

        if (uri.Host == InfrastructureAccessHost && path == "/api/adb/sso/acquire" && request.Method == HttpMethod.Post)
        {
            return InfrastructureAccess(body, request);
        }

        if (uri.Host == PrivilegeCloudHost)
        {
            return PrivilegeCloud(uri, body, request);
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private HttpResponseMessage Identity(string path, string body, HttpRequestMessage request)
    {
        using var json = JsonDocument.Parse(body.Length == 0 ? "{}" : body);
        var root = json.RootElement;
        switch (path)
        {
            case "/Security/StartAuthentication":
                if (PodFqdn is { } pod && request.RequestUri!.Host != pod)
                {
                    return Json(new { Success = true, Result = new { PodFqdn = pod } });
                }

                _pendingUser = root.GetProperty("User").GetString()!;
                Polls = 0;
                if (!BrowserSignIn)
                {
                    return Json(new
                    {
                        Success = true,
                        Result = new { SessionId = "s1", Challenges = new[] { new { Mechanisms = new[] { new { Name = "UP", MechanismId = "m1", AnswerType = "Text" } } } } },
                    });
                }

                var response = Json(new
                {
                    Success = true,
                    Result = new
                    {
                        SessionId = "s1",
                        IdpRedirectUrl = "https://login.company.example/saml?x=1",
                        IdpRedirectShortUrl = BrowserPage,
                        IdpLoginSessionId = "idp-1",
                        IdpOobAuthPinRequired = PinRequired,
                    },
                });
                response.Headers.Add("Set-Cookie", "sessionCookie=abc; path=/; secure");
                return response;

            case "/Security/OobAuthStatus":
                Polls++;
                if (root.GetProperty("SessionId").GetString() != "idp-1")
                {
                    return Json(new { Success = false, Message = "unknown session" });
                }

                return Polls <= PendingPolls
                    ? Json(new { Success = true, Result = new { State = "Pending" } })
                    : Json(new { Success = true, Result = SignedIn() });

            case "/Security/AdvanceAuthentication":
                if (root.GetProperty("MechanismId").GetString() == "OOBAUTHPIN" && root.GetProperty("Answer").GetString() == Pin)
                {
                    return Json(new { Success = true, Result = SignedIn() });
                }

                return Json(new { Success = false, Message = "Authentication (login or challenge) has failed." });

            case "/OAuth2/RefreshPlatformToken":
                Refreshes++;
                var cookie = request.Headers.TryGetValues("Cookie", out var values) ? string.Join("; ", values) : string.Empty;
                if (!RefreshWorks || !cookie.Contains($"refreshToken-{TenantId}={_currentRefresh}", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized);
                }

                CurrentToken = Token(SignedInUser ?? _pendingUser, TokenLifetime);
                _currentRefresh = $"refresh-{Refreshes + 1}";
                var refreshed = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
                refreshed.Headers.Add("Set-Cookie", $"idToken-{TenantId}={CurrentToken}; path=/; secure; HttpOnly");
                refreshed.Headers.Add("Set-Cookie", $"refreshToken-{TenantId}={_currentRefresh}; path=/; secure; HttpOnly");
                return refreshed;

            case "/Security/Logout":
                LoggedOut = true;
                return Json(new { Success = true });

            case "/Security/CleanupAuthentication":
                return Json(new { Success = true });

            default:
                return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private object SignedIn()
    {
        CurrentToken = Token(SignedInUser ?? _pendingUser, TokenLifetime);
        return new { State = "Success", Summary = "LoginSuccess", Token = CurrentToken, RefreshToken = _currentRefresh, TokenLifetime = (int)TokenLifetime.TotalSeconds, User = SignedInUser ?? _pendingUser };
    }

    /// <summary>POST /api/adb/sso/acquire as CyberArk's SDKs send it: the answer carries the portal's .rdp file.</summary>
    private HttpResponseMessage InfrastructureAccess(string body, HttpRequestMessage request)
    {
        if (request.Headers.Authorization?.Parameter != CurrentToken || CurrentToken.Length == 0)
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        if (AccessRefusal is { } refusal)
        {
            return new HttpResponseMessage(refusal.Status) { Content = new StringContent(refusal.Body, Encoding.UTF8, "application/json") };
        }

        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        if (root.GetProperty("token_type").GetString() != "rdp_file" || root.GetProperty("service").GetString() != "DPA-RDP")
        {
            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        }

        var target = root.GetProperty("token_parameters");
        string Switch(char name, string key) => target.TryGetProperty(key, out var v) && v.GetString() is { } value ? $" /{name} {value}" : string.Empty;
        var user = $"secureaccess /i {_pendingUser} /s contoso{Switch('d', "targetDomain")}{Switch('a', "targetAddress")}{Switch('u', "targetUser")}{Switch('v', "vaultedAccountID")}";
        var file = $"full address:s:{Gateway}\r\nusername:s:{user}\r\nalternate shell:s: /sso eyJ.user /sso_type rdp_file\r\n"
            + $"gatewayhostname:s:{Gateway}:443\r\ngatewayaccesstoken:s:secureaccess\r\ngatewaycredentialssource:i:5\r\nauthentication level:i:1\r\n";
        var answer = Json(new { token = new { text = file }, metadata = new { created_at = "2026-01-01T00:00:00Z", expires_at = "2026-01-01T00:01:00Z", max_usage_count = 1 } });
        answer.StatusCode = HttpStatusCode.Created;
        return answer;
    }

    private HttpResponseMessage PrivilegeCloud(Uri uri, string body, HttpRequestMessage request)
    {
        if (request.Headers.Authorization?.Parameter != CurrentToken || CurrentToken.Length == 0 || RejectNextApiCall)
        {
            RejectNextApiCall = false;
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        var path = uri.AbsolutePath;
        if (path == "/PasswordVault/API/Accounts" || path == "/PasswordVault/api/accounts")
        {
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            var offset = int.Parse(query["offset"] ?? "0", System.Globalization.CultureInfo.InvariantCulture);
            var page = Enumerable.Range(offset, Math.Max(0, Math.Min(AccountPageSize, AccountCount - offset)))
                .Select(i => new { id = $"12_{i}", name = $"Operating System-WinServerLocal-srv{i}-admin", address = $"srv{i}.corp.local", userName = "admin", safeName = i % 2 == 0 ? "Servers-T1" : "Servers-T0", platformId = "WinServerLocal", remoteMachinesAccess = JsonSerializer.Deserialize<JsonElement>(RemoteMachinesAccess) })
                .ToArray();
            var next = offset + AccountPageSize < AccountCount ? $"api/accounts?offset={offset + AccountPageSize}&limit={AccountPageSize}" : null;
            return Json(new { value = page, count = AccountCount, nextLink = next });
        }

        if (path.EndsWith("/PSMConnect", StringComparison.Ordinal))
        {
            using var json = JsonDocument.Parse(body);
            LastReason = json.RootElement.TryGetProperty("reason", out var r) ? r.GetString() : null;
            if (ReasonRequired && string.IsNullOrEmpty(LastReason))
            {
                var error = Json(new { ErrorCode = "PASWS255E", ErrorMessage = "You must specify a reason to access this account." });
                error.StatusCode = HttpStatusCode.Forbidden;
                return error;
            }

            if (Html5Only)
            {
                return Json(new { PSMGWRequest = "x", PSMGWURL = "https://gw/" });
            }

            var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(RdpFile)).ToArray();
            var file = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
            file.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
            return file;
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    public static string Token(string user, TimeSpan lifetime, string tenantId = TenantId)
    {
        var header = Base64Url("""{"alg":"RS256","typ":"JWT"}""");
        var exp = DateTimeOffset.UtcNow.Add(lifetime).ToUnixTimeSeconds();
        var payload = Base64Url(JsonSerializer.Serialize(new { unique_name = user, tenant_id = tenantId, exp, n = Guid.NewGuid() }));
        return $"{header}.{payload}.c2lnbmF0dXJl";
    }

    private static string Base64Url(string text) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static HttpResponseMessage Json(object value) =>
        new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
}
